using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FolaWake
{
    internal static class Program
    {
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
                // PROCESS_PER_MONITOR_DPI_AWARE = 2 (Windows 8.1+)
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
        private static void Main()
        {
            EnableHighDpiAwareness();

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\FolaWake_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        I18n.T("FolaWake 已经在右下角系统托盘运行中。", "FolaWake is already running in the system tray."),
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }
}
