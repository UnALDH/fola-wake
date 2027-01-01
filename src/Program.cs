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
                    // 已有实例在托盘运行：发信号唤醒其主面板到前台，让用户立刻看到运行状态
                    try
                    {
                        using (EventWaitHandle showEvent = EventWaitHandle.OpenExisting(WakeWindowEventName))
                        {
                            showEvent.Set();
                            return;
                        }
                    }
                    catch { }

                    try
                    {
                        AppConfig cfg = AppConfig.LoadOrCreate(null);
                        I18n.Apply(cfg.UiLanguage);
                    }
                    catch { }

                    MessageBox.Show(
                        I18n.T("FolaWake 已经在右下角系统托盘运行中。", "FolaWake is already running in the system tray."),
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(startMinimized));
            }
        }
    }
}
