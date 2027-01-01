using System;
using System.Collections.Generic;
using System.Globalization;
using System.Speech.Recognition;
using System.Threading;

namespace FolaWake
{
    public class WakeDetectedEventArgs : EventArgs
    {
        public string Phrase { get; private set; }
        public double Confidence { get; private set; }

        public WakeDetectedEventArgs(string phrase, double confidence)
        {
            Phrase = phrase;
            Confidence = confidence;
        }
    }

    public class WakeEngine : IDisposable
    {
        private SpeechRecognitionEngine _recognizer;
        private AppConfig _config;
        private DateTime _lastTrigger = DateTime.MinValue;
        private readonly object _lock = new object();
        private bool _isListening;
        private bool _manualStop;
        private bool _disposed;

        public event EventHandler<WakeDetectedEventArgs> WakeDetected;
        public event Action<bool> ListeningStateChanged;
        public event Action<string> LogMessage;

        public bool IsListening
        {
            get { return _isListening; }
        }

        public string ActiveRecognizerName { get; private set; }
        public string ActiveCultureName { get; private set; }

        public WakeEngine(AppConfig config)
        {
            _config = config;
        }

        public void ReloadConfig(AppConfig newConfig)
        {
            bool wasListening = _isListening;
            Stop();
            _config = newConfig;
            if (wasListening)
            {
                Start();
            }
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_isListening || _disposed) return;
                _manualStop = false;

                RecognizerInfo selected = SelectRecognizer(_config.Culture);
                if (selected == null)
                {
                    throw new InvalidOperationException(
                        "未找到可用的 Windows 本地离线语音识别引擎。请在“Windows 设置 -> 时间和语言 -> 语音”中安装中文或英文语音包后重试。");
                }

                ActiveRecognizerName = selected.Description;
                ActiveCultureName = selected.Culture.Name;

                _recognizer = new SpeechRecognitionEngine(selected);

                List<string> usableWords = FilterWakeWordsForCulture(_config.WakeWords, selected.Culture);
                List<string> loadedWords = LoadWakeGrammarSafely(_recognizer, usableWords, selected.Culture);
                if (loadedWords.Count == 0)
                {
                    _recognizer.Dispose();
                    _recognizer = null;
                    throw new InvalidOperationException(
                        "当前语音引擎 (" + selected.Culture.Name + ") 无法加载任何唤醒词，请在 config.json 中添加与系统语音包匹配的唤醒词。");
                }

                // 加载背景听写语法吸收日常语音，大幅降低误唤醒概率
                try
                {
                    DictationGrammar bgGrammar = new DictationGrammar();
                    bgGrammar.Name = "Background";
                    _recognizer.LoadGrammar(bgGrammar);
                }
                catch (Exception ex)
                {
                    Log("背景抗误触语法已跳过: " + ex.Message);
                }

                _recognizer.SpeechRecognized += OnSpeechRecognized;
                _recognizer.RecognizeCompleted += OnRecognizeCompleted;

                _recognizer.SetInputToDefaultAudioDevice();
                _recognizer.RecognizeAsync(RecognizeMode.Multiple);
                _isListening = true;

