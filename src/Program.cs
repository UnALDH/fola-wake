using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FolaWake
{
    internal static class Program
    {
        public const string WakeWindowEventName = "Local\\FolaWake_ShowWindow_Event";
        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static void EnableHighDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                {
                    return;
                }
            }
            catch { }

            try
            {
                if (SetProcessDpiAwareness(2) == 0)
                {
                    return;
                }
            }
            catch { }

            try
            {
                SetProcessDPIAware();
            }
            catch { }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            EnableHighDpiAwareness();

            bool startMinimized = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "-m", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\FolaWake_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    HandleSecondInstance();
                    return;
                }

                EventWaitHandle showWindowEvent = null;
                try
                {
                    // 在拿到单实例 Mutex 后立即创建唤醒事件，彻底消除冷启动双开竞态
                    try
                    {
                        showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeWindowEventName);
                    }
                    catch
                    {
                        showWindowEvent = null;
                    }

                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (TrayApp app = new TrayApp(startMinimized, showWindowEvent))
                    {
                        Application.Run(app);
                    }
                }
                finally
                {
                    if (showWindowEvent != null)
                    {
                        try { showWindowEvent.Dispose(); } catch { }
                    }
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        private static void HandleSecondInstance()
        {
            bool blockedByPrivilege = false;

            // 短暂重试以兼容极端冷启动瞬间的句柄初始化时序
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (EventWaitHandle showEvent = EventWaitHandle.OpenExisting(WakeWindowEventName))
                    {
                        showEvent.Set();
                        return;
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    blockedByPrivilege = true;
                    break;
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    if (attempt < 2)
                    {
                        Thread.Sleep(80);
                    }
                }
                catch
                {
                    break;
                }
            }

            try
            {
                AppConfig cfg = AppConfig.LoadOrCreate(null);
                I18n.Apply(cfg.UiLanguage);
            }
            catch { }

            if (blockedByPrivilege)
            {
                MessageBox.Show(
                    I18n.T(
                        "FolaWake 正在以管理员权限在系统托盘中运行。\n\n受 Windows 权限隔离 (UIPI) 限制，普通权限无法自动拉起其主界面，请直接点击右下角系统托盘中的 FolaWake 图标，或以管理员身份运行。",
                        "FolaWake is already running in the system tray with Administrator privileges.\n\nDue to Windows privilege isolation (UIPI), a standard process cannot bring its window to the front. Please click the FolaWake icon in the system tray or run as Administrator."),
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(
                I18n.T("FolaWake 已经在右下角系统托盘运行中。", "FolaWake is already running in the system tray."),
                "FolaWake",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }
}
