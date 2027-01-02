using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FolaWake
{
    public class TrayApp : ApplicationContext
    {
        private volatile AppConfig _config;
        private volatile bool _exiting;
        private int _cleanedUp;
        private int _activating;
        private int _diagnosing;

        private readonly WakeEngine _engine;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly LogForm _logForm;
        private volatile ConfigForm _activeConfigForm;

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
        private readonly bool _ownsShowWindowEvent;
        private RegisteredWaitHandle _showWindowWaitHandle;

        private readonly object _configWatcherLock = new object();
        private FileSystemWatcher _configWatcher;
        private System.Threading.Timer _configReloadDebounceTimer;
        private string _lastKnownConfigHash;

        private readonly object _warmupPollLock = new object();
        private System.Threading.Timer _deferredWarmupTimer;
        private int _warmupPollBusy;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public TrayApp(bool startMinimized)
            : this(startMinimized, null)
        {
        }

        public TrayApp(bool startMinimized, EventWaitHandle showWindowEvent)
        {
            List<string> bootLogs = new List<string>();
            _config = AppConfig.LoadOrCreate(delegate(string m) { bootLogs.Add(m); });
            I18n.Apply(_config.UiLanguage);
            _lastKnownConfigHash = AppConfig.ComputeFileHash(AppConfig.GetConfigPath());

            _logForm = new LogForm();
            _logForm.ToggleListenRequested += delegate { ToggleListening(); };
            _logForm.TestWakeRequested += delegate { TriggerManualWake(); };
            _logForm.OpenConfigRequested += delegate { OpenConfigFile(); };
            _logForm.ReloadConfigRequested += delegate { ReloadConfig(); };
            _logForm.DiagnosticsRequested += delegate { RunDiagnosticsAsync(); };
            _logForm.AudioLevelProvider = delegate
            {
                if (_exiting || _engine == null) return 0;
                return _engine.CurrentAudioLevel;
            };

            // 优先使用编译嵌入的专属应用图标，暂停态基于同一图标生成灰度 + 暂停角标以保持视觉统一
            Icon embeddedIcon = LoadEmbeddedAppIcon();
            _iconActive = (embeddedIcon != null) ? embeddedIcon : CreateMicTrayIcon(Color.FromArgb(34, 197, 94));
            _iconPaused = (embeddedIcon != null) ? CreatePausedTrayIcon(embeddedIcon) : CreateMicTrayIcon(Color.FromArgb(148, 163, 184));
            _logForm.Icon = _iconActive;
            _logForm.ApplyLanguage();

            for (int i = 0; i < bootLogs.Count; i++)
            {
                Log(bootLogs[i]);
            }

            // 显式迁移旧版开机自启项（与只读查询彻底分离）
            StartupManager.MigrateLegacyAutoStartIfNeeded(Log);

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
            _menuAutoStart.CheckOnClick = false;
            _menuAutoStart.Checked = StartupManager.IsAutoStartEnabled();
            _menuAutoStart.Click += delegate { ToggleAutoStart(); };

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
            _engine.LogMessage += OnEngineLogMessage;
            _engine.WakeDetected += OnWakeDetected;
            _engine.ListeningStateChanged += OnEngineListeningStateChanged;

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            if (showWindowEvent != null)
            {
                _showWindowEvent = showWindowEvent;
                _ownsShowWindowEvent = false;
            }
            else
            {
                try
                {
                    _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.WakeWindowEventName);
                    _ownsShowWindowEvent = true;
                }
                catch
                {
                    _showWindowEvent = null;
                    _ownsShowWindowEvent = false;
                }
            }
            RegisterSecondInstanceWakeListener();
            StartConfigFileWatcher();
            StartListening(true, startMinimized);

            // 手动启动时默认展示主控制面板，避免用户不知道是否已打开；开机自启 (--minimized) 则静默进托盘
            if (!startMinimized)
            {
                ShowLogForm();
            }
        }

        private void OnEngineLogMessage(string message)
        {
            if (_exiting) return;
            Log(message);
        }

        private void OnEngineListeningStateChanged(bool listening)
        {
            if (_exiting) return;
            RunOnUiThread(delegate { UpdateUiState(listening); });
        }

        private bool ShouldAbortWarmup()
        {
            return _exiting || Interlocked.CompareExchange(ref _activating, 0, 0) != 0;
        }

        private void StopDeferredWarmupTimer()
        {
            lock (_warmupPollLock)
            {
                if (_deferredWarmupTimer != null)
                {
                    try { _deferredWarmupTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
                    try { _deferredWarmupTimer.Dispose(); } catch { }
                    _deferredWarmupTimer = null;
                }
            }
        }

        private void ScheduleWarmupOrDeferredPoll(AppConfig cfg, int immediateDelayMs)
        {
            if (_exiting || cfg == null) return;
            StopDeferredWarmupTimer();

            bool hasTarget = false;
            try
            {
                hasTarget = WindowActivator.HasTargetProcessWindow(cfg);
            }
            catch
            {
                hasTarget = false;
            }

            if (hasTarget)
            {
                if (!ShouldAbortWarmup())
                {
                    WindowActivator.WarmupTargetWindowAsync(cfg, Log, immediateDelayMs, ShouldAbortWarmup);
                }
                return;
            }

            lock (_warmupPollLock)
            {
                if (_exiting) return;
                if (_deferredWarmupTimer != null)
                {
                    try { _deferredWarmupTimer.Dispose(); } catch { }
                    _deferredWarmupTimer = null;
                }
                _deferredWarmupTimer = new System.Threading.Timer(
                    OnDeferredWarmupPollTick,
                    null,
                    30000,
                    30000);
            }
        }

        private void OnDeferredWarmupPollTick(object state)
        {
            if (_exiting || Interlocked.CompareExchange(ref _activating, 0, 0) != 0)
            {
                return;
            }
            if (Interlocked.CompareExchange(ref _warmupPollBusy, 1, 0) != 0)
            {
                return;
            }

            try
            {
                if (_exiting || Interlocked.CompareExchange(ref _activating, 0, 0) != 0)
                {
                    return;
                }

                AppConfig snapshot = _config;
                if (snapshot == null) return;

                if (WindowActivator.HasTargetProcessWindow(snapshot))
                {
                    StopDeferredWarmupTimer();
                    if (!_exiting && Interlocked.CompareExchange(ref _activating, 0, 0) == 0)
                    {
                        Log(I18n.T(
                            "检测到目标进程窗口已就绪，正在后台执行一次延迟无感预热...",
                            "Target process window detected; running one-time deferred silent warmup in background..."));
                        WindowActivator.WarmupTargetWindowAsync(snapshot, Log, 500, ShouldAbortWarmup);
                    }
                }
            }
            catch
            {
                // 延迟预热探测异常安全忽略，避免后台线程崩溃
            }
            finally
            {
                Interlocked.Exchange(ref _warmupPollBusy, 0);
            }
        }

        private void RegisterSecondInstanceWakeListener()
        {
            if (_showWindowEvent == null) return;
            try
            {
                _showWindowWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _showWindowEvent,
                    delegate
                    {
                        if (_exiting) return;
                        RunOnUiThread(ShowLogForm);
                    },
                    null,
                    -1,
                    false);
            }
            catch { }
        }

        private void StartConfigFileWatcher()
        {
            try
            {
                string configPath = AppConfig.GetConfigPath();
                string dir = Path.GetDirectoryName(configPath);
                string fileName = Path.GetFileName(configPath);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName) || !Directory.Exists(dir))
                {
                    return;
                }

                _configReloadDebounceTimer = new System.Threading.Timer(
                    OnConfigReloadDebounceElapsed,
                    null,
                    Timeout.Infinite,
                    Timeout.Infinite);

                FileSystemWatcher watcher = new FileSystemWatcher(dir, fileName);
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime;
                watcher.Changed += OnConfigFileChanged;
                watcher.Created += OnConfigFileChanged;
                watcher.Renamed += OnConfigFileRenamed;
                watcher.EnableRaisingEvents = true;
                _configWatcher = watcher;
            }
            catch (Exception ex)
            {
                Log(I18n.T("配置文件自动热监听初始化失败（不影响手动重载）: ", "Config auto-watch init failed (manual reload still works): ") + ex.Message);
            }
        }

        private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
        {
            ScheduleDebouncedConfigReload();
        }

        private void OnConfigFileRenamed(object sender, RenamedEventArgs e)
        {
            string targetName = Path.GetFileName(AppConfig.GetConfigPath());
            if (string.Equals(e.Name, targetName, StringComparison.OrdinalIgnoreCase))
            {
                ScheduleDebouncedConfigReload();
            }
        }

        private void ScheduleDebouncedConfigReload()
        {
            if (_exiting) return;
            lock (_configWatcherLock)
            {
                if (_exiting || _configReloadDebounceTimer == null) return;
                try
                {
                    _configReloadDebounceTimer.Change(500, Timeout.Infinite);
                }
                catch { }
            }
        }

        private void OnConfigReloadDebounceElapsed(object state)
        {
            if (_exiting) return;

            try
            {
                string configPath = AppConfig.GetConfigPath();
                string raw = ReadConfigTextWithRetry(configPath);
                if (raw == null || _exiting) return;

                string contentHash = AppConfig.ComputeContentHash(raw);
                lock (_configWatcherLock)
                {
                    if (string.Equals(contentHash, _lastKnownConfigHash, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                // 使用局部快照读取 volatile 字段，防止跨线程关闭置空瞬间触发 NRE
                ConfigForm activeCfg = _activeConfigForm;
                if (activeCfg != null && !activeCfg.IsDisposed)
                {
                    Log(I18n.T(
                        "检测到 config.json 被外部修改，因配置窗口正处于打开状态暂未自动覆盖；关闭配置窗口后可点击“重载”生效。",
                        "External change to config.json detected while Settings window is open. Close Settings and click Reload to apply."));
                    return;
                }

                AppConfig parsed;
                try
                {
                    parsed = AppConfig.ParseStrict(raw);
                }
                catch (Exception ex)
                {
                    // 解析或语义校验失败时保留内存旧配置并打日志，不中断监听
                    Log(I18n.T("检测到 config.json 外部变更，但解析/校验失败（已保留当前生效配置）: ", "External config.json change failed validation (keeping active config): ") + ex.Message);
                    return;
                }

                lock (_configWatcherLock)
                {
                    _lastKnownConfigHash = contentHash;
                }

                RunOnUiThread(delegate
                {
                    if (_exiting) return;
                    ApplyNewConfig(parsed, I18n.T("检测到 config.json 外部变更，已自动热重载生效。", "External config.json change detected and hot-reloaded."));
                });
            }
            catch (Exception ex)
            {
                if (!_exiting)
                {
                    Log(I18n.T("配置热监听回调异常（已安全忽略）: ", "Config watcher callback error (safely ignored): ") + ex.Message);
                }
            }
        }

        private static string ReadConfigTextWithRetry(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader reader = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (IOException)
                {
                    if (attempt < 3)
                    {
                        Thread.Sleep(120);
                    }
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (_exiting) return;
            if (e.Mode == PowerModes.Resume)
            {
                Log(I18n.T(
                    "检测到系统从休眠恢复，正在通知语音引擎自愈重连...",
                    "System resume from sleep detected, notifying wake engine to reconnect..."));

                try
                {
                    if (_engine != null)
                    {
                        _engine.NotifySystemResume();
                    }
                }
                catch (Exception ex)
                {
                    Log(I18n.T("休眠恢复通知失败: ", "Failed to notify engine on resume: ") + ex.Message);
                }

                // 仅当用户期望保持监听且当前未处于激活流程时，在后台做轻量无感 UIA 预热（未启动目标进程时挂起 30s 延迟预热）
                if (_engine != null && _engine.WantListening && !ShouldAbortWarmup())
                {
                    ScheduleWarmupOrDeferredPoll(_config, 1500);
                }
            }
        }

        private void RunOnUiThread(Action action)
        {
            if (_exiting || _logForm == null || _logForm.IsDisposed || action == null) return;
            if (_logForm.InvokeRequired)
            {
                try
                {
                    _logForm.BeginInvoke(new Action(delegate
                    {
                        if (_exiting || _logForm.IsDisposed) return;
                        action();
                    }));
                }
                catch { }
            }
            else
            {
                action();
            }
        }

        private void StartListening(bool isStartup, bool silentOnError)
        {
            if (_exiting) return;
            try
            {
                _engine.Start();
                UpdateUiState(true);
                if (isStartup)
                {
                    ScheduleWarmupOrDeferredPoll(_config, 1200);
                }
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

                // 静默启动 (--minimized) 失败时，即便关闭了唤醒气泡也必须给出可见错误提示，避免静默失聪
                if (silentOnError || _config.ShowTrayBalloonOnWake)
                {
                    try
                    {
                        _trayIcon.ShowBalloonTip(
                            5000,
                            I18n.T("FolaWake 启动失败", "FolaWake Start Failed"),
                            ex.Message,
                            ToolTipIcon.Error);
                    }
                    catch { }
                }

                if (!silentOnError)
                {
                    ShowLogForm();
                }
            }
        }

        private void ToggleListening()
        {
            if (_exiting) return;
            if (_engine.IsListening || _engine.WantListening)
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
            if (_exiting) return;
            if (Interlocked.CompareExchange(ref _activating, 1, 0) != 0)
            {
                try { _engine.ResetCooldown(); } catch { }
                return;
            }
            AppConfig snapshot = _config;

            // 在独立后台线程执行 UIA 激活，避免阻塞 SAPI 识别回调；UI 通知切回主线程
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_exiting) return;
                    ActivationResult result = WindowActivator.ActivateVoice(snapshot, Log);
                    if (_exiting) return;

                    if (result != null && result.Success && result.AlreadyActive)
                    {
                        int extendedSeconds = Math.Max(snapshot.CooldownSeconds * 3, 15);
                        try
                        {
                            if (_engine != null)
                            {
                                _engine.ExtendCooldownSeconds(extendedSeconds);
                            }
                        }
                        catch { }
                        Log(string.Format(
                            CultureInfo.InvariantCulture,
                            I18n.T(
                                "语音模式已在运行，智能延长冷却至 {0} 秒以避免对话中重复扫描。",
                                "Voice mode is already active; extended cooldown to {0}s to avoid repeated scans during conversation."),
                            extendedSeconds));
                    }

                    if (snapshot.ShowTrayBalloonOnWake)
                    {
                        RunOnUiThread(delegate
                        {
                            if (_exiting || _trayIcon == null) return;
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
            if (_exiting) return;
            if (Interlocked.CompareExchange(ref _activating, 1, 0) != 0) return;
            AppConfig snapshot = _config;
            Log(I18n.T("手动触发测试唤醒...", "Triggering manual wake test..."));
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_exiting) return;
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
            if (_exiting) return;
            ConfigForm activeCfg = _activeConfigForm;
            if (activeCfg != null && !activeCfg.IsDisposed)
            {
                activeCfg.TopMost = true;
                activeCfg.Activate();
                activeCfg.TopMost = false;
                return;
            }

            string path = AppConfig.GetConfigPath();
            if (!File.Exists(path))
            {
                try
                {
                    string hash = AppConfig.Save(_config, path);
                    lock (_configWatcherLock)
                    {
                        _lastKnownConfigHash = hash;
                    }
                }
                catch (Exception ex)
                {
                    Log(I18n.T("初始化配置文件失败: ", "Failed to initialize config file: ") + ex.Message);
                }
            }

            try
            {
                using (ConfigForm form = new ConfigForm(path))
                {
                    _activeConfigForm = form;
                    form.Icon = _iconActive;
                    form.ConfigSaved += delegate
                    {
                        if (!string.IsNullOrEmpty(form.LastSavedHash))
                        {
                            lock (_configWatcherLock)
                            {
                                _lastKnownConfigHash = form.LastSavedHash;
                            }
                        }
                        ReloadConfig();
                    };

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
            if (_exiting) return;
            string targetLang = I18n.IsChinese ? "en" : "zh";
            string path = AppConfig.GetConfigPath();
            AppConfig previous = _config;

            I18n.Apply(targetLang);

            bool shouldReloadEngine = false;
            AppConfig nextConfig = previous;

            if (File.Exists(path))
            {
                string raw = ReadConfigTextWithRetry(path);
                if (raw == null)
                {
                    // 文件被锁定无法读取：仅切换内存 UI 语言，不覆写磁盘
                    if (nextConfig != null) nextConfig.UiLanguage = targetLang;
                    Log(I18n.T(
                        "读取 config.json 失败，仅在内存中切换界面语言（未覆写磁盘文件）。",
                        "Unable to read config.json; switched UI language in memory without overwriting disk file."));
                }
                else
                {
                    try
                    {
                        AppConfig diskCfg = AppConfig.ParseStrict(raw);
                        diskCfg.UiLanguage = targetLang;
                        string savedHash = AppConfig.Save(diskCfg, path);
                        lock (_configWatcherLock)
                        {
                            _lastKnownConfigHash = savedHash;
                        }
                        shouldReloadEngine = HasEngineConfigChanged(previous, diskCfg);
                        nextConfig = diskCfg;
                    }
                    catch (InvalidOperationException ex)
                    {
                        // 磁盘 JSON 存在语法或参数错误：切勿用默认值覆写，保护用户自定义配置
                        if (nextConfig != null) nextConfig.UiLanguage = targetLang;
                        Log(I18n.T(
                            "警告：磁盘 config.json 存在语法或校验错误，已仅切换内存语言且未覆写磁盘（请修复配置）: ",
                            "Warning: disk config.json has syntax or validation errors; switched UI language in memory only without overwriting disk: ") + ex.Message);
                    }
                    catch (ArgumentException ex)
                    {
                        if (nextConfig != null) nextConfig.UiLanguage = targetLang;
                        Log(I18n.T(
                            "警告：磁盘 config.json JSON 格式无效，已仅切换内存语言且未覆写磁盘（请修复配置）: ",
                            "Warning: disk config.json has invalid JSON syntax; switched UI language in memory only without overwriting disk: ") + ex.Message);
                    }
                    catch (Exception ex)
                    {
                        if (nextConfig != null) nextConfig.UiLanguage = targetLang;
                        Log(I18n.T("保存语言设置失败: ", "Failed to save language setting: ") + ex.Message);
                    }
                }
            }
            else
            {
                if (nextConfig == null) nextConfig = new AppConfig();
                nextConfig.UiLanguage = targetLang;
                try
                {
                    string savedHash = AppConfig.Save(nextConfig, path);
                    lock (_configWatcherLock)
                    {
                        _lastKnownConfigHash = savedHash;
                    }
                }
                catch (Exception ex)
                {
                    Log(I18n.T("保存语言设置失败: ", "Failed to save language setting: ") + ex.Message);
                }
            }

            string prevTarget = (previous != null) ? AppConfig.NormalizeProcessName(previous.TargetProcessName) : "";
            string nextTarget = (nextConfig != null) ? AppConfig.NormalizeProcessName(nextConfig.TargetProcessName) : "";

            _config = nextConfig;
            ApplyMenuLanguage();
            _logForm.ApplyLanguage();
            if (shouldReloadEngine && _engine != null)
            {
                try
                {
                    _engine.ReloadConfig(_config);
                }
                catch (Exception ex)
                {
                    Log(I18n.T("同步磁盘新配置到语音引擎失败: ", "Failed to sync updated disk config to speech engine: ") + ex.Message);
                }
            }
            if (!string.Equals(prevTarget, nextTarget, StringComparison.OrdinalIgnoreCase))
            {
                ScheduleWarmupOrDeferredPoll(_config, 800);
            }
            UpdateUiState(_engine != null && _engine.IsListening);
            Log(I18n.T("界面语言已切换为简体中文。", "UI language switched to English."));
        }

        private static bool HasEngineConfigChanged(AppConfig a, AppConfig b)
        {
            if (a == null || b == null) return true;
            if (!string.Equals(a.Culture, b.Culture, StringComparison.OrdinalIgnoreCase)) return true;
            if (Math.Abs(a.ConfidenceThreshold - b.ConfidenceThreshold) > 0.0001) return true;
            if (a.CooldownSeconds != b.CooldownSeconds) return true;
            if (a.EndSilenceTimeoutMs != b.EndSilenceTimeoutMs) return true;
            if (a.PlayBeep != b.PlayBeep) return true;
            if (a.LogBackgroundSpeech != b.LogBackgroundSpeech) return true;

            string[] wa = a.WakeWords ?? new string[0];
            string[] wb = b.WakeWords ?? new string[0];
            if (wa.Length != wb.Length) return true;
            for (int i = 0; i < wa.Length; i++)
            {
                if (!string.Equals(wa[i], wb[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private void ToggleAutoStart()
        {
            if (_exiting) return;
            bool desired = !_menuAutoStart.Checked;
            string error;
            bool actual = StartupManager.SetAutoStart(desired, Log, out error);
            _menuAutoStart.Checked = actual;
            if (!string.IsNullOrEmpty(error))
            {
                MessageBox.Show(
                    I18n.T("修改开机自启失败：\n", "Failed to update Start with Windows:\n") + error,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void ApplyMenuLanguage()
        {
            _menuTest.Text = I18n.T("立即测试唤醒", "Test Wake Now");
            _menuLogs.Text = I18n.T("查看实时日志", "View Live Log");
            _menuConfig.Text = I18n.T("打开配置中心 (config.json)", "Open Settings (config.json)");
            _menuReload.Text = I18n.T("重新加载配置", "Reload Config");
            _menuLanguage.Text = I18n.T("Switch to English", "切换为简体中文");
            _menuAutoStart.Text = I18n.T("开机自动启动", "Start with Windows");
            _menuExit.Text = I18n.T("退出 FolaWake", "Exit FolaWake");
        }

        private void ReloadConfig()
        {
            if (_exiting) return;
            string path = AppConfig.GetConfigPath();
            try
            {
                string raw = ReadConfigTextWithRetry(path);
                AppConfig nextConfig;
                if (raw != null)
                {
                    nextConfig = AppConfig.ParseStrict(raw);
                    string hash = AppConfig.ComputeContentHash(raw);
                    lock (_configWatcherLock)
                    {
                        _lastKnownConfigHash = hash;
                    }
                }
                else
                {
                    nextConfig = AppConfig.LoadOrCreate(Log);
                    lock (_configWatcherLock)
                    {
                        _lastKnownConfigHash = AppConfig.ComputeFileHash(path);
                    }
                }

                ApplyNewConfig(nextConfig, I18n.T("配置已重新加载成功。", "Configuration reloaded."));
            }
            catch (Exception ex)
            {
                Log(I18n.T("重载配置失败（已保留当前生效配置）: ", "Failed to reload config (keeping current active config): ") + ex.Message);
            }
        }

        private void ApplyNewConfig(AppConfig nextConfig, string successLog)
        {
            if (_exiting || nextConfig == null) return;
            try
            {
                string prevTarget = (_config != null) ? AppConfig.NormalizeProcessName(_config.TargetProcessName) : "";
                string nextTarget = AppConfig.NormalizeProcessName(nextConfig.TargetProcessName);

                _config = nextConfig;
                I18n.Apply(_config.UiLanguage);
                ApplyMenuLanguage();
                _logForm.ApplyLanguage();
                _engine.ReloadConfig(_config);
                if (!string.Equals(prevTarget, nextTarget, StringComparison.OrdinalIgnoreCase))
                {
                    ScheduleWarmupOrDeferredPoll(_config, 800);
                }
                UpdateUiState(_engine.IsListening);
                if (!string.IsNullOrEmpty(successLog))
                {
                    Log(successLog);
                }
            }
            catch (Exception ex)
            {
                UpdateUiState(false);
                Log(I18n.T("应用新配置失败: ", "Failed to apply new config: ") + ex.Message);
            }
        }

        private void RunDiagnosticsAsync()
        {
            if (_exiting) return;
            if (Interlocked.CompareExchange(ref _activating, 0, 0) != 0)
            {
                Log(I18n.T("当前正在执行语音唤醒激活，已避让本次诊断，请稍后再试。", "Voice activation is in progress; skipping diagnostics for now."));
                return;
            }
            if (Interlocked.CompareExchange(ref _diagnosing, 1, 0) != 0)
            {
                return;
            }

            AppConfig snapshot = _config;
            Log(I18n.T("正在后台执行一键只读诊断...", "Running read-only diagnostics in background..."));

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_exiting) return;
                    string report = BuildDiagnosticReport(snapshot);
                    if (_exiting) return;
                    RunOnUiThread(delegate
                    {
                        if (_exiting || _logForm == null || _logForm.IsDisposed) return;
                        _logForm.ShowDiagnosticReport(report);
                    });
                }
                catch (Exception ex)
                {
                    Log(I18n.T("一键诊断失败: ", "Diagnostics failed: ") + ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref _diagnosing, 0);
                }
            });
        }

        private string BuildDiagnosticReport(AppConfig snapshot)
        {
            StringBuilder sb = new StringBuilder();
            string sep = "============================================================";

            sb.AppendLine(sep);
            sb.AppendLine(I18n.T("FolaWake 一键诊断报告", "FolaWake Diagnostic Report"));
            sb.AppendLine(I18n.T("生成时间: ", "Generated At: ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine(sep);
            sb.AppendLine();

            // 1. 环境与显示
            sb.AppendLine(I18n.T("[1] 运行环境与显示 (OS / DPI / App)", "[1] Environment & Display (OS / DPI / App)"));
            sb.AppendLine("  App Version : " + GetAppVersionString());
            sb.AppendLine("  Executable  : " + Application.ExecutablePath);
            sb.AppendLine("  Config Path : " + AppConfig.GetConfigPath());
            sb.AppendLine("  OS Version  : " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " (x64 OS)" : " (x86 OS)"));
            sb.AppendLine("  Process Bit : " + (Environment.Is64BitProcess ? "64-bit" : "32-bit"));
            sb.AppendLine("  Display DPI : " + GetCurrentDpiDescription());
            sb.AppendLine("  Auto-Start  : " + (StartupManager.IsAutoStartEnabled() ? "Enabled" : "Disabled"));
            sb.AppendLine();

            // 2. 权限与 UIPI 对比
            sb.AppendLine(I18n.T("[2] 进程权限与 UIPI 隔离对比", "[2] Privileges & UIPI Comparison"));
            bool isElevated = IsCurrentProcessElevated();
            sb.AppendLine("  FolaWake Elevated : " + (isElevated ? "Yes (Administrator)" : "No (Standard User)"));
            sb.AppendLine("  Target Process    : " + AppConfig.NormalizeProcessName(snapshot.TargetProcessName));
            sb.AppendLine("  UIPI Check        : " + CheckTargetProcessPrivilegeAccess(snapshot.TargetProcessName, isElevated));
            sb.AppendLine();

            // 3. 离线语音引擎与语音包
            sb.AppendLine(I18n.T("[3] 离线语音识别引擎与语音包", "[3] Offline Speech Engine & Installed Packs"));
            try
            {
                string engineSummary = _engine != null ? _engine.GetDiagnosticSummary() : "(Engine unavailable)";
                AppendIndentedBlock(sb, engineSummary, "  ");
            }
            catch (Exception ex)
            {
                sb.AppendLine("  Error: " + ex.Message);
            }
            sb.AppendLine();

            // 4. 目标窗口只读 UIA 探查
            sb.AppendLine(I18n.T("[4] 目标窗口只读 UIA 探查快照", "[4] Target Window Read-Only UIA Snapshot"));
            if (Interlocked.CompareExchange(ref _activating, 0, 0) != 0)
            {
                sb.AppendLine(I18n.T("  已跳过：当前正在执行语音唤醒激活。", "  Skipped: Voice activation is currently running."));
            }
            else
            {
                try
                {
                    string uiaSummary = WindowActivator.RunDiagnosticSnapshot(snapshot);
                    AppendIndentedBlock(sb, uiaSummary, "  ");
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  Error: " + ex.Message);
                }
            }

            return sb.ToString();
        }

        private static void AppendIndentedBlock(StringBuilder sb, string text, string indent)
        {
            if (string.IsNullOrEmpty(text))
            {
                sb.Append(indent).AppendLine("(empty)");
                return;
            }
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(indent).AppendLine(lines[i]);
            }
        }

        private static string GetAppVersionString()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                Version v = asm.GetName().Version;
                return v != null ? v.ToString() : "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        private static string GetCurrentDpiDescription()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    int scale = (int)Math.Round(g.DpiX / 96.0 * 100.0);
                    return string.Format(CultureInfo.InvariantCulture, "{0}x{1} DPI ({2}%)", (int)g.DpiX, (int)g.DpiY, scale);
                }
            }
            catch
            {
                return "unknown";
            }
        }

        private static bool IsCurrentProcessElevated()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null) return false;
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string CheckTargetProcessPrivilegeAccess(string targetProcessName, bool selfElevated)
        {
            string normalized = AppConfig.NormalizeProcessName(targetProcessName);
            if (string.IsNullOrEmpty(normalized))
            {
                return I18n.T("目标进程名为空", "Target process name is empty");
            }

            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(normalized);
                if (procs == null || procs.Length == 0)
                {
                    return I18n.T("未检测到运行中的目标进程", "Target process is not currently running");
                }

                int accessible = 0;
                int denied = 0;
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        IntPtr handle = procs[i].Handle;
                        if (handle != IntPtr.Zero) accessible++;
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        denied++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        denied++;
                    }
                    catch { }
                }

                if (denied > 0 && !selfElevated)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        I18n.T(
                            "警告：发现 {0} 个目标进程无法打开句柄（目标可能以管理员运行，而 FolaWake 为普通权限，UIPI 将阻断置顶与点击！）",
                            "WARNING: {0} target process(es) denied handle access (target may be elevated while FolaWake is standard user; UIPI may block focus/clicks)."),
                        denied);
                }

                return string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T("正常（共 {0} 个进程，可访问 {1} 个）", "OK ({0} process(es) found, {1} accessible)"),
                    procs.Length,
                    accessible);
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                if (procs != null)
                {
                    for (int i = 0; i < procs.Length; i++)
                    {
                        try { procs[i].Dispose(); } catch { }
                    }
                }
            }
        }

        private void ShowLogForm()
        {
            if (_exiting || _logForm == null || _logForm.IsDisposed) return;

            ConfigForm activeCfg = _activeConfigForm;
            if (activeCfg != null && !activeCfg.IsDisposed && activeCfg.Visible)
            {
                activeCfg.TopMost = true;
                activeCfg.Activate();
                activeCfg.TopMost = false;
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
            AppConfig cfg = _config;
            string[] source = (_engine != null && _engine.ActiveWakeWords != null && _engine.ActiveWakeWords.Length > 0)
                ? _engine.ActiveWakeWords
                : (cfg != null ? cfg.WakeWords : new string[0]);
            return WakeEngine.FilterDisplayWakeWords(source);
        }

        private void UpdateUiState(bool listening)
        {
            if (_exiting || _trayIcon == null || _logForm == null || _logForm.IsDisposed) return;

            string[] displayWords = GetDisplayWakeWords();
            string primaryWord = displayWords.Length > 0 ? displayWords[0] : "Fola";
            bool reconnecting = !listening && _engine != null && _engine.WantListening;

            if (listening)
            {
                _trayIcon.Icon = _iconActive;
                _trayIcon.Text = TruncateTip(I18n.T("FolaWake - 监听中 (" + primaryWord + ")", "FolaWake - Listening (" + primaryWord + ")"));
                _menuStatus.Text = I18n.T("● 监听中 (" + primaryWord + ")", "● Listening (" + primaryWord + ")");
                _menuToggle.Text = I18n.T("暂停监听", "Pause Listening");
                _logForm.SetStatus(
                    I18n.T("● 本地离线监听中 | 唤醒词: ", "● Offline Listening | Wake words: ") + string.Join(" / ", displayWords),
                    true,
                    false);
            }
            else if (reconnecting)
            {
                _trayIcon.Icon = _iconPaused;
                _trayIcon.Text = TruncateTip(I18n.T("FolaWake - 自动重连中...", "FolaWake - Reconnecting..."));
                _menuStatus.Text = I18n.T("◐ 自动重连中...", "◐ Reconnecting...");
                _menuToggle.Text = I18n.T("停止重连", "Stop Reconnecting");
                _logForm.SetStatus(
                    I18n.T("◐ 音频连接中断，正在后台自动重连...", "◐ Audio disconnected, reconnecting in background..."),
                    false,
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
                    false,
                    false);
            }
        }

        private static string TruncateTip(string tip)
        {
            // Windows NotifyIcon.Text 最长限制 63 个字符
            if (string.IsNullOrEmpty(tip)) return "FolaWake";
            return tip.Length <= 63 ? tip : tip.Substring(0, 60) + "...";
        }

        private void Log(string msg)
        {
            if (_exiting || _logForm == null || _logForm.IsDisposed) return;
            _logForm.AppendLog(msg);
        }

        private void ExitApp()
        {
            _exiting = true;

            // 先关闭正在打开的模态配置窗口及诊断弹窗，避免模态消息循环期间销毁父窗体和共享图标
            ConfigForm activeCfg = _activeConfigForm;
            if (activeCfg != null && !activeCfg.IsDisposed)
            {
                try { activeCfg.Close(); } catch { }
            }
            if (_logForm != null && !_logForm.IsDisposed)
            {
                try { _logForm.CloseOwnedDialogs(); } catch { }
            }

            CleanupResources();
            ExitThread();
        }

        private void CleanupResources()
        {
            _exiting = true;
            if (Interlocked.Exchange(ref _cleanedUp, 1) != 0)
            {
                return;
            }

            ConfigForm activeCfg = _activeConfigForm;
            if (activeCfg != null && !activeCfg.IsDisposed)
            {
                try { activeCfg.Close(); } catch { }
            }
            if (_logForm != null && !_logForm.IsDisposed)
            {
                try { _logForm.CloseOwnedDialogs(); } catch { }
            }

            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }

            StopDeferredWarmupTimer();

            lock (_configWatcherLock)
            {
                if (_configWatcher != null)
                {
                    try
                    {
                        _configWatcher.EnableRaisingEvents = false;
                        _configWatcher.Changed -= OnConfigFileChanged;
                        _configWatcher.Created -= OnConfigFileChanged;
                        _configWatcher.Renamed -= OnConfigFileRenamed;
                        _configWatcher.Dispose();
                    }
                    catch { }
                    _configWatcher = null;
                }

                if (_configReloadDebounceTimer != null)
                {
                    try { _configReloadDebounceTimer.Dispose(); } catch { }
                    _configReloadDebounceTimer = null;
                }
            }

            // 同步安全注销单实例等待句柄，确保回调不再触发后再释放事件
            RegisteredWaitHandle waitHandle = _showWindowWaitHandle;
            _showWindowWaitHandle = null;
            if (waitHandle != null)
            {
                try
                {
                    using (ManualResetEvent unregistered = new ManualResetEvent(false))
                    {
                        if (waitHandle.Unregister(unregistered))
                        {
                            unregistered.WaitOne(1000);
                        }
                    }
                }
                catch { }
            }

            if (_ownsShowWindowEvent && _showWindowEvent != null)
            {
                try { _showWindowEvent.Dispose(); } catch { }
                _showWindowEvent = null;
            }

            if (_engine != null)
            {
                try
                {
                    _engine.LogMessage -= OnEngineLogMessage;
                    _engine.WakeDetected -= OnWakeDetected;
                    _engine.ListeningStateChanged -= OnEngineListeningStateChanged;
                    _engine.Dispose();
                }
                catch { }
            }

            if (_trayIcon != null)
            {
                try
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
                catch { }
            }

            if (_logForm != null)
            {
                try
                {
                    _logForm.AudioLevelProvider = null;
                    if (!_logForm.IsDisposed) _logForm.Dispose();
                }
                catch { }
            }

            if (_contextMenu != null)
            {
                try { _contextMenu.Dispose(); } catch { }
            }

            if (_iconActive != null)
            {
                try { _iconActive.Dispose(); } catch { }
            }

            if (_iconPaused != null)
            {
                try { _iconPaused.Dispose(); } catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CleanupResources();
            }
            base.Dispose(disposing);
        }

        private static Icon LoadEmbeddedAppIcon()
        {
            try
            {
                using (Icon assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (assoc != null)
                    {
                        return (Icon)assoc.Clone();
                    }
                }
            }
            catch { }
            return null;
        }

        private static Icon CreatePausedTrayIcon(Icon baseIcon)
        {
            if (baseIcon == null)
            {
                return CreateMicTrayIcon(Color.FromArgb(148, 163, 184));
            }

            try
            {
                using (Bitmap srcBmp = baseIcon.ToBitmap())
                using (Bitmap dstBmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(dstBmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    ColorMatrix grayMatrix = new ColorMatrix(new float[][]
                    {
                        new float[] { 0.30f, 0.30f, 0.30f, 0f, 0f },
                        new float[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                        new float[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                        new float[] { 0f,    0f,    0f,    0.85f, 0f },
                        new float[] { 0.08f, 0.08f, 0.08f, 0f, 1f }
                    });

                    using (ImageAttributes attrs = new ImageAttributes())
                    {
                        attrs.SetColorMatrix(grayMatrix);
                        g.DrawImage(
                            srcBmp,
                            new Rectangle(0, 0, 32, 32),
                            0,
                            0,
                            srcBmp.Width,
                            srcBmp.Height,
                            GraphicsUnit.Pixel,
                            attrs);
                    }

                    // 右下角叠加高对比度暂停角标 (||)
                    using (SolidBrush badgeBg = new SolidBrush(Color.FromArgb(240, 51, 65, 85)))
                    using (Pen badgeBorder = new Pen(Color.FromArgb(230, 226, 232, 240), 1.4f))
                    using (SolidBrush barBrush = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(badgeBg, 17f, 17f, 14f, 14f);
                        g.DrawEllipse(badgeBorder, 17.5f, 17.5f, 13f, 13f);
                        g.FillRectangle(barBrush, 21.1f, 20.5f, 2.2f, 7f);
                        g.FillRectangle(barBrush, 24.7f, 20.5f, 2.2f, 7f);
                    }

                    IntPtr hIcon = dstBmp.GetHicon();
                    try
                    {
                        using (Icon tmp = Icon.FromHandle(hIcon))
                        {
                            return (Icon)tmp.Clone();
                        }
                    }
                    finally
                    {
                        DestroyIcon(hIcon);
                    }
                }
            }
            catch
            {
                return CreateMicTrayIcon(Color.FromArgb(148, 163, 184));
            }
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
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
