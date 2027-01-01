using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace FolaWake
{
    public class ActivationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public static class WindowActivator
    {
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("kernel32.dll")]
        private static extern bool Beep(uint dwFreq, uint dwDuration);

        private const int SW_RESTORE = 9;
        private const byte VK_MENU = 0x12;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        private static readonly Regex EndVoiceRegex = new Regex("结束语音|停止语音|結束語音|停止語音|End voice|Stop voice", RegexOptions.IgnoreCase);
        private static readonly Regex UnmuteRegex = new Regex("取消麦克风静音|取消静音|取消麥克風靜音|取消靜音|Unmute", RegexOptions.IgnoreCase);
        private static readonly Regex StartCandidateRegex = new Regex("语音|語音|Voice|Live|通话|通話|Speak", RegexOptions.IgnoreCase);
        private static readonly Regex ExcludeRegex = new Regex("结束|停止|记录|很棒|欠佳|静音|设置|选项|反馈|赞|踩|結束|記錄|靜音|設定|選項|回饋|End|Stop|Mute|Transcript|History|Feedback|Setting", RegexOptions.IgnoreCase);
        private static readonly Regex PreferredStartRegex = new Regex("^(开始|开启|启动|进入|開始|開啟|啟動|進入)?(语音|語音)(模式|对话|對話)?$|^(Start|Enter|Open)?\\s*Voice(\\s*mode)?$", RegexOptions.IgnoreCase);

        public static void PlayWakeTone()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Beep(880, 80);
                    Beep(1320, 110);
                }
                catch { }
            });
        }

        private static bool ForceBringToFront(IntPtr hwnd)
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
                Thread.Sleep(160);
            }

            if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
            {
                return true;
            }

            // 绕过 Windows 前台焦点锁超时限制（标准的 AttachThreadInput 方式）
            IntPtr fgHwnd = GetForegroundWindow();
            uint fgPid;
            uint fgThread = (fgHwnd != IntPtr.Zero) ? GetWindowThreadProcessId(fgHwnd, out fgPid) : 0;
            uint targetPid;
            uint targetThread = GetWindowThreadProcessId(hwnd, out targetPid);
            uint currentThread = GetCurrentThreadId();

            bool attachedFg = false;
            bool attachedTarget = false;
            try
            {
                if (fgThread != 0 && fgThread != currentThread)
                {
                    attachedFg = AttachThreadInput(currentThread, fgThread, true);
                }
                if (targetThread != 0 && targetThread != currentThread)
                {
                    attachedTarget = AttachThreadInput(currentThread, targetThread, true);
                }

                // 轻触发一次无害 Alt 释放信号辅助解除焦点锁
                keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(currentThread, targetThread, false);
                if (attachedFg) AttachThreadInput(currentThread, fgThread, false);
            }

            Thread.Sleep(140);
            return GetForegroundWindow() == hwnd;
        }

        public static ActivationResult ActivateVoice(AppConfig config, Action<string> logger)
        {
            string procName = string.IsNullOrWhiteSpace(config.TargetProcessName) ? "Antigravity" : config.TargetProcessName;
            IntPtr hwnd = FindTargetWindowHandle(procName);

            if (hwnd == IntPtr.Zero)
            {
                string msg = "未检测到正在运行的 " + procName + " 窗口，请先打开主程序。";
                Log(logger, msg);
                return new ActivationResult { Success = false, Message = msg };
            }

            bool isForeground = ForceBringToFront(hwnd);

            Regex customStartRegex = null;
            if (!string.IsNullOrWhiteSpace(config.CustomVoiceButtonRegex))
            {
                try
                {
                    customStartRegex = new Regex(config.CustomVoiceButtonRegex, RegexOptions.IgnoreCase);
                }
                catch (Exception ex)
                {
                    Log(logger, "CustomVoiceButtonRegex 正则语法无效，将使用默认规则: " + ex.Message);
                }
            }

            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                Rect winRect = Rect.Empty;
                try { winRect = root.Current.BoundingRectangle; } catch { }

                PropertyCondition btnCond = new PropertyCondition(
                    AutomationElement.ControlTypeProperty,
                    ControlType.Button);
                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants, btnCond);

                AutomationElement endVoiceBtn = null;
                AutomationElement unmuteBtn = null;
                AutomationElement startBtn = null;

                for (int i = 0; i < buttons.Count; i++)
                {
                    AutomationElement b = buttons[i];
                    string name = "";
                    try
                    {
                        name = b.Current.Name;
                    }
                    catch
                    {
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    if (EndVoiceRegex.IsMatch(name))
                    {
                        endVoiceBtn = b;
                    }
                    if (UnmuteRegex.IsMatch(name))
                    {
                        unmuteBtn = b;
                    }

                    if (customStartRegex != null)
                    {
                        if (customStartRegex.IsMatch(name))
                        {
                            startBtn = b;
                        }
                    }
                    else if (StartCandidateRegex.IsMatch(name) && !ExcludeRegex.IsMatch(name))
                    {
                        if (startBtn == null || PreferredStartRegex.IsMatch(name))
                        {
                            startBtn = b;
                        }
                    }
                }

                if (endVoiceBtn != null)
                {
                    if (unmuteBtn != null)
                    {
                        Log(logger, "检测到语音模式处于静音，正在自动取消静音...");
                        if (InvokeButton(unmuteBtn, hwnd, isForeground))
                        {
                            if (config.PlayBeep) PlayWakeTone();
                            return new ActivationResult { Success = true, Message = "已取消静音并切到前台" };
                        }
                    }
                    string alreadyMsg = "语音模式已在运行中，已将窗口切到前台。";
                    Log(logger, alreadyMsg);
                    return new ActivationResult { Success = true, Message = alreadyMsg };
                }

                if (startBtn != null)
                {
                    string btnName = startBtn.Current.Name;
                    Log(logger, "找到语音入口按钮 [" + btnName + "]，正在拉起语音模式...");
                    if (InvokeButton(startBtn, hwnd, isForeground))
                    {
                        if (config.PlayBeep) PlayWakeTone();
                        return new ActivationResult { Success = true, Message = "已唤醒语音模式 (" + btnName + ")" };
                    }
                    return new ActivationResult { Success = false, Message = "未能触发按钮 [" + btnName + "]，请确认目标窗口未被全屏遮挡" };
                }

                Log(logger, "未在当前窗口找到启动语音按钮，列出窗口下半区域按钮名称以便排查:");
                double lowerThreshold = (!winRect.IsEmpty && winRect.Height > 0)
                    ? (winRect.Top + winRect.Height * 0.5)
                    : double.NegativeInfinity;

                int listed = 0;
                for (int i = 0; i < buttons.Count && listed < 15; i++)
                {
                    try
                    {
                        string n = buttons[i].Current.Name;
                        Rect rect = buttons[i].Current.BoundingRectangle;
                        if (!string.IsNullOrWhiteSpace(n) && rect.Y >= lowerThreshold)
                        {
                            Log(logger, "  - [" + n + "]");
                            listed++;
                        }
                    }
                    catch { }
                }

                return new ActivationResult { Success = false, Message = "未在窗口中找到开启语音按钮（请看日志）" };
            }
            catch (Exception ex)
            {
                string err = "UI 自动化定位按钮异常: " + ex.Message;
                Log(logger, err);
                return new ActivationResult { Success = false, Message = err };
            }
        }

        private static IntPtr FindTargetWindowHandle(string procName)
        {
            Process[] procs = Process.GetProcessesByName(procName);
            IntPtr result = IntPtr.Zero;
            try
            {
                foreach (Process p in procs)
                {
                    if (result == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero)
                    {
                        result = p.MainWindowHandle;
                    }
                }
            }
            finally
            {
                foreach (Process p in procs)
                {
                    try { p.Dispose(); } catch { }
                }
            }
            return result;
        }

        private static bool InvokeButton(AutomationElement button, IntPtr targetHwnd, bool isForeground)
        {
            // 优先使用无侵入式 UIA InvokePattern，不移动鼠标光标
            try
            {
                object patternObj;
                if (button.TryGetCurrentPattern(InvokePattern.Pattern, out patternObj))
                {
                    InvokePattern invokePattern = patternObj as InvokePattern;
                    if (invokePattern != null)
                    {
                        invokePattern.Invoke();
                        return true;
                    }
                }
            }
            catch { }

            // 回退物理点击前，严格确认目标窗口已处于最前台，防止误点其他软件
            if (!isForeground && GetForegroundWindow() != targetHwnd)
            {
                return false;
            }

            try
            {
                if (button.Current.IsOffscreen)
                {
                    return false;
                }
                Rect rect = button.Current.BoundingRectangle;
                if (!rect.IsEmpty && !double.IsInfinity(rect.X) && !double.IsNaN(rect.X) && rect.Width > 0 && rect.Height > 0)
                {
                    int cx = (int)(rect.X + rect.Width / 2.0);
                    int cy = (int)(rect.Y + rect.Height / 2.0);
                    SetCursorPos(cx, cy);
                    Thread.Sleep(40);
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(30);
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static void Log(Action<string> logger, string msg)
        {
            if (logger != null)
            {
                logger(msg);
            }
        }
    }
}
