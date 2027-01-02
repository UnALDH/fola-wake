using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Speech.Recognition;
using System.Text;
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
        private const int DefaultEndSilenceTimeoutMs = 320;
        private const int MinEndSilenceTimeoutMs = 150;
        private const int MaxEndSilenceTimeoutMs = 2000;
        private static readonly int[] ReconnectBackoffSeconds = new int[] { 2, 4, 8, 15, 30 };

        private readonly object _lock = new object();
        private volatile SpeechRecognitionEngine _recognizer;
        private EventHandler<RecognizeCompletedEventArgs> _activeCompletedHandler;
        private volatile AppConfig _config;
        private long _generation;
        private volatile bool _isListening;
        private volatile bool _wantListening;
        private volatile bool _disposed;
        private int _audioLevel;

        private readonly object _cooldownLock = new object();
        private readonly Stopwatch _cooldownWatch = Stopwatch.StartNew();
        private long _lastTriggerMs = -1;
        private long _cooldownUntilMs = -1;

        private Timer _reconnectTimer;
        private bool _isReconnecting;
        private int _reconnectAttempt;
        private int _nextReconnectDelaySeconds;
        private string _lastReconnectError;
        private int _suppressedErrorCount;

        private AudioDeviceWatcher _deviceWatcher;

        public event EventHandler<WakeDetectedEventArgs> WakeDetected;
        public event Action<bool> ListeningStateChanged;
        public event Action<string> LogMessage;

        public bool IsListening
        {
            get { return _isListening; }
        }

        public bool WantListening
        {
            get { return _wantListening; }
        }

        public int CurrentAudioLevel
        {
            get { return Interlocked.CompareExchange(ref _audioLevel, 0, 0); }
        }

        public string ActiveRecognizerName { get; private set; }
        public string ActiveCultureName { get; private set; }
        public string[] ActiveWakeWords { get; private set; }

        public WakeEngine(AppConfig config)
        {
            _config = config ?? new AppConfig();
            ActiveWakeWords = new string[0];
        }

        public void ReloadConfig(AppConfig newConfig)
        {
            if (newConfig == null)
            {
                throw new ArgumentNullException("newConfig");
            }

            List<string> logs = new List<string>();
            bool notifyState = false;
            bool finalState = false;
            Exception startError = null;

            lock (_lock)
            {
                if (_disposed) return;

                bool shouldListen = _wantListening;
                _generation++;
                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();

                bool wasListening = _isListening;
                CleanupRecognizerLocked();
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                _config = newConfig;

                if (shouldListen)
                {
                    try
                    {
                        bool started;
                        StartInternalLocked(true, logs, out started);
                        if (started)
                        {
                            notifyState = true;
                            finalState = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        startError = ex;
                        if (wasListening)
                        {
                            notifyState = true;
                            finalState = false;
                        }
                    }
                }
                else if (wasListening)
                {
                    notifyState = true;
                    finalState = false;
                }
            }

            FlushLogs(logs);
            if (notifyState)
            {
                NotifyStateChanged(finalState);
            }
            if (startError != null)
            {
                throw startError;
            }
        }

        public void Start()
        {
            List<string> logs = new List<string>();
            bool notifyListening = false;
            Exception startError = null;

            lock (_lock)
            {
                if (_disposed) return;
                _wantListening = true;
                if (_isListening) return;

                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();

                try
                {
                    StartInternalLocked(true, logs, out notifyListening);
                }
                catch (Exception ex)
                {
                    startError = ex;
                }
            }

            FlushLogs(logs);
            if (notifyListening)
            {
                NotifyStateChanged(true);
            }
            if (startError != null)
            {
                throw startError;
            }
        }

        public void Stop()
        {
            List<string> logs = new List<string>();
            bool notifyStopped = false;

            lock (_lock)
            {
                _wantListening = false;
                _generation++;
                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();

                bool wasListening = _isListening;
                CleanupRecognizerLocked();
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                if (wasListening)
                {
                    logs.Add(I18n.T("离线语音监听已暂停。", "Offline voice listening paused."));
                    notifyStopped = true;
                }
            }

            FlushLogs(logs);
            if (notifyStopped)
            {
                NotifyStateChanged(false);
            }
        }

        public void NotifySystemResume()
        {
            List<string> logs = new List<string>();
            bool notifyStopped = false;

            lock (_lock)
            {
                if (_disposed || !_wantListening) return;

                long gen = ++_generation;
                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();

                bool wasListening = _isListening;
                CleanupRecognizerLocked();
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                if (wasListening)
                {
                    notifyStopped = true;
                }

                int delaySec = GetBackoffDelaySeconds(0);
                logs.Add(string.Format(
                    I18n.T(
                        "检测到系统从休眠恢复，{0} 秒后重建麦克风监听...",
                        "System resume detected, rebuilding microphone listener in {0}s..."),
                    delaySec));

                ScheduleReconnectLocked(gen);
            }

            FlushLogs(logs);
            if (notifyStopped)
            {
                NotifyStateChanged(false);
            }
        }

        public void ResetCooldown()
        {
            lock (_cooldownLock)
            {
                _lastTriggerMs = -1;
                _cooldownUntilMs = -1;
            }
        }

        /// <summary>
        /// 使用单调时钟将冷却截止时间点延展至至少 now + totalCooldownSeconds（若剩余冷却已更长则不缩短）。
        /// 供语音模式已在运行中（AlreadyActive）时延长冷却，避免对话过程中重复触发扫描。
        /// </summary>
        public void ExtendCooldownSeconds(int totalCooldownSeconds)
        {
            if (totalCooldownSeconds <= 0)
            {
                return;
            }

            long nowMs = _cooldownWatch.ElapsedMilliseconds;
            long targetUntilMs = nowMs + ((long)totalCooldownSeconds * 1000L);

            lock (_cooldownLock)
            {
                if (targetUntilMs > _cooldownUntilMs)
                {
                    _cooldownUntilMs = targetUntilMs;
                }
            }
        }

        public string GetDiagnosticSummary()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                System.Collections.ObjectModel.ReadOnlyCollection<RecognizerInfo> installed = null;
                try
                {
                    installed = SpeechRecognitionEngine.InstalledRecognizers();
                }
                catch (Exception ex)
                {
                    sb.AppendLine(I18n.T("已装语音包枚举失败: ", "Failed to enumerate installed speech packs: ") + ex.Message);
                }

                if (installed != null)
                {
                    sb.AppendLine(string.Format(
                        I18n.T("已安装本地离线语音包 ({0}):", "Installed offline speech packs ({0}):"),
                        installed.Count));
                    if (installed.Count == 0)
                    {
                        sb.AppendLine(I18n.T("  (无可用语音包)", "  (None installed)"));
                    }
                    else
                    {
                        for (int i = 0; i < installed.Count; i++)
                        {
                            RecognizerInfo info = installed[i];
                            sb.AppendLine(string.Format("  - {0} [{1}]", info.Description, info.Culture.Name));
                        }
                    }
                }

                string engineName;
                string cultureName;
                string[] wakeWords;
                bool isListening;
                bool wantListening;
                bool isReconnecting;
                int reconnectAttempt;
                int nextDelay;
                string lastError;
                bool watcherActive;
                AppConfig cfg;

                lock (_lock)
                {
                    engineName = ActiveRecognizerName;
                    cultureName = ActiveCultureName;
                    wakeWords = ActiveWakeWords ?? new string[0];
                    isListening = _isListening;
                    wantListening = _wantListening;
                    isReconnecting = _isReconnecting;
                    reconnectAttempt = _reconnectAttempt;
                    nextDelay = _nextReconnectDelaySeconds;
                    lastError = _lastReconnectError;
                    watcherActive = (_deviceWatcher != null && _deviceWatcher.IsActive);
                    cfg = _config;
                }

                int timeoutMs = ResolveEndSilenceTimeoutMs(cfg);
                double threshold = (cfg != null) ? cfg.ConfidenceThreshold : 0.55;
                int cooldownSec = (cfg != null) ? cfg.CooldownSeconds : 4;

                sb.AppendLine(string.Format(
                    I18n.T("当前选定引擎: {0} ({1})", "Selected engine: {0} ({1})"),
                    string.IsNullOrEmpty(engineName) ? I18n.T("未启动", "Not started") : engineName,
                    string.IsNullOrEmpty(cultureName) ? "-" : cultureName));
                sb.AppendLine(string.Format(
                    I18n.T("生效唤醒词 ({0}): {1}", "Active wake words ({0}): {1}"),
                    wakeWords.Length,
                    wakeWords.Length > 0 ? string.Join(" / ", wakeWords) : "-"));
                sb.AppendLine(string.Format(
                    I18n.T("识别参数: 阈值={0:0.###} | 冷却={1}s | 静音结束超时={2}ms", "Recognition params: Threshold={0:0.###} | Cooldown={1}s | EndSilence={2}ms"),
                    threshold, cooldownSec, timeoutMs));
                sb.AppendLine(string.Format(
                    I18n.T("监听状态: IsListening={0} | WantListening={1} | 实时电平={2}", "Listening state: IsListening={0} | WantListening={1} | AudioLevel={2}"),
                    isListening ? I18n.T("运行中", "Active") : I18n.T("未运行", "Inactive"),
                    wantListening ? I18n.T("期望监听", "Wanted") : I18n.T("已手动暂停", "Paused"),
                    CurrentAudioLevel));

                if (isReconnecting)
                {
                    sb.AppendLine(string.Format(
                        I18n.T("重连状态: 自动退避重连中（已尝试 {0} 次，下次间隔 {1}s{2}）", "Reconnect state: Auto-backoff active (attempts={0}, nextDelay={1}s{2})"),
                        reconnectAttempt,
                        nextDelay,
                        string.IsNullOrEmpty(lastError) ? "" : ", " + lastError));
                }
                else
                {
                    sb.AppendLine(I18n.T("重连状态: 空闲", "Reconnect state: Idle"));
                }

                sb.AppendLine(string.Format(
                    I18n.T("麦克风热插拔监视 (CoreAudio): {0}", "Microphone hot-plug watcher (CoreAudio): {0}"),
                    watcherActive ? I18n.T("已启用", "Active") : I18n.T("未启用/降级", "Inactive/Degraded")));
            }
            catch (Exception ex)
            {
                sb.AppendLine(I18n.T("收集语音引擎诊断信息异常: ", "Error collecting speech engine diagnostics: ") + ex.Message);
            }

            return sb.ToString().TrimEnd();
        }

        private void StartInternalLocked(bool isUserInitiated, List<string> logs, out bool stateChangedToListening)
        {
            stateChangedToListening = false;
            if (_disposed || _isListening) return;

            long gen = ++_generation;
            CleanupRecognizerLocked();

            AppConfig cfg = _config ?? new AppConfig();
            RecognizerInfo selected = SelectRecognizer(cfg.Culture, logs);
            if (selected == null)
            {
                throw new InvalidOperationException(
                    I18n.T(
                        "未找到可用的 Windows 本地离线语音识别引擎。请在“Windows 设置 -> 时间和语言 -> 语音”中安装中文或英文语音包后重试。",
                        "No available Windows offline speech recognizer was found. Please install an English or Chinese speech pack in Windows Settings -> Time & language -> Speech, then try again."));
            }

            bool audioStageReached = false;
            SpeechRecognitionEngine engine = null;
            EventHandler<RecognizeCompletedEventArgs> completedHandler = null;
            try
            {
                engine = new SpeechRecognitionEngine(selected);
                _recognizer = engine;

                List<string> usableWords = FilterWakeWordsForCulture(cfg.WakeWords, selected.Culture, logs);
                List<string> loadedWords = LoadWakeGrammarSafely(engine, usableWords, selected.Culture, logs);
                if (loadedWords.Count == 0)
                {
                    throw new InvalidOperationException(
                        string.Format(
                            I18n.T(
                                "当前语音引擎 ({0}) 无法加载任何唤醒词，请在 config.json 中添加与系统语音包匹配的唤醒词。",
                                "The current speech engine ({0}) could not load any wake words. Please add wake words matching your system speech pack in config.json."),
                            selected.Culture.Name));
                }

                // 加载背景听写语法吸收日常语音，大幅降低误唤醒概率
                try
                {
                    DictationGrammar bgGrammar = new DictationGrammar();
                    bgGrammar.Name = "Background";
                    engine.LoadGrammar(bgGrammar);
                }
                catch (Exception ex)
                {
                    logs.Add(I18n.T("背景抗误触语法已跳过: ", "Background anti-false-trigger grammar skipped: ") + ex.Message);
                }

                int timeoutMs = ResolveEndSilenceTimeoutMs(cfg);
                int ambiguousMs = Math.Min(MaxEndSilenceTimeoutMs, timeoutMs + 150);
                try
                {
                    engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(timeoutMs);
                    engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(ambiguousMs);
                }
                catch (Exception ex)
                {
                    logs.Add(I18n.T("设置静音结束超时已跳过: ", "Setting end-silence timeout skipped: ") + ex.Message);
                }

                long capturedGen = gen;
                completedHandler = delegate(object s, RecognizeCompletedEventArgs args)
                {
                    OnRecognizeCompleted(s, args, capturedGen);
                };
                _activeCompletedHandler = completedHandler;

                engine.SpeechRecognized += OnSpeechRecognized;
                engine.RecognizeCompleted += completedHandler;
                engine.AudioLevelUpdated += OnAudioLevelUpdated;

                audioStageReached = true;
                engine.SetInputToDefaultAudioDevice();
                engine.RecognizeAsync(RecognizeMode.Multiple);

                ActiveRecognizerName = selected.Description;
                ActiveCultureName = selected.Culture.Name;
                ActiveWakeWords = loadedWords.ToArray();
                _isListening = true;
                ResetReconnectStateLocked();
                Interlocked.Exchange(ref _audioLevel, 0);
                EnsureDeviceWatcherStartedLocked(logs);
                stateChangedToListening = true;

                string[] displayWords = FilterDisplayWakeWords(ActiveWakeWords);
                logs.Add(string.Format(
                    I18n.T(
                        "离线监听已启动 | 引擎: {0} ({1}) | 静音超时: {2}ms | 唤醒词: {3}",
                        "Offline listening started | Engine: {0} ({1}) | EndSilence: {2}ms | Wake words: {3}"),
                    ActiveRecognizerName,
                    ActiveCultureName,
                    timeoutMs,
                    string.Join(" / ", displayWords)));
            }
            catch
            {
                // RT-04: 异常路径彻底解绑事件、取消识别并释放 SAPI COM 对象，绝不泄漏
                if (engine != null)
                {
                    DetachAndDisposeEngine(engine, completedHandler);
                }
                if (ReferenceEquals(_recognizer, engine))
                {
                    _recognizer = null;
                    _activeCompletedHandler = null;
                }
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                // 用户启动阶段仅在麦克风/音频设备暂时不可用时自动排入后台退避重连，保持意图可自愈
                if (isUserInitiated && audioStageReached && _wantListening && !_disposed)
                {
                    EnsureDeviceWatcherStartedLocked(logs);
                    ScheduleReconnectLocked(_generation);
                }
                throw;
            }
        }

        private void EnsureDeviceWatcherStartedLocked(List<string> logs)
        {
            if (_disposed || _deviceWatcher != null) return;
            try
            {
                AudioDeviceWatcher watcher = new AudioDeviceWatcher(delegate(string m)
                {
                    if (logs != null) logs.Add(m);
                });
                watcher.DefaultCaptureDeviceChanged += OnDefaultCaptureDeviceChanged;
                _deviceWatcher = watcher;
            }
            catch
            {
            }
        }

        private void OnDefaultCaptureDeviceChanged(string deviceId)
        {
            List<string> logs = new List<string>();
            bool? stateNotify = null;

            lock (_lock)
            {
                if (_disposed || !_wantListening) return;

                _generation++;
                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();

                bool wasListening = _isListening;
                CleanupRecognizerLocked();
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                logs.Add(string.IsNullOrEmpty(deviceId)
                    ? I18n.T(
                        "检测到默认录音设备已断开或变更，正在尝试重新连接麦克风...",
                        "Default capture device disconnected or changed, attempting to reconnect microphone...")
                    : I18n.T(
                        "检测到默认录音设备已切换，正在平滑重连麦克风监听...",
                        "Default capture device changed, smoothly reconnecting microphone listener..."));

                try
                {
                    bool started;
                    StartInternalLocked(false, logs, out started);
                    if (started)
                    {
                        stateNotify = true;
                    }
                }
                catch (Exception ex)
                {
                    if (wasListening)
                    {
                        stateNotify = false;
                    }
                    int delaySec = GetBackoffDelaySeconds(0);
                    _lastReconnectError = ex.Message ?? ex.GetType().Name;
                    _suppressedErrorCount = 0;
                    logs.Add(string.Format(
                        I18n.T(
                            "切换录音设备后暂无法连接麦克风 ({0})，{1} 秒后自动重试...",
                            "Unable to attach microphone after device change ({0}), retrying in {1}s..."),
                        _lastReconnectError, delaySec));
                    ScheduleReconnectLocked(_generation);
                }
            }

            FlushLogs(logs);
            if (stateNotify.HasValue)
            {
                NotifyStateChanged(stateNotify.Value);
            }
        }

        private void CleanupRecognizerLocked()
        {
            SpeechRecognitionEngine engine = _recognizer;
            EventHandler<RecognizeCompletedEventArgs> completedHandler = _activeCompletedHandler;
            _recognizer = null;
            _activeCompletedHandler = null;
            if (engine != null)
            {
                DetachAndDisposeEngine(engine, completedHandler);
            }
        }

        private void DetachAndDisposeEngine(SpeechRecognitionEngine engine, EventHandler<RecognizeCompletedEventArgs> completedHandler)
        {
            if (engine == null) return;
            try { engine.SpeechRecognized -= OnSpeechRecognized; } catch { }
            if (completedHandler != null)
            {
                try { engine.RecognizeCompleted -= completedHandler; } catch { }
            }
            try { engine.AudioLevelUpdated -= OnAudioLevelUpdated; } catch { }
            try { engine.RecognizeAsyncCancel(); } catch { }
            try { engine.Dispose(); } catch { }
        }

        private void CancelReconnectTimerLocked()
        {
            if (_reconnectTimer != null)
            {
                try { _reconnectTimer.Dispose(); } catch { }
                _reconnectTimer = null;
            }
        }

        private void ResetReconnectStateLocked()
        {
            _isReconnecting = false;
            _reconnectAttempt = 0;
            _nextReconnectDelaySeconds = 0;
            _lastReconnectError = null;
            _suppressedErrorCount = 0;
        }

        private static int GetBackoffDelaySeconds(int attemptIndex)
        {
            if (attemptIndex < 0) attemptIndex = 0;
            if (attemptIndex >= ReconnectBackoffSeconds.Length)
            {
                return ReconnectBackoffSeconds[ReconnectBackoffSeconds.Length - 1];
            }
            return ReconnectBackoffSeconds[attemptIndex];
        }

        private void ScheduleReconnectLocked(long expectedGeneration)
        {
            if (_disposed || !_wantListening) return;

            CancelReconnectTimerLocked();
            int delaySec = GetBackoffDelaySeconds(_reconnectAttempt);
            _isReconnecting = true;
            _nextReconnectDelaySeconds = delaySec;
            _reconnectTimer = new Timer(
                OnReconnectTimerTick,
                expectedGeneration,
                delaySec * 1000,
                Timeout.Infinite);
        }

        private void OnReconnectTimerTick(object state)
        {
            long scheduledGen = (state is long) ? (long)state : -1L;
            List<string> logs = new List<string>();
            bool notifyListening = false;

            lock (_lock)
            {
                if (_disposed || !_wantListening || _isListening) return;
                if (scheduledGen != _generation) return;

                CancelReconnectTimerLocked();

                try
                {
                    bool started;
                    StartInternalLocked(false, logs, out started);
                    if (started)
                    {
                        notifyListening = true;
                    }
                }
                catch (Exception ex)
                {
                    _reconnectAttempt++;
                    int nextDelay = GetBackoffDelaySeconds(_reconnectAttempt);
                    string errMsg = ex.Message ?? ex.GetType().Name;

                    // 退避日志去重限频：相同错误连续出现时不每轮刷屏
                    if (!string.Equals(_lastReconnectError, errMsg, StringComparison.Ordinal))
                    {
                        _lastReconnectError = errMsg;
                        _suppressedErrorCount = 0;
                        logs.Add(string.Format(
                            I18n.T(
                                "自动重连麦克风失败: {0}（{1} 秒后继续重试，右键托盘可手动控制）",
                                "Automatic microphone reconnect failed: {0} (retrying in {1}s; right-click tray for manual control)"),
                            errMsg, nextDelay));
                    }
                    else
                    {
                        _suppressedErrorCount++;
                        if (_suppressedErrorCount % 5 == 0)
                        {
                            logs.Add(string.Format(
                                I18n.T(
                                    "自动重连持续等待中（相同错误已重复 {0} 次: {1}），{2} 秒后继续重试...",
                                    "Automatic reconnect still waiting (same error repeated {0} times: {1}), retrying in {2}s..."),
                                _suppressedErrorCount + 1, errMsg, nextDelay));
                        }
                    }

                    ScheduleReconnectLocked(_generation);
                }
            }

            FlushLogs(logs);
            if (notifyListening)
            {
                NotifyStateChanged(true);
            }
        }

        private static int ResolveEndSilenceTimeoutMs(AppConfig config)
        {
            int ms = (config != null) ? config.EndSilenceTimeoutMs : DefaultEndSilenceTimeoutMs;
            if (ms <= 0) ms = DefaultEndSilenceTimeoutMs;
            if (ms < MinEndSilenceTimeoutMs) ms = MinEndSilenceTimeoutMs;
            if (ms > MaxEndSilenceTimeoutMs) ms = MaxEndSilenceTimeoutMs;
            return ms;
        }

        private List<string> LoadWakeGrammarSafely(SpeechRecognitionEngine engine, List<string> candidates, CultureInfo culture, List<string> logs)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return new List<string>();
            }

            // 先尝试整体合并为单个 Choices 语法加载
            try
            {
                Grammar combined = BuildWakeGrammar(candidates, culture);
                engine.LoadGrammar(combined);
                return new List<string>(candidates);
            }
            catch
            {
                // 若个别词不被当前引擎支持，则逐词探测并卸载临时语法，最后将全部可用词合并为单个 Choices 语法
                List<string> accepted = new List<string>();
                for (int i = 0; i < candidates.Count; i++)
                {
                    string word = candidates[i];
                    Grammar probe = null;
                    bool loaded = false;
                    try
                    {
                        probe = BuildWakeGrammar(new string[] { word }, culture);
                        engine.LoadGrammar(probe);
                        loaded = true;
                        accepted.Add(word);
                    }
                    catch
                    {
                        logs.Add(I18n.T("跳过当前语音引擎不支持的唤醒词: ", "Skipped wake word unsupported by current speech engine: ") + word);
                    }
                    finally
                    {
                        if (loaded && probe != null)
                        {
                            try { engine.UnloadGrammar(probe); } catch { }
                        }
                    }
                }

                if (accepted.Count == 0)
                {
                    return accepted;
                }

                try
                {
                    Grammar merged = BuildWakeGrammar(accepted, culture);
                    engine.LoadGrammar(merged);
                    return accepted;
                }
                catch
                {
                    // 极端兜底：合并加载异常时逐词加载已验证词条
                    List<string> fallbackLoaded = new List<string>();
                    for (int i = 0; i < accepted.Count; i++)
                    {
                        try
                        {
                            Grammar single = BuildWakeGrammar(new string[] { accepted[i] }, culture);
                            engine.LoadGrammar(single);
                            fallbackLoaded.Add(accepted[i]);
                        }
                        catch
                        {
                        }
                    }
                    return fallbackLoaded;
                }
            }
        }

        private static Grammar BuildWakeGrammar(IList<string> words, CultureInfo culture)
        {
            string[] arr = new string[words.Count];
            for (int i = 0; i < words.Count; i++)
            {
                arr[i] = words[i];
            }

            Choices choices = new Choices();
            choices.Add(arr);
            GrammarBuilder gb = new GrammarBuilder(choices);
            gb.Culture = culture;
            Grammar grammar = new Grammar(gb);
            grammar.Name = "WakeWord";
            return grammar;
        }

        private RecognizerInfo SelectRecognizer(string preferredCulture, List<string> logs)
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

                logs.Add(string.Format(
                    I18n.T(
                        "警告: 配置指定的语音识别语言 \"{0}\" 未安装，将自动回退到系统可用语音引擎。",
                        "Warning: Configured speech culture \"{0}\" is not installed; falling back to an available system speech engine."),
                    preferredCulture));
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

        private List<string> FilterWakeWordsForCulture(string[] words, CultureInfo culture, List<string> logs)
        {
            List<string> result = new List<string>();
            bool supportsCjk =
                culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                culture.Name.StartsWith("ja", StringComparison.OrdinalIgnoreCase);

            StringComparer comparer;
            try
            {
                comparer = StringComparer.Create(culture, true);
            }
            catch
            {
                comparer = StringComparer.OrdinalIgnoreCase;
            }

            HashSet<string> seen = new HashSet<string>(comparer);

            if (words != null)
            {
                for (int i = 0; i < words.Length; i++)
                {
                    string raw = words[i];
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string w = raw.Trim();

                    if (!supportsCjk && ContainsCjk(w))
                    {
                        continue;
                    }

                    if (seen.Add(w))
                    {
                        result.Add(w);
                    }
                }
            }

            if (result.Count == 0)
            {
                logs.Add(I18n.T(
                    "当前为非中文/日文语音引擎且配置中未包含拉丁字母唤醒词，已自动回退使用 Hey Fola / Fola。",
                    "Non-CJK speech engine detected with no Latin wake words configured; falling back to Hey Fola / Fola."));
                result.Add("Hey Fola");
                result.Add("Fola");
            }
            return result;
        }

        public static string[] FilterDisplayWakeWords(string[] words)
        {
            if (words == null || words.Length == 0) return new string[0];
            if (I18n.IsChinese) return words;

            List<string> latinOnly = new List<string>();
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (!string.IsNullOrWhiteSpace(w) && !ContainsCjk(w))
                {
                    latinOnly.Add(w.Trim());
                }
            }
            return latinOnly.Count > 0 ? latinOnly.ToArray() : words;
        }

        public static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 0x4E00 && c <= 0x9FFF) ||
                    (c >= 0x3400 && c <= 0x4DBF) ||
                    (c >= 0xF900 && c <= 0xFAFF))
                {
                    return true;
                }
            }
            return false;
        }

        private void OnAudioLevelUpdated(object sender, AudioLevelUpdatedEventArgs e)
        {
            if (_disposed || !_isListening || !ReferenceEquals(sender, _recognizer)) return;
            if (e == null) return;

            int level = e.AudioLevel;
            if (level < 0) level = 0;
            else if (level > 100) level = 100;
            Interlocked.Exchange(ref _audioLevel, level);
        }

        private void OnSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            if (e == null || e.Result == null || e.Result.Grammar == null) return;
            if (_disposed || !_isListening || !ReferenceEquals(sender, _recognizer)) return;

            AppConfig cfg = _config;
            if (cfg == null) return;

            string gName = e.Result.Grammar.Name;
            string text = e.Result.Text;
            // RT-08: 使用原始置信度直接比较，消除 Math.Round 银行家舍入漂移
            double conf = (double)e.Result.Confidence;

            if (gName == "WakeWord")
            {
                if (conf >= cfg.ConfidenceThreshold)
                {
                    long nowMs = _cooldownWatch.ElapsedMilliseconds;
                    long cooldownMs = (long)Math.Max(0, cfg.CooldownSeconds) * 1000L;
                    bool allowTrigger = false;

                    lock (_cooldownLock)
                    {
                        bool pastNormalCooldown = (_lastTriggerMs < 0 || cooldownMs == 0 || (nowMs - _lastTriggerMs) >= cooldownMs);
                        bool pastExtendedCooldown = (_cooldownUntilMs < 0 || nowMs >= _cooldownUntilMs);

                        if (pastNormalCooldown && pastExtendedCooldown)
                        {
                            _lastTriggerMs = nowMs;
                            allowTrigger = true;
                        }
                    }

                    if (allowTrigger)
                    {
                        Log(string.Format(
                            I18n.T("命中唤醒词: \"{0}\" (置信度: {1:0.000})", "Wake word matched: \"{0}\" (confidence: {1:0.000})"),
                            text, conf));
                        EventHandler<WakeDetectedEventArgs> handler = WakeDetected;
                        if (handler != null)
                        {
                            handler(this, new WakeDetectedEventArgs(text, conf));
                        }
                    }
                    else
                    {
                        Log(string.Format(
                            I18n.T("冷却中忽略重复唤醒: \"{0}\" ({1:0.000})", "Ignored duplicate wake during cooldown: \"{0}\" ({1:0.000})"),
                            text, conf));
                    }
                }
                else
                {
                    Log(string.Format(
                        I18n.T(
                            "疑似唤醒词 \"{0}\" 置信度偏低 ({1:0.000} < {2:0.000})，已忽略",
                            "Possible wake word \"{0}\" below confidence threshold ({1:0.000} < {2:0.000}), ignored"),
                        text, conf, cfg.ConfidenceThreshold));
                }
            }
            else if (cfg.LogBackgroundSpeech)
            {
                Log(string.Format(
                    I18n.T("[背景] {0} ({1:0.000})", "[Background] {0} ({1:0.000})"),
                    text, conf));
            }
        }

        private void OnRecognizeCompleted(object sender, RecognizeCompletedEventArgs e, long expectedGeneration)
        {
            List<string> logs = new List<string>();
            bool notifyStopped = false;

            lock (_lock)
            {
                // RT-05: 严格校验 sender 与代际号，忽略旧引擎滞后回调
                if (_disposed || !_wantListening) return;
                if (!ReferenceEquals(sender, _recognizer) || expectedGeneration != _generation) return;

                long gen = ++_generation;
                CleanupRecognizerLocked();
                bool wasListening = _isListening;
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);
                if (wasListening)
                {
                    notifyStopped = true;
                }

                int delaySec = GetBackoffDelaySeconds(_reconnectAttempt);
                if (e != null && e.Error != null)
                {
                    logs.Add(string.Format(
                        I18n.T(
                            "麦克风或语音引擎中断 ({0})，{1} 秒后自动重连...",
                            "Microphone or speech engine interrupted ({0}), reconnecting in {1}s..."),
                        e.Error.Message, delaySec));
                }
                else
                {
                    logs.Add(string.Format(
                        I18n.T(
                            "语音识别流意外结束（可能由设备切换/休眠引起），{0} 秒后自动重连...",
                            "Speech recognition stream ended unexpectedly (possibly due to device switch or sleep), reconnecting in {0}s..."),
                        delaySec));
                }

                ScheduleReconnectLocked(gen);
            }

            FlushLogs(logs);
            if (notifyStopped)
            {
                NotifyStateChanged(false);
            }
        }

        private void FlushLogs(List<string> logs)
        {
            if (logs == null || logs.Count == 0) return;
            for (int i = 0; i < logs.Count; i++)
            {
                Log(logs[i]);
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
            AudioDeviceWatcher watcherToDispose;

            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                _wantListening = false;
                _generation++;

                CancelReconnectTimerLocked();
                ResetReconnectStateLocked();
                CleanupRecognizerLocked();
                _isListening = false;
                Interlocked.Exchange(ref _audioLevel, 0);

                watcherToDispose = _deviceWatcher;
                _deviceWatcher = null;
            }

            if (watcherToDispose != null)
            {
                try
                {
                    watcherToDispose.DefaultCaptureDeviceChanged -= OnDefaultCaptureDeviceChanged;
                    watcherToDispose.Dispose();
                }
                catch
                {
                }
            }
        }
    }
}
