using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FolaWake
{
    public class TrayApp : ApplicationContext
    {
        private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "FolaWake";

        private volatile AppConfig _config;
        private WakeEngine _engine;
        private int _activating;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly LogForm _logForm;
        private ConfigForm _activeConfigForm;
        private readonly ToolStripMenuItem _menuStatus;
        private readonly ToolStripMenuItem _menuToggle;
        private readonly ToolStripMenuItem _menuTest;
        private readonly ToolStripMenuItem _menuLogs;
        private readonly ToolStripMenuItem _menuConfig;
        private readonly ToolStripMenuItem _menuReload;
        private readonly ToolStripMenuItem _menuLanguage;
        private readonly ToolStripMenuItem _menuAutoStart;
        private readonly ToolStripMenuItem _menuExit;
        private readonly Icon _iconActive;
        private readonly Icon _iconPaused;
        private EventWaitHandle _showWindowEvent;
        private RegisteredWaitHandle _showWindowWaitHandle;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public TrayApp(bool startMinimized)
        {
            List<string> bootLogs = new List<string>();
            _config = AppConfig.LoadOrCreate(delegate(string m) { bootLogs.Add(m); });
            I18n.Apply(_config.UiLanguage);

            _logForm = new LogForm();
            _logForm.ToggleListenRequested += delegate { ToggleListening(); };
            _logForm.TestWakeRequested += delegate { TriggerManualWake(); };
            _logForm.OpenConfigRequested += delegate { OpenConfigFile(); };
            _logForm.ReloadConfigRequested += delegate { ReloadConfig(); };

            // 优先使用编译嵌入的专属应用图标，暂停时用灰态麦克风图标以作视觉区分
            Icon embeddedIcon = LoadEmbeddedAppIcon();
            _iconActive = (embeddedIcon != null) ? embeddedIcon : CreateMicTrayIcon(Color.FromArgb(34, 197, 94));
            _iconPaused = CreateMicTrayIcon(Color.FromArgb(148, 163, 184));
            _logForm.Icon = _iconActive;
            _logForm.ApplyLanguage();

            for (int i = 0; i < bootLogs.Count; i++)
            {
                Log(bootLogs[i]);
            }

            _contextMenu = new ContextMenuStrip();
            ContextMenuStrip menu = _contextMenu;

            _menuStatus = new ToolStripMenuItem("...");
            _menuStatus.Enabled = false;

            _menuToggle = new ToolStripMenuItem();
            _menuToggle.Click += delegate { ToggleListening(); };

            _menuTest = new ToolStripMenuItem();
            _menuTest.Click += delegate { TriggerManualWake(); };

            _menuLogs = new ToolStripMenuItem();
            _menuLogs.Click += delegate { ShowLogForm(); };

            _menuConfig = new ToolStripMenuItem();
            _menuConfig.Click += delegate { OpenConfigFile(); };

            _menuReload = new ToolStripMenuItem();
            _menuReload.Click += delegate { ReloadConfig(); };

            _menuLanguage = new ToolStripMenuItem();
            _menuLanguage.Click += delegate { ToggleUiLanguage(); };

            _menuAutoStart = new ToolStripMenuItem();
            _menuAutoStart.CheckOnClick = true;
            _menuAutoStart.Checked = IsAutoStartEnabled();
            _menuAutoStart.Click += delegate { SetAutoStart(_menuAutoStart.Checked); };

            _menuExit = new ToolStripMenuItem();
            _menuExit.Click += delegate { ExitApp(); };

            menu.Items.Add(_menuStatus);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuToggle);
            menu.Items.Add(_menuTest);
            menu.Items.Add(_menuLogs);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuConfig);
            menu.Items.Add(_menuReload);
            menu.Items.Add(_menuLanguage);
            menu.Items.Add(_menuAutoStart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_menuExit);

            ApplyMenuLanguage();

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _iconPaused;
            _trayIcon.Text = TruncateTip(I18n.T("FolaWake - 本地离线语音唤醒", "FolaWake - Local Offline Voice Wake"));
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ShowLogForm(); };

            _engine = new WakeEngine(_config);
            _engine.LogMessage += Log;
            _engine.WakeDetected += OnWakeDetected;
            _engine.ListeningStateChanged += delegate(bool listening)
            {
                RunOnUiThread(delegate { UpdateUiState(listening); });
            };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            RegisterSecondInstanceWakeListener();
            StartListening(true, startMinimized);

            // 手动启动时默认展示主控制面板，避免用户不知道是否已打开；开机自启 (--minimized) 则静默进托盘
            if (!startMinimized)
            {
                ShowLogForm();
            }
        }

        private void RegisterSecondInstanceWakeListener()
        {
            try
            {
                _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.WakeWindowEventName);
                _showWindowWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _showWindowEvent,
                    delegate { RunOnUiThread(ShowLogForm); },
                    null,
                    -1,
                    false);
            }
            catch { }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                Log(I18n.T(
                    "检测到系统从休眠恢复，3 秒后刷新麦克风监听...",
                    "System resume from sleep detected, refreshing microphone listener in 3s..."));
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(3000);
                    RunOnUiThread(delegate
                    {
                        if (_engine != null && _engine.IsListening)
                        {
                            try
                            {
                                _engine.ReloadConfig(_config);
                            }
                            catch (Exception ex)
                            {
                                Log(I18n.T("休眠恢复重连失败: ", "Failed to reconnect after sleep resume: ") + ex.Message);
                            }
                        }
                    });
                });
            }
        }

        private void RunOnUiThread(Action action)
        {
            if (_logForm == null || _logForm.IsDisposed) return;
            if (_logForm.InvokeRequired)
            {
                try { _logForm.BeginInvoke(action); } catch { }
            }
            else
            {
                action();
            }
        }

        private void StartListening(bool isStartup, bool silentOnError)
        {
            try
            {
                _engine.Start();
                UpdateUiState(true);
                if (isStartup && _config.ShowTrayBalloonOnWake)
                {
                    string[] displayWords = GetDisplayWakeWords();
                    string preview = displayWords.Length > 0 ? displayWords[0] : "Fola";
                    _trayIcon.ShowBalloonTip(
                        2500,
                        I18n.T("FolaWake 已在托盘就绪", "FolaWake Ready in Tray"),
                        string.Format(
                            I18n.T(
                                "100% 本地离线监听中，直接喊 \"{0}\" 即可唤醒语音。",
                                "100% offline listening active. Say \"{0}\" to wake voice mode."),
                            preview),
                        ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                UpdateUiState(false);
                Log(I18n.T("启动监听失败: ", "Failed to start listening: ") + ex.Message);
                if (_config.ShowTrayBalloonOnWake)
                {
                    _trayIcon.ShowBalloonTip(
                        4000,
                        I18n.T("FolaWake 启动失败", "FolaWake Start Failed"),
                        ex.Message,
                        ToolTipIcon.Error);
                }
                if (!silentOnError)
                {
                    ShowLogForm();
                }
            }
        }

        private void ToggleListening()
        {
            if (_engine.IsListening)
            {
                _engine.Stop();
                UpdateUiState(false);
            }
            else
            {
                StartListening(false, false);
            }
        }

        private void OnWakeDetected(object sender, WakeDetectedEventArgs e)
        {
            if (Interlocked.CompareExchange(ref _activating, 1, 0) != 0) return;
            AppConfig snapshot = _config;

            // 在独立后台线程执行 UIA 激活，避免阻塞 SAPI 识别回调；UI 通知切回主线程
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ActivationResult result = WindowActivator.ActivateVoice(snapshot, Log);
                    if (snapshot.ShowTrayBalloonOnWake)
                    {
                        RunOnUiThread(delegate
                        {
                            _trayIcon.ShowBalloonTip(
                                2000,
                                result.Success
                                    ? string.Format(I18n.T("已唤醒 ({0})", "Woke ({0})"), e.Phrase)
                                    : I18n.T("唤醒提示", "Wake Notice"),
                                result.Message,
                                result.Success ? ToolTipIcon.Info : ToolTipIcon.Warning);
                        });
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _activating, 0);
                }
            });
        }

        private void TriggerManualWake()
        {
            if (Interlocked.CompareExchange(ref _activating, 1, 0) != 0) return;
            AppConfig snapshot = _config;
            Log(I18n.T("手动触发测试唤醒...", "Triggering manual wake test..."));
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ActivationResult result = WindowActivator.ActivateVoice(snapshot, Log);
                    Log(I18n.T("测试结果: ", "Test result: ") + result.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref _activating, 0);
                }
            });
        }

        private void OpenConfigFile()
        {
            if (_activeConfigForm != null && !_activeConfigForm.IsDisposed)
            {
                _activeConfigForm.TopMost = true;
                _activeConfigForm.Activate();
                _activeConfigForm.TopMost = false;
                return;
            }

            string path = AppConfig.GetConfigPath();
            if (!System.IO.File.Exists(path))
            {
                AppConfig.Save(_config, path);
            }
            try
            {
                using (ConfigForm form = new ConfigForm(path))
                {
                    _activeConfigForm = form;
                    form.Icon = _iconActive;
                    form.ConfigSaved += delegate { ReloadConfig(); };
                    if (_logForm != null && !_logForm.IsDisposed && _logForm.Visible)
                    {
                        form.ShowDialog(_logForm);
                    }
                    else
                    {
                        form.ShowDialog();
                    }
                }
            }
            catch (Exception ex)
            {
                Log(I18n.T("打开配置编辑器失败: ", "Failed to open config editor: ") + ex.Message);
            }
            finally
            {
                _activeConfigForm = null;
            }
        }

        private void ToggleUiLanguage()
        {
            _config.UiLanguage = I18n.IsChinese ? "en" : "zh";
            I18n.Apply(_config.UiLanguage);
            try
            {
                AppConfig.Save(_config, AppConfig.GetConfigPath());
            }
            catch (Exception ex)
            {
                Log(I18n.T("保存语言设置失败: ", "Failed to save language setting: ") + ex.Message);
            }
            ApplyMenuLanguage();
            _logForm.ApplyLanguage();
            UpdateUiState(_engine != null && _engine.IsListening);
            Log(I18n.T("界面语言已切换为简体中文。", "UI language switched to English."));
        }

        private void ApplyMenuLanguage()
        {
            _menuTest.Text = I18n.T("立即测试唤醒", "Test Wake Now");
            _menuLogs.Text = I18n.T("查看实时日志", "View Live Log");
            _menuConfig.Text = I18n.T("打开配置文件 (config.json)", "Open Config (config.json)");
            _menuReload.Text = I18n.T("重新加载配置", "Reload Config");
            _menuLanguage.Text = I18n.T("Switch to English", "切换为简体中文");
            _menuAutoStart.Text = I18n.T("开机自动启动", "Start with Windows");
            _menuExit.Text = I18n.T("退出 FolaWake", "Exit FolaWake");
        }

        private void ReloadConfig()
        {
            try
            {
                _config = AppConfig.LoadOrCreate(Log);
                I18n.Apply(_config.UiLanguage);
                ApplyMenuLanguage();
                _logForm.ApplyLanguage();
                _engine.ReloadConfig(_config);
                UpdateUiState(_engine.IsListening);
                Log(I18n.T("配置已重新加载成功。", "Configuration reloaded."));
            }
            catch (Exception ex)
            {
                UpdateUiState(false);
                Log(I18n.T("重载配置失败: ", "Failed to reload config: ") + ex.Message);
            }
        }

        private void ShowLogForm()
        {
            if (_logForm == null || _logForm.IsDisposed) return;

            if (_activeConfigForm != null && !_activeConfigForm.IsDisposed && _activeConfigForm.Visible)
            {
                _activeConfigForm.TopMost = true;
                _activeConfigForm.Activate();
                _activeConfigForm.TopMost = false;
                return;
            }

            if (_logForm.Visible)
            {
                if (_logForm.WindowState == FormWindowState.Minimized)
                {
                    _logForm.WindowState = FormWindowState.Normal;
                }
                _logForm.TopMost = true;
                _logForm.Activate();
                _logForm.TopMost = false;
            }
            else
            {
                _logForm.Show();
                _logForm.WindowState = FormWindowState.Normal;
                _logForm.TopMost = true;
                _logForm.Activate();
                _logForm.TopMost = false;
            }
        }

        private string[] GetDisplayWakeWords()
        {
            string[] source = (_engine != null && _engine.ActiveWakeWords != null && _engine.ActiveWakeWords.Length > 0)
                ? _engine.ActiveWakeWords
                : _config.WakeWords;
            return WakeEngine.FilterDisplayWakeWords(source);
        }

        private void UpdateUiState(bool listening)
        {
            string[] displayWords = GetDisplayWakeWords();
            string primaryWord = displayWords.Length > 0 ? displayWords[0] : "Fola";
            if (listening)
            {
                _trayIcon.Icon = _iconActive;
                _trayIcon.Text = TruncateTip(I18n.T("FolaWake - 监听中 (" + primaryWord + ")", "FolaWake - Listening (" + primaryWord + ")"));
                _menuStatus.Text = I18n.T("● 监听中 (" + primaryWord + ")", "● Listening (" + primaryWord + ")");
                _menuToggle.Text = I18n.T("暂停监听", "Pause Listening");
                _logForm.SetStatus(
                    I18n.T("● 本地离线监听中 | 唤醒词: ", "● Offline Listening | Wake words: ") + string.Join(" / ", displayWords),
                    true);
            }
            else
            {
                _trayIcon.Icon = _iconPaused;
                _trayIcon.Text = TruncateTip(I18n.T("FolaWake - 已暂停", "FolaWake - Paused"));
                _menuStatus.Text = I18n.T("○ 已暂停", "○ Paused");
                _menuToggle.Text = I18n.T("恢复监听", "Resume Listening");
                _logForm.SetStatus(
                    I18n.T("○ 监听已暂停（右键托盘图标可恢复）", "○ Listening paused (right-click tray icon to resume)"),
                    false);
            }
        }

        private static string TruncateTip(string tip)
        {
            // Windows NotifyIcon.Text 最长限制 63 个字符
            if (string.IsNullOrEmpty(tip)) return "FolaWake";
            return tip.Length <= 63 ? tip : tip.Substring(0, 60) + "...";
        }

        private bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    if (val == null) return false;
                    string saved = val.ToString();
                    bool matched = saved.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (matched && saved.IndexOf("--minimized", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        // 兼容旧版自启项：静默迁移补齐 --minimized 参数
                        try
                        {
                            using (RegistryKey writeKey = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
                            {
                                if (writeKey != null)
                                {
                                    writeKey.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\" --minimized");
                                }
                            }
                        }
                        catch { }
                    }
                    return matched;
                }
            }
            catch
            {
                return false;
            }
        }

        private void SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exePath = Application.ExecutablePath;
                        key.SetValue(RunValueName, "\"" + exePath + "\" --minimized");
                        Log(I18n.T("已开启开机自动启动（静默进托盘）。", "Enabled Start with Windows (starts minimized to tray)."));
                    }
                    else
                    {
                        if (key.GetValue(RunValueName) != null)
                        {
                            key.DeleteValue(RunValueName);
                        }
                        Log(I18n.T("已取消开机自动启动。", "Disabled Start with Windows."));
                    }
                }
            }
            catch (Exception ex)
            {
                Log(I18n.T("设置开机自启失败: ", "Failed to update startup setting: ") + ex.Message);
                _menuAutoStart.Checked = IsAutoStartEnabled();
            }
        }

        private void Log(string msg)
        {
            _logForm.AppendLog(msg);
        }

        private void ExitApp()
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            if (_showWindowWaitHandle != null)
            {
                try { _showWindowWaitHandle.Unregister(null); } catch { }
                _showWindowWaitHandle = null;
            }
            if (_showWindowEvent != null)
            {
                try { _showWindowEvent.Dispose(); } catch { }
                _showWindowEvent = null;
            }
            _trayIcon.Visible = false;
            _engine.Dispose();
            _logForm.Dispose();
            _trayIcon.Dispose();
            if (_contextMenu != null) _contextMenu.Dispose();
            if (_iconActive != null) _iconActive.Dispose();
            if (_iconPaused != null) _iconPaused.Dispose();
            ExitThread();
        }

        private static Icon LoadEmbeddedAppIcon()
        {
            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (assoc != null)
                {
                    return (Icon)assoc.Clone();
                }
            }
            catch { }
            return null;
        }

        private static Icon CreateMicTrayIcon(Color bgColor)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(bgColor))
                {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }

                using (SolidBrush white = new SolidBrush(Color.White))
                using (Pen pen = new Pen(Color.White, 2.3f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;

                    g.FillRectangle(white, 12.5f, 7.5f, 7f, 10f);
                    g.FillEllipse(white, 12.5f, 5.5f, 7f, 5f);
                    g.FillEllipse(white, 12.5f, 14.5f, 7f, 5f);

                    g.DrawArc(pen, 9.5f, 11f, 13f, 11f, 0, 180);
                    g.DrawLine(pen, 16f, 22f, 16f, 26f);
                    g.DrawLine(pen, 12f, 26f, 20f, 26f);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