                Log(string.Format("离线监听已启动 | 引擎: {0} ({1}) | 唤醒词: {2}",
                    ActiveRecognizerName,
                    ActiveCultureName,
                    string.Join(" / ", loadedWords.ToArray())));
                NotifyStateChanged(true);
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                _manualStop = true;
                CleanupRecognizerInternal();
                if (_isListening)
                {
                    _isListening = false;
                    Log("离线语音监听已暂停。");
                    NotifyStateChanged(false);
                }
            }
        }

        private void CleanupRecognizerInternal()
        {
            if (_recognizer != null)
            {
                try
                {
                    _recognizer.SpeechRecognized -= OnSpeechRecognized;
                    _recognizer.RecognizeCompleted -= OnRecognizeCompleted;
                    _recognizer.RecognizeAsyncCancel();
                }
                catch { }

                try
                {
                    _recognizer.Dispose();
                }
                catch { }

                _recognizer = null;
            }
        }

        private List<string> LoadWakeGrammarSafely(SpeechRecognitionEngine engine, List<string> candidates, CultureInfo culture)
        {
            // 先尝试整体一次性加载
            try
            {
                Choices all = new Choices();
                all.Add(candidates.ToArray());
                GrammarBuilder gb = new GrammarBuilder(all);
                gb.Culture = culture;
                Grammar g = new Grammar(gb);
                g.Name = "WakeWord";
                engine.LoadGrammar(g);
                return candidates;
            }
            catch
            {
                // 如果个别词不被当前地区引擎支持，则逐词试探保留可用词条
                List<string> accepted = new List<string>();
                foreach (string word in candidates)
                {
                    try
                    {
                        Choices single = new Choices(new string[] { word });
                        GrammarBuilder gb = new GrammarBuilder(single);
                        gb.Culture = culture;
                        Grammar g = new Grammar(gb);
                        g.Name = "WakeWord";
                        engine.LoadGrammar(g);
                        accepted.Add(word);
                    }
                    catch
                    {
                        Log("跳过当前语音引擎不支持的唤醒词: " + word);
                    }
                }
                return accepted;
            }
        }

        private RecognizerInfo SelectRecognizer(string preferredCulture)
        {
            var installed = SpeechRecognitionEngine.InstalledRecognizers();
            if (installed == null || installed.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(preferredCulture) &&
                !string.Equals(preferredCulture, "auto", StringComparison.OrdinalIgnoreCase))
            {
                foreach (RecognizerInfo info in installed)
                {
                    if (string.Equals(info.Culture.Name, preferredCulture, StringComparison.OrdinalIgnoreCase))
                    {
                        return info;
                    }
                }
            }

            string[] priority = new string[]
            {
                CultureInfo.CurrentUICulture.Name,
                "zh-CN",
                "en-US",
                "en-GB",
                "en-AU"
            };

            foreach (string code in priority)
            {
                foreach (RecognizerInfo info in installed)
                {
                    if (string.Equals(info.Culture.Name, code, StringComparison.OrdinalIgnoreCase))
                    {
                        return info;
                    }
                }
            }

            return installed[0];
        }

        private List<string> FilterWakeWordsForCulture(string[] words, CultureInfo culture)
        {
            List<string> result = new List<string>();
            bool isChineseEngine = culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

            foreach (string raw in words)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string w = raw.Trim();

                if (!isChineseEngine && ContainsCjk(w))
                {
                    continue;
                }
                result.Add(w);
            }

            if (result.Count == 0)
            {
                Log("当前为非中文语音引擎且配置中未包含拉丁字母唤醒词，已自动回退使用 Hey Fola / Fola。");
                result.Add("Hey Fola");
                result.Add("Fola");
            }
            return result;
        }

        private static bool ContainsCjk(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 0x4E00 && c <= 0x9FFF)
                {
                    return true;
                }
            }
            return false;
        }

        private void OnSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            if (e == null || e.Result == null || e.Result.Grammar == null) return;

            string gName = e.Result.Grammar.Name;
            string text = e.Result.Text;
            double conf = Math.Round(e.Result.Confidence, 2);

            if (gName == "WakeWord")
            {
                if (conf >= _config.ConfidenceThreshold)
                {
                    DateTime now = DateTime.Now;
                    if ((now - _lastTrigger).TotalSeconds >= _config.CooldownSeconds)
                    {
                        _lastTrigger = now;
                        Log(string.Format("命中唤醒词: \"{0}\" (置信度: {1:0.00})", text, conf));
                        EventHandler<WakeDetectedEventArgs> handler = WakeDetected;
                        if (handler != null)
                        {
                            handler(this, new WakeDetectedEventArgs(text, conf));
                        }
                    }
                    else
                    {
                        Log(string.Format("冷却中忽略重复唤醒: \"{0}\" ({1:0.00})", text, conf));
                    }
                }
                else
                {
                    Log(string.Format("疑似唤醒词 \"{0}\" 置信度偏低 ({1:0.00} < {2:0.00})，已忽略",
                        text, conf, _config.ConfidenceThreshold));
                }
            }
            else if (_config.LogBackgroundSpeech)
            {
                Log(string.Format("[背景] {0} ({1:0.00})", text, conf));
            }
        }

        private void OnRecognizeCompleted(object sender, RecognizeCompletedEventArgs e)
        {
            bool shouldReconnect = false;
            lock (_lock)
            {
                if (_manualStop || _disposed) return;

                if (e.Error != null)
                {
                    Log("麦克风或语音引擎中断 (" + e.Error.Message + ")，3 秒后尝试自动重连...");
                }
                else
                {
                    Log("语音识别流意外结束（可能由设备切换/休眠引起），3 秒后尝试自动重连...");
                }

                CleanupRecognizerInternal();
                _isListening = false;
                shouldReconnect = true;
            }

            if (shouldReconnect)
            {
                NotifyStateChanged(false);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(3000);
                    lock (_lock)
                    {
                        if (_manualStop || _disposed || _isListening) return;
                    }
                    try
                    {
                        Start();
                    }
                    catch (Exception ex)
                    {
                        Log("自动重连麦克风失败: " + ex.Message + "（右键托盘“恢复监听”可重试）");
                    }
                });
            }
        }

        private void NotifyStateChanged(bool listening)
        {
            Action<bool> handler = ListeningStateChanged;
            if (handler != null)
            {
                handler(listening);
            }
        }

        private void Log(string msg)
        {
            Action<string> handler = LogMessage;
            if (handler != null)
            {
                handler(msg);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Stop();
        }
    }
}
