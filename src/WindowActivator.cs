using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace FolaWake
{
    public class ActivationResult
    {
        public bool Success { get; set; }
        public bool AlreadyActive { get; set; }
        public string Message { get; set; }
    }

    public static class WindowActivator
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        private class WindowCandidate
        {
            public IntPtr Hwnd;
            public uint ProcessId;
            public string Title;
            public bool IsForeground;
            public bool IsMinimized;
            public bool IsMainWindow;
            public bool HasOwner;
            public long Area;
            public int ZOrder;
            public int Score;
        }

        private class WindowScanResult
        {
            public IntPtr Hwnd;
            public string WindowTitle;
            public Rect WinRect;
            public AutomationElement EndVoiceBtn;
            public AutomationElement UnmuteBtn;
            public AutomationElement StartBtn;
            public string StartBtnName;
            public int StartBtnPriority;
            public int TotalButtons;
            public int NamedButtons;
            public long ElapsedMs;
            public List<string> NamedButtonSamples;
            public List<string> LowerHalfButtonSamples;

            public WindowScanResult()
            {
                WinRect = Rect.Empty;
                NamedButtonSamples = new List<string>();
                LowerHalfButtonSamples = new List<string>();
            }

            public bool HasVoiceTarget
            {
                get { return EndVoiceBtn != null || StartBtn != null; }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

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
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("kernel32.dll")]
        private static extern bool Beep(uint dwFreq, uint dwDuration);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private const int SW_RESTORE = 9;
        private const uint GW_OWNER = 4;
        private const uint GA_ROOT = 2;
        private const ushort VK_MENU = 0x12;
        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int ERROR_ACCESS_DENIED = 5;

        // 渐进重试等待间隔：首次立即扫描，失败后最多再重试 3 次（共 4 次）
        private static readonly int[] PrimaryRetryDelaysMs = new int[] { 180, 280, 420 };
        private static readonly int[] SecondaryRetryDelaysMs = new int[] { 240 };

        private static readonly PropertyCondition ButtonCondition = new PropertyCondition(
            AutomationElement.ControlTypeProperty,
            ControlType.Button);

        private static int _warmingUp;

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

        /// <summary>
        /// 纯只读检测目标进程是否存在至少一个可见顶层候选窗口。
        /// 严禁抢焦点、恢复最小化或执行 UIA 扫描；严格在 finally 中释放全部 Process 对象。
        /// </summary>
        public static bool HasTargetProcessWindow(AppConfig config)
        {
            string procName = ResolveTargetProcessName(config);
            if (string.IsNullOrEmpty(procName))
            {
                return false;
            }

            HashSet<uint> targetPids = new HashSet<uint>();
            HashSet<IntPtr> mainHandles = new HashSet<IntPtr>();

            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(procName);
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        targetPids.Add((uint)p.Id);
                        IntPtr mh = p.MainWindowHandle;
                        if (mh != IntPtr.Zero)
                        {
                            mainHandles.Add(mh);
                        }
                    }
                    catch { }
                }
            }
            catch
            {
                return false;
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

            if (targetPids.Count == 0)
            {
                return false;
            }

            bool foundVisibleCandidate = false;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!targetPids.Contains(pid))
                {
                    return true;
                }

                if (!IsWindowVisible(hWnd))
                {
                    return true;
                }

                bool isMain = mainHandles.Contains(hWnd);
                bool isMin = IsIconic(hWnd);
                string title = GetWindowTitle(hWnd);
                bool hasTitle = !string.IsNullOrWhiteSpace(title);

                long area = 0;
                RECT rect;
                if (GetWindowRect(hWnd, out rect))
                {
                    long w = (long)rect.Right - rect.Left;
                    long h = (long)rect.Bottom - rect.Top;
                    if (w > 0 && h > 0)
                    {
                        area = w * h;
                    }
                }

                if (!isMain && !isMin && !hasTitle && area < 40000)
                {
                    return true;
                }
                if (!isMain && !isMin && area < 10000)
                {
                    return true;
                }

                foundVisibleCandidate = true;
                return false;
            }, IntPtr.Zero);

            if (foundVisibleCandidate)
            {
                return true;
            }

            foreach (IntPtr mh in mainHandles)
            {
                if (mh != IntPtr.Zero && IsWindow(mh) && IsWindowVisible(mh))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 在后台线程对目标窗口执行纯只读 UIA 轻预热（无延迟、无中止回调）。
        /// </summary>
        public static void WarmupTargetWindowAsync(AppConfig config, Action<string> logger)
        {
            WarmupTargetWindowAsync(config, logger, 0, null);
        }

        /// <summary>
        /// 在后台线程对目标窗口执行纯只读 UIA 轻预热，提前唤醒 Chromium/Electron 无障碍树。
        /// 严禁抢焦点、恢复最小化或执行任何点击。
        /// </summary>
        public static void WarmupTargetWindowAsync(AppConfig config, Action<string> logger, int delayMs)
        {
            WarmupTargetWindowAsync(config, logger, delayMs, null);
        }

        /// <summary>
        /// 在后台线程对目标窗口执行纯只读 UIA 轻预热，并支持通过 shouldAbort 与激活/退出流程互斥。
        /// </summary>
        public static void WarmupTargetWindowAsync(AppConfig config, Action<string> logger, Func<bool> shouldAbort)
        {
            WarmupTargetWindowAsync(config, logger, 0, shouldAbort);
        }

        /// <summary>
        /// 在后台线程对目标窗口执行纯只读 UIA 轻预热（支持延迟与 shouldAbort 随时中止）。
        /// 严禁抢焦点、恢复最小化或执行任何点击。
        /// </summary>
        public static void WarmupTargetWindowAsync(AppConfig config, Action<string> logger, int delayMs, Func<bool> shouldAbort)
        {
            if (config == null) return;
            if (ShouldAbort(shouldAbort)) return;
            if (Interlocked.CompareExchange(ref _warmingUp, 1, 0) != 0) return;

            string procName = ResolveTargetProcessName(config);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (!SleepInterruptible(delayMs, shouldAbort))
                    {
                        return;
                    }

                    List<WindowCandidate> candidates = FindTargetWindowCandidates(procName);
                    if (candidates.Count == 0 || ShouldAbort(shouldAbort))
                    {
                        return;
                    }

                    Stopwatch sw = Stopwatch.StartNew();
                    int maxProbe = candidates.Count < 2 ? candidates.Count : 2;
                    int probedCount = 0;
                    int totalButtonsFound = 0;

                    for (int i = 0; i < maxProbe; i++)
                    {
                        if (ShouldAbort(shouldAbort)) return;

                        WindowCandidate cand = candidates[i];
                        int count = ProbeWindowButtonCount(cand.Hwnd);
                        probedCount++;

                        if (count == 0 && !cand.IsMinimized)
                        {
                            // 首次探查触发 Chromium 异步构建无障碍树，稍后再做一次只读确认
                            if (!SleepInterruptible(450, shouldAbort))
                            {
                                return;
                            }
                            count = ProbeWindowButtonCount(cand.Hwnd);
                        }
                        totalButtonsFound += count;
                    }

                    sw.Stop();
                    if (ShouldAbort(shouldAbort)) return;

                    Log(logger, string.Format(
                        I18n.T(
                            "已完成 {0} 后台 UIA 预热（探查 {1} 个窗口，发现 {2} 个按钮，耗时 {3}ms）。",
                            "Completed background UIA warmup for {0} ({1} window(s) probed, {2} buttons found, {3}ms)."),
                        procName,
                        probedCount,
                        totalButtonsFound,
                        sw.ElapsedMilliseconds));
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _warmingUp, 0);
                }
            });
        }

        /// <summary>
        /// 纯只读诊断快照：检查目标进程、UIPI 权限概况、候选窗口及首个窗口 UIA 批量预取结果。
        /// 严禁抢焦点、恢复最小化或执行任何点击。
        /// </summary>
        public static string RunDiagnosticSnapshot(AppConfig config)
        {
            StringBuilder sb = new StringBuilder();
            string rawProc = (config != null) ? config.TargetProcessName : "";
            string procName = ResolveTargetProcessName(config);

            sb.AppendLine(I18n.T("[目标窗口与 UIA 诊断]", "[Target Window & UIA Diagnostics]"));
            sb.AppendLine(string.Format(
                I18n.T("  目标进程配置: \"{0}\" -> 规范化: \"{1}\"", "  Target process config: \"{0}\" -> normalized: \"{1}\""),
                rawProc ?? "",
                procName));

            bool isElevated = IsCurrentProcessElevated();
            sb.AppendLine(string.Format(
                I18n.T("  当前进程权限: {0}", "  Current process privilege: {0}"),
                isElevated ? I18n.T("管理员 (Elevated)", "Administrator (Elevated)") : I18n.T("标准用户 (Standard)", "Standard User")));

            List<uint> pids = new List<uint>();
            int accessDeniedCount = 0;
            int limitedOnlyCount = 0;
            int fullQueryCount = 0;

            Process[] procs = Process.GetProcessesByName(procName);
            try
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        uint pid = (uint)procs[i].Id;
                        pids.Add(pid);

                        IntPtr hFull = OpenProcess(PROCESS_QUERY_INFORMATION, false, pid);
                        if (hFull != IntPtr.Zero)
                        {
                            CloseHandle(hFull);
                            fullQueryCount++;
                        }
                        else
                        {
                            int err = Marshal.GetLastWin32Error();
                            IntPtr hLimited = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                            if (hLimited != IntPtr.Zero)
                            {
                                CloseHandle(hLimited);
                                limitedOnlyCount++;
                            }
                            else if (err == ERROR_ACCESS_DENIED || Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED)
                            {
                                accessDeniedCount++;
                            }
                        }
                    }
                    catch { }
                }
            }
            finally
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }

            sb.AppendLine(string.Format(
                I18n.T("  运行中目标进程数: {0}", "  Running target processes: {0}"),
                pids.Count));

            if (pids.Count > 0)
            {
                string uipiStatus;
                if (accessDeniedCount > 0 || (fullQueryCount == 0 && limitedOnlyCount > 0 && !isElevated))
                {
                    uipiStatus = I18n.T(
                        "警告：无法以完整查询权限打开目标进程（目标可能以管理员运行，存在 UIPI 跨权限阻断风险）",
                        "Warning: Cannot open target process with full query access (target may be elevated; UIPI block risk)");
                }
                else
                {
                    uipiStatus = I18n.T(
                        "正常（未检测到跨权限阻断）",
                        "OK (no cross-privilege UIPI block detected)");
                }
                sb.AppendLine(string.Format(
                    I18n.T("  权限/UIPI 粗检: {0}", "  Privilege/UIPI check: {0}"),
                    uipiStatus));
            }

            Regex customStartRegex = null;
            string customPattern = (config != null) ? config.CustomVoiceButtonRegex : "";
            if (!string.IsNullOrWhiteSpace(customPattern))
            {
                string regexError;
                if (!VoiceButtonMatcher.TryCreateCustomRegex(customPattern, out customStartRegex, out regexError))
                {
                    sb.AppendLine(string.Format(
                        I18n.T("  自定义按钮正则: 无效（{0}）", "  CustomVoiceButtonRegex: invalid ({0})"),
                        regexError));
                }
                else
                {
                    sb.AppendLine(string.Format(
                        I18n.T("  自定义按钮正则: 已启用（\"{0}\"，超时 200ms）", "  CustomVoiceButtonRegex: active (\"{0}\", 200ms timeout)"),
                        customPattern));
                }
            }

            List<WindowCandidate> candidates = FindTargetWindowCandidates(procName);
            sb.AppendLine(string.Format(
                I18n.T("  候选窗口数: {0}", "  Candidate windows: {0}"),
                candidates.Count));

            if (candidates.Count == 0)
            {
                sb.AppendLine(I18n.T("  提示: 未找到可见候选窗口，请先启动目标应用。", "  Hint: No visible candidate window found. Launch the target app first."));
                return sb.ToString().TrimEnd();
            }

            int showCount = candidates.Count < 5 ? candidates.Count : 5;
            for (int i = 0; i < showCount; i++)
            {
                WindowCandidate c = candidates[i];
                string state = c.IsForeground
                    ? I18n.T("前台", "Foreground")
                    : (c.IsMinimized ? I18n.T("最小化", "Minimized") : I18n.T("正常", "Normal"));
                sb.AppendLine(string.Format(
                    "    #{0} [{1}] \"{2}\" (PID={3}, Score={4})",
                    i + 1,
                    state,
                    SafeTitle(c.Title),
                    c.ProcessId,
                    c.Score));
            }

            // 选择首个非最小化窗口优先探查，否则探查首个候选窗（纯只读，绝不恢复/抢焦点）
            WindowCandidate probeTarget = candidates[0];
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!candidates[i].IsMinimized)
                {
                    probeTarget = candidates[i];
                    break;
                }
            }

            WindowScanResult scan = ScanWindowButtons(probeTarget.Hwnd, probeTarget.Title, customStartRegex);
            sb.AppendLine(string.Format(
                I18n.T(
                    "  首窗 UIA 批量预取 (\"{0}\"): 总按钮={1}, 有效按钮={2}, 耗时={3}ms",
                    "  Primary UIA batch prefetch (\"{0}\"): total={1}, named={2}, elapsed={3}ms"),
                SafeTitle(scan.WindowTitle),
                scan.TotalButtons,
                scan.NamedButtons,
                scan.ElapsedMs));

            if (scan.EndVoiceBtn != null)
            {
                sb.AppendLine(string.Format(
                    I18n.T("  按钮匹配概况: 检测到语音模式运行中（EndVoice 已存在，静音按钮={0}）", "  Match summary: Voice mode active (EndVoice found, Unmute={0})"),
                    scan.UnmuteBtn != null ? I18n.T("是", "Yes") : I18n.T("否", "No")));
            }
            else if (scan.StartBtn != null)
            {
                sb.AppendLine(string.Format(
                    I18n.T("  按钮匹配概况: 命中语音入口 [{0}]（优先级={1}）", "  Match summary: Matched start button [{0}] (priority={1})"),
                    scan.StartBtnName,
                    scan.StartBtnPriority));
            }
            else
            {
                sb.AppendLine(I18n.T("  按钮匹配概况: 未命中语音按钮", "  Match summary: No voice button matched"));
                List<string> samples = (scan.LowerHalfButtonSamples.Count > 0)
                    ? scan.LowerHalfButtonSamples
                    : scan.NamedButtonSamples;
                int sampleLimit = samples.Count < 8 ? samples.Count : 8;
                if (sampleLimit > 0)
                {
                    sb.AppendLine(I18n.T("  按钮名称样本:", "  Button samples:"));
                    for (int i = 0; i < sampleLimit; i++)
                    {
                        sb.AppendLine("    - [" + samples[i] + "]");
                    }
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static bool IsCurrentProcessElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id == null) return false;
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveTargetProcessName(AppConfig config)
        {
            string normalized = (config != null) ? VoiceButtonMatcher.NormalizeProcessName(config.TargetProcessName) : "";
            return string.IsNullOrEmpty(normalized) ? "Antigravity" : normalized;
        }

        private static bool ShouldAbort(Func<bool> shouldAbort)
        {
            if (shouldAbort == null) return false;
            try
            {
                return shouldAbort();
            }
            catch
            {
                return false;
            }
        }

        private static bool SleepInterruptible(int totalMs, Func<bool> shouldAbort)
        {
            if (totalMs <= 0)
            {
                return !ShouldAbort(shouldAbort);
            }

            int remaining = totalMs;
            while (remaining > 0)
            {
                if (ShouldAbort(shouldAbort))
                {
                    return false;
                }
                int slice = remaining > 100 ? 100 : remaining;
                Thread.Sleep(slice);
                remaining -= slice;
            }
            return !ShouldAbort(shouldAbort);
        }

        private static int ProbeWindowButtonCount(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return 0;
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return 0;
                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants, ButtonCondition);
                return buttons != null ? buttons.Count : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static bool ForceBringToFront(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                return false;
            }

            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SW_RESTORE);
                Thread.Sleep(160);
            }

            if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
            {
                return true;
            }

            // 绕过 Windows 前台焦点锁超时限制（标准的 AttachThreadInput 方式，避免 fgThread == targetThread 重复挂载）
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
                if (targetThread != 0 && targetThread != currentThread && targetThread != fgThread)
                {
                    attachedTarget = AttachThreadInput(currentThread, targetThread, true);
                }

                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);

                // 仅在首次 SetForegroundWindow 失败且确认用户当前未按住 Alt 时，才发送轻量 Alt 释放辅助解除焦点锁
                if (GetForegroundWindow() != hwnd)
                {
                    bool altCurrentlyDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                    if (!altCurrentlyDown)
                    {
                        SendAltKeyUp();
                        BringWindowToTop(hwnd);
                        SetForegroundWindow(hwnd);
                    }
                }
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(currentThread, targetThread, false);
                if (attachedFg) AttachThreadInput(currentThread, fgThread, false);
            }

            if (GetForegroundWindow() == hwnd)
            {
                return true;
            }

            Thread.Sleep(120);
            return GetForegroundWindow() == hwnd;
        }

        private static void SendAltKeyUp()
        {
            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = VK_MENU;
            inputs[0].u.ki.wScan = 0;
            inputs[0].u.ki.dwFlags = KEYEVENTF_KEYUP;
            inputs[0].u.ki.time = 0;
            inputs[0].u.ki.dwExtraInfo = UIntPtr.Zero;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static ActivationResult ActivateVoice(AppConfig config, Action<string> logger)
        {
            string procName = ResolveTargetProcessName(config);
            List<WindowCandidate> candidates = FindTargetWindowCandidates(procName);

            if (candidates.Count == 0)
            {
                string msg = string.Format(
                    I18n.T(
                        "未检测到正在运行的 {0} 窗口，请先打开主程序。",
                        "No running {0} window found. Please open the app first."),
                    procName);
                Log(logger, msg);
                return new ActivationResult { Success = false, Message = msg };
            }

            Regex customStartRegex = null;
            if (config != null && !string.IsNullOrWhiteSpace(config.CustomVoiceButtonRegex))
            {
                string regexError;
                if (!VoiceButtonMatcher.TryCreateCustomRegex(config.CustomVoiceButtonRegex, out customStartRegex, out regexError))
                {
                    Log(logger, I18n.T(
                        "CustomVoiceButtonRegex 正则语法无效，将使用默认规则: ",
                        "Invalid CustomVoiceButtonRegex syntax, falling back to default rules: ") + regexError);
                }
            }

            try
            {
                WindowScanResult bestDiagnostic = null;
                int totalAttempts = 0;

                // 阶段 1：优先对所有非最小化候选窗做快速只读初筛（零抢焦点，避免盲目拉起无关附属窗）
                List<WindowCandidate> nonMinimized = new List<WindowCandidate>();
                List<WindowCandidate> minimized = new List<WindowCandidate>();

                for (int i = 0; i < candidates.Count; i++)
                {
                    WindowCandidate cand = candidates[i];
                    if (cand.Hwnd == IntPtr.Zero || !IsWindow(cand.Hwnd)) continue;
                    if (IsIconic(cand.Hwnd))
                    {
                        minimized.Add(cand);
                    }
                    else
                    {
                        nonMinimized.Add(cand);
                    }
                }

                for (int i = 0; i < nonMinimized.Count; i++)
                {
                    WindowCandidate cand = nonMinimized[i];
                    if (!IsWindow(cand.Hwnd)) continue;

                    totalAttempts++;
                    WindowScanResult quickScan = ScanWindowButtons(cand.Hwnd, GetWindowTitleOrFallback(cand.Hwnd, cand.Title), customStartRegex);
                    bestDiagnostic = PickBetterDiagnostic(bestDiagnostic, quickScan);

                    if (quickScan.HasVoiceTarget)
                    {
                        if (i > 0)
                        {
                            Log(logger, string.Format(
                                I18n.T(
                                    "在候选窗口 \"{0}\" 中快速命中语音入口，正在激活...",
                                    "Matched voice entry in window \"{0}\", activating..."),
                                SafeTitle(quickScan.WindowTitle)));
                        }
                        ForceBringToFront(cand.Hwnd);
                        return ExecuteVoiceAction(quickScan, cand.Hwnd, config, logger);
                    }
                }

                // 阶段 2：若非最小化窗首轮未命中（可能是 Chromium 无障碍树刚被触发初始化），对排序最高的非最小化窗渐进重试
                if (nonMinimized.Count > 0)
                {
                    WindowCandidate primary = nonMinimized[0];
                    if (IsWindow(primary.Hwnd))
                    {
                        int retryAttempts;
                        WindowScanResult retryScan = ScanWindowWithRetries(
                            primary.Hwnd,
                            primary.Title,
                            customStartRegex,
                            PrimaryRetryDelaysMs,
                            true,
                            logger,
                            out retryAttempts);
                        totalAttempts += retryAttempts;
                        bestDiagnostic = PickBetterDiagnostic(bestDiagnostic, retryScan);

                        if (retryScan.HasVoiceTarget)
                        {
                            ForceBringToFront(primary.Hwnd);
                            return ExecuteVoiceAction(retryScan, primary.Hwnd, config, logger);
                        }
                    }

                    // 其余非最小化候选窗做一次短延时补充扫描
                    for (int i = 1; i < nonMinimized.Count; i++)
                    {
                        WindowCandidate cand = nonMinimized[i];
                        if (!IsWindow(cand.Hwnd)) continue;

                        int secAttempts;
                        WindowScanResult secScan = ScanWindowWithRetries(
                            cand.Hwnd,
                            cand.Title,
                            customStartRegex,
                            SecondaryRetryDelaysMs,
                            true,
                            logger,
                            out secAttempts);
                        totalAttempts += secAttempts;
                        bestDiagnostic = PickBetterDiagnostic(bestDiagnostic, secScan);

                        if (secScan.HasVoiceTarget)
                        {
                            Log(logger, string.Format(
                                I18n.T(
                                    "在备用候选窗口 \"{0}\" 中命中语音入口，正在激活...",
                                    "Matched voice entry in fallback window \"{0}\", activating..."),
                                SafeTitle(secScan.WindowTitle)));
                            ForceBringToFront(cand.Hwnd);
                            return ExecuteVoiceAction(secScan, cand.Hwnd, config, logger);
                        }
                    }
                }

                // 阶段 3：兜底处理最小化候选窗；恢复后必须重新扫描，绝不沿用最小化时的旧失效坐标
                for (int i = 0; i < minimized.Count; i++)
                {
                    WindowCandidate cand = minimized[i];
                    if (cand.Hwnd == IntPtr.Zero || !IsWindow(cand.Hwnd)) continue;

                    ForceBringToFront(cand.Hwnd);

                    int[] retryDelays = (nonMinimized.Count == 0 && i == 0)
                        ? PrimaryRetryDelaysMs
                        : SecondaryRetryDelaysMs;

                    int restoredAttempts;
                    WindowScanResult restoredScan = ScanWindowWithRetries(
                        cand.Hwnd,
                        GetWindowTitleOrFallback(cand.Hwnd, cand.Title),
                        customStartRegex,
                        retryDelays,
                        false,
                        logger,
                        out restoredAttempts);
                    totalAttempts += restoredAttempts;
                    bestDiagnostic = PickBetterDiagnostic(bestDiagnostic, restoredScan);

                    if (restoredScan.HasVoiceTarget)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "已恢复窗口 \"{0}\" 并命中语音入口，正在激活...",
                                "Restored window \"{0}\" and matched voice entry, activating..."),
                            SafeTitle(restoredScan.WindowTitle)));
                        return ExecuteVoiceAction(restoredScan, cand.Hwnd, config, logger);
                    }
                }

                // 阶段 4：全部 UIA 扫描重试均未找到语音按钮时，若配置了兜底快捷键则通过强门禁 SendInput 尝试触发
                if (config != null && !string.IsNullOrWhiteSpace(config.ActivationHotkey))
                {
                    ActivationResult hotkeyResult = TryActivateViaFallbackHotkey(nonMinimized, candidates, config, logger);
                    if (hotkeyResult != null && hotkeyResult.Success)
                    {
                        return hotkeyResult;
                    }
                }

                LogDiagnosticFailure(bestDiagnostic, candidates.Count, totalAttempts, logger);

                return new ActivationResult
                {
                    Success = false,
                    Message = I18n.T("未在窗口中找到开启语音按钮（请看日志）", "Voice start button not found in window (check logs)")
                };
            }
            catch (Exception ex)
            {
                string err = I18n.T("UI 自动化定位按钮异常: ", "UI Automation error while locating voice button: ") + ex.Message;
                Log(logger, err);
                return new ActivationResult { Success = false, Message = err };
            }
        }

        private static ActivationResult TryActivateViaFallbackHotkey(
            List<WindowCandidate> nonMinimized,
            List<WindowCandidate> allCandidates,
            AppConfig config,
            Action<string> logger)
        {
            string rawHotkey = config.ActivationHotkey;
            WindowCandidate primary = PickFallbackHotkeyTarget(nonMinimized, allCandidates);
            if (primary == null || primary.Hwnd == IntPtr.Zero || !IsWindow(primary.Hwnd))
            {
                Log(logger, string.Format(
                    I18n.T(
                        "UIA 未找到语音按钮，且无可用可见目标窗口，已跳过快捷键兜底 [{0}]。",
                        "Voice button not found via UIA and no visible target window is available; skipped fallback hotkey [{0}]."),
                    rawHotkey));
                return null;
            }

            IntPtr primaryHwnd = primary.Hwnd;
            string primaryTitle = SafeTitle(GetWindowTitleOrFallback(primaryHwnd, primary.Title));

            if (!ForceBringToFront(primaryHwnd) || IsIconic(primaryHwnd) || GetForegroundWindow() != primaryHwnd)
            {
                Log(logger, string.Format(
                    I18n.T(
                        "UIA 未找到语音按钮，无法将目标主窗 \"{0}\" 置顶至前台，快捷键兜底 [{1}] 已被门禁拦截。",
                        "Voice button not found via UIA; failed to bring primary window \"{0}\" to foreground, fallback hotkey [{1}] blocked."),
                    primaryTitle,
                    rawHotkey));
                return null;
            }

            HotkeySendResult hkResult = HotkeySender.TrySendToWindow(primaryHwnd, rawHotkey);
            string displayHotkey = !string.IsNullOrEmpty(hkResult.NormalizedHotkey) ? hkResult.NormalizedHotkey : rawHotkey.Trim();

            if (hkResult.Success)
            {
                if (config.PlayBeep)
                {
                    PlayWakeTone();
                }

                string successMsg = string.Format(
                    I18n.T(
                        "UIA 未找到语音按钮，已通过兜底快捷键 [{0}] 向窗口 \"{1}\" 发送触发指令。",
                        "Voice button not found via UIA; triggered window \"{1}\" via fallback hotkey [{0}]."),
                    displayHotkey,
                    primaryTitle);
                Log(logger, successMsg);

                return new ActivationResult
                {
                    Success = true,
                    AlreadyActive = false,
                    Message = string.Format(
                        I18n.T("已通过兜底快捷键唤醒 ({0})", "Activated via fallback hotkey ({0})"),
                        displayHotkey)
                };
            }

            Log(logger, string.Format(
                I18n.T(
                    "UIA 未找到语音按钮，快捷键兜底 [{0}] 失败或被门禁拦截: {1}",
                    "Voice button not found via UIA; fallback hotkey [{0}] failed or was blocked: {1}"),
                displayHotkey,
                hkResult.Message));
            return null;
        }

        private static WindowCandidate PickFallbackHotkeyTarget(
            List<WindowCandidate> nonMinimized,
            List<WindowCandidate> allCandidates)
        {
            if (nonMinimized != null)
            {
                for (int i = 0; i < nonMinimized.Count; i++)
                {
                    WindowCandidate c = nonMinimized[i];
                    if (c != null && c.Hwnd != IntPtr.Zero && IsWindow(c.Hwnd) && IsWindowVisible(c.Hwnd))
                    {
                        return c;
                    }
                }
            }

            if (allCandidates != null)
            {
                for (int i = 0; i < allCandidates.Count; i++)
                {
                    WindowCandidate c = allCandidates[i];
                    if (c != null && c.Hwnd != IntPtr.Zero && IsWindow(c.Hwnd) && IsWindowVisible(c.Hwnd))
                    {
                        return c;
                    }
                }
            }

            return null;
        }

        private static WindowScanResult PickBetterDiagnostic(WindowScanResult current, WindowScanResult candidate)
        {
            if (candidate == null) return current;
            if (current == null) return candidate;
            if (candidate.NamedButtons > current.NamedButtons) return candidate;
            if (candidate.NamedButtons == current.NamedButtons && candidate.TotalButtons > current.TotalButtons) return candidate;
            return current;
        }

        private static WindowScanResult ScanWindowWithRetries(
            IntPtr hwnd,
            string fallbackTitle,
            Regex customStartRegex,
            int[] retryDelaysMs,
            bool delayBeforeFirstScan,
            Action<string> logger,
            out int attempts)
        {
            attempts = 0;
            WindowScanResult lastScan = null;
            int count = (retryDelaysMs != null) ? retryDelaysMs.Length : 0;

            if (delayBeforeFirstScan)
            {
                for (int i = 0; i < count; i++)
                {
                    int waitMs = retryDelaysMs[i];
                    if (i == 0)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "首次 UIA 扫描未找到语音按钮，等待 {0}ms 后渐进重试...",
                                "Initial UIA scan did not find voice button, retrying in {0}ms..."),
                            waitMs));
                    }
                    Thread.Sleep(waitMs);

                    attempts++;
                    string currentTitle = GetWindowTitleOrFallback(hwnd, fallbackTitle);
                    lastScan = ScanWindowButtons(hwnd, currentTitle, customStartRegex);
                    if (lastScan.HasVoiceTarget)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "第 {0} 次 UIA 重试扫描成功（共发现 {1} 个按钮，耗时 {2}ms）。",
                                "UIA retry scan #{0} succeeded ({1} buttons found, {2}ms)."),
                            i + 2,
                            lastScan.TotalButtons,
                            lastScan.ElapsedMs));
                        return lastScan;
                    }
                }
                return lastScan != null ? lastScan : new WindowScanResult { Hwnd = hwnd, WindowTitle = fallbackTitle };
            }

            for (int attempt = 0; attempt <= count; attempt++)
            {
                if (attempt > 0)
                {
                    int waitMs = retryDelaysMs[attempt - 1];
                    if (attempt == 1 && lastScan != null)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "首次 UIA 扫描未找到语音按钮（有效按钮: {0}），等待 {1}ms 后渐进重试...",
                                "Initial UIA scan did not find voice button (named buttons: {0}), retrying in {1}ms..."),
                            lastScan.NamedButtons,
                            waitMs));
                    }
                    Thread.Sleep(waitMs);
                }

                attempts++;
                string currentTitle = GetWindowTitleOrFallback(hwnd, fallbackTitle);
                lastScan = ScanWindowButtons(hwnd, currentTitle, customStartRegex);
                if (lastScan.HasVoiceTarget)
                {
                    if (attempt > 0)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "第 {0} 次 UIA 重试扫描成功（共发现 {1} 个按钮，耗时 {2}ms）。",
                                "UIA retry scan #{0} succeeded ({1} buttons found, {2}ms)."),
                            attempt + 1,
                            lastScan.TotalButtons,
                            lastScan.ElapsedMs));
                    }
                    return lastScan;
                }
            }

            return lastScan != null ? lastScan : new WindowScanResult { Hwnd = hwnd, WindowTitle = fallbackTitle };
        }

        private static CacheRequest CreateButtonCacheRequest()
        {
            CacheRequest req = new CacheRequest();
            req.TreeScope = TreeScope.Element;
            req.AutomationElementMode = AutomationElementMode.Full;
            req.Add(AutomationElement.NameProperty);
            req.Add(AutomationElement.HelpTextProperty);
            req.Add(AutomationElement.AutomationIdProperty);
            req.Add(AutomationElement.BoundingRectangleProperty);
            req.Add(AutomationElement.IsOffscreenProperty);
            req.Add(AutomationElement.IsEnabledProperty);
            req.Add(InvokePattern.Pattern);
            req.Add(TogglePattern.Pattern);
            req.Add(TogglePattern.ToggleStateProperty);
            return req;
        }

        private static WindowScanResult ScanWindowButtons(IntPtr hwnd, string windowTitle, Regex customStartRegex)
        {
            WindowScanResult result = new WindowScanResult();
            result.Hwnd = hwnd;
            result.WindowTitle = windowTitle;

            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            {
                return result;
            }

            Stopwatch sw = Stopwatch.StartNew();

            RECT winNativeRect;
            if (GetWindowRect(hwnd, out winNativeRect))
            {
                int w = winNativeRect.Right - winNativeRect.Left;
                int h = winNativeRect.Bottom - winNativeRect.Top;
                if (w > 0 && h > 0)
                {
                    result.WinRect = new Rect(winNativeRect.Left, winNativeRect.Top, w, h);
                }
            }

            AutomationElement root = null;
            try
            {
                root = AutomationElement.FromHandle(hwnd);
            }
            catch
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }

            if (root == null)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }

            // 每次扫描局部创建 CacheRequest，单次 IPC 批量预取全部属性，严禁缓存按钮元素或局部容器
            CacheRequest cacheRequest = CreateButtonCacheRequest();
            AutomationElementCollection buttons = null;
            try
            {
                using (cacheRequest.Activate())
                {
                    buttons = root.FindAll(TreeScope.Descendants, ButtonCondition);
                }
            }
            catch
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }

            if (buttons == null)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }

            result.TotalButtons = buttons.Count;
            double lowerThreshold = (!result.WinRect.IsEmpty && result.WinRect.Height > 0)
                ? (result.WinRect.Top + result.WinRect.Height * 0.5)
                : double.NegativeInfinity;

            // 以下循环完全读取预取的 Cached 属性，零额外跨进程 UIA IPC
            for (int i = 0; i < buttons.Count; i++)
            {
                AutomationElement b = buttons[i];
                if (b == null) continue;

                string name = SafeGetCachedName(b);
                string helpText = SafeGetCachedHelpText(b);
                string automationId = SafeGetCachedAutomationId(b);
                Rect cachedRect = SafeGetCachedBoundingRect(b);

                string displayLabel = VoiceButtonMatcher.SelectBestDisplayLabel(name, helpText, automationId);
                if (string.IsNullOrEmpty(displayLabel))
                {
                    continue;
                }

                result.NamedButtons++;
                if (result.NamedButtonSamples.Count < 15)
                {
                    result.NamedButtonSamples.Add(displayLabel);
                }

                if (result.LowerHalfButtonSamples.Count < 15
                    && !cachedRect.IsEmpty
                    && !double.IsInfinity(cachedRect.Y)
                    && !double.IsNaN(cachedRect.Y)
                    && cachedRect.Y >= lowerThreshold)
                {
                    result.LowerHalfButtonSamples.Add(displayLabel);
                }

                VoiceButtonEvaluation eval = VoiceButtonMatcher.Evaluate(name, helpText, automationId, customStartRegex);
                if (eval.IsEndVoice && result.EndVoiceBtn == null)
                {
                    result.EndVoiceBtn = b;
                }
                if (eval.IsUnmute && result.UnmuteBtn == null)
                {
                    result.UnmuteBtn = b;
                }
                if (eval.IsStartCandidate && eval.StartPriority > result.StartBtnPriority)
                {
                    result.StartBtn = b;
                    result.StartBtnName = eval.DisplayLabel;
                    result.StartBtnPriority = eval.StartPriority;
                }
            }

            sw.Stop();
            result.ElapsedMs = sw.ElapsedMilliseconds;
            return result;
        }

        private static string SafeGetCachedName(AutomationElement elem)
        {
            try { return elem.Cached.Name ?? ""; }
            catch { return ""; }
        }

        private static string SafeGetCachedHelpText(AutomationElement elem)
        {
            try { return elem.Cached.HelpText ?? ""; }
            catch { return ""; }
        }

        private static string SafeGetCachedAutomationId(AutomationElement elem)
        {
            try { return elem.Cached.AutomationId ?? ""; }
            catch { return ""; }
        }

        private static Rect SafeGetCachedBoundingRect(AutomationElement elem)
        {
            try { return elem.Cached.BoundingRectangle; }
            catch { return Rect.Empty; }
        }

        private static ActivationResult ExecuteVoiceAction(
            WindowScanResult scan,
            IntPtr hwnd,
            AppConfig config,
            Action<string> logger)
        {
            bool playBeep = (config != null && config.PlayBeep);

            if (scan.EndVoiceBtn != null)
            {
                if (scan.UnmuteBtn != null)
                {
                    Log(logger, I18n.T(
                        "检测到语音模式处于静音，正在自动取消静音...",
                        "Voice mode is muted, automatically unmuting..."));
                    if (InvokeButton(scan.UnmuteBtn, hwnd, logger))
                    {
                        if (playBeep) PlayWakeTone();
                        return new ActivationResult
                        {
                            Success = true,
                            Message = I18n.T("已取消静音并切到前台", "Unmuted and brought window to front")
                        };
                    }

                    string unmuteFailedMsg = I18n.T(
                        "检测到语音模式处于静音，但自动取消静音失败，请检查窗口是否被遮挡或手动取消静音。",
                        "Voice mode is muted, but automatic unmute failed. Check if the window is covered or unmute manually.");
                    Log(logger, unmuteFailedMsg);
                    return new ActivationResult
                    {
                        Success = false,
                        Message = unmuteFailedMsg
                    };
                }

                string alreadyMsg = I18n.T(
                    "语音模式已在运行中，已将窗口切到前台。",
                    "Voice mode is already active; brought window to front.");
                Log(logger, alreadyMsg);
                return new ActivationResult { Success = true, AlreadyActive = true, Message = alreadyMsg };
            }

            if (scan.StartBtn != null)
            {
                string btnName = scan.StartBtnName;
                if (string.IsNullOrWhiteSpace(btnName))
                {
                    btnName = SafeGetCachedName(scan.StartBtn);
                    if (string.IsNullOrWhiteSpace(btnName))
                    {
                        btnName = "Voice";
                    }
                }

                Log(logger, string.Format(
                    I18n.T(
                        "找到语音入口按钮 [{0}]（扫描耗时 {1}ms），正在拉起语音模式...",
                        "Found voice button [{0}] (scan {1}ms), activating voice mode..."),
                    btnName,
                    scan.ElapsedMs));
                if (InvokeButton(scan.StartBtn, hwnd, logger))
                {
                    if (playBeep) PlayWakeTone();
                    return new ActivationResult
                    {
                        Success = true,
                        Message = string.Format(
                            I18n.T("已唤醒语音模式 ({0})", "Voice mode activated ({0})"),
                            btnName)
                    };
                }
                return new ActivationResult
                {
                    Success = false,
                    Message = string.Format(
                        I18n.T(
                            "未能触发按钮 [{0}]，请确认目标窗口处于前台且未被遮挡",
                            "Failed to invoke button [{0}]. Please ensure the target window is foreground and uncovered."),
                        btnName)
                };
            }

            return new ActivationResult
            {
                Success = false,
                Message = I18n.T("未在窗口中找到开启语音按钮（请看日志）", "Voice start button not found in window (check logs)")
            };
        }

        private static void LogDiagnosticFailure(
            WindowScanResult scan,
            int candidateCount,
            int totalAttempts,
            Action<string> logger)
        {
            string title = (scan != null) ? SafeTitle(scan.WindowTitle) : "(none)";
            int totalButtons = (scan != null) ? scan.TotalButtons : 0;
            int namedButtons = (scan != null) ? scan.NamedButtons : 0;

            Log(logger, string.Format(
                I18n.T(
                    "未在目标窗口找到启动语音按钮（窗口: \"{0}\", 候选窗口: {1}, 扫描次数: {2}, 按钮总数: {3}, 有效命名按钮: {4}）。",
                    "Voice start button not found (window: \"{0}\", candidates: {1}, scans: {2}, total buttons: {3}, named buttons: {4})."),
                title,
                candidateCount,
                totalAttempts,
                totalButtons,
                namedButtons));

            if (scan == null || (totalButtons == 0 && scan.NamedButtonSamples.Count == 0))
            {
                Log(logger, I18n.T(
                    "  提示: 未扫描到任何按钮，可能是目标窗口无障碍树仍在初始化、处于最小化或以更高权限运行。",
                    "  Hint: 0 buttons detected. The target UIA tree may still be initializing, minimized, or running elevated."));
                return;
            }

            // 直接使用扫描阶段已预取的 Cached 按钮样本，零额外 UIA IPC
            if (scan.LowerHalfButtonSamples.Count > 0)
            {
                Log(logger, I18n.T(
                    "窗口下半区域按钮名称（最多 15 个）:",
                    "Lower-half button names (up to 15):"));
                for (int i = 0; i < scan.LowerHalfButtonSamples.Count; i++)
                {
                    Log(logger, "  - [" + scan.LowerHalfButtonSamples[i] + "]");
                }
                return;
            }

            if (scan.NamedButtonSamples.Count > 0)
            {
                Log(logger, I18n.T(
                    "下半区域未发现有效命名按钮，回退列出窗口前 15 个非空按钮名称:",
                    "No named buttons in lower half; falling back to first 15 non-empty button names:"));
                for (int i = 0; i < scan.NamedButtonSamples.Count; i++)
                {
                    Log(logger, "  - [" + scan.NamedButtonSamples[i] + "]");
                }
            }
            else
            {
                Log(logger, I18n.T(
                    "  提示: 虽扫描到按钮节点但均无有效名称。",
                    "  Hint: Button elements were found, but none had a non-empty Name."));
            }
        }

        private static List<WindowCandidate> FindTargetWindowCandidates(string procName)
        {
            List<WindowCandidate> candidates = new List<WindowCandidate>();
            HashSet<uint> targetPids = new HashSet<uint>();
            Dictionary<IntPtr, uint> mainHandles = new Dictionary<IntPtr, uint>();

            Process[] procs = Process.GetProcessesByName(procName);
            try
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        uint pid = (uint)p.Id;
                        targetPids.Add(pid);
                        if (p.MainWindowHandle != IntPtr.Zero && !mainHandles.ContainsKey(p.MainWindowHandle))
                        {
                            mainHandles.Add(p.MainWindowHandle, pid);
                        }
                    }
                    catch { }
                }
            }
            finally
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }

            if (targetPids.Count == 0)
            {
                return candidates;
            }

            IntPtr fgHwnd = GetForegroundWindow();
            HashSet<IntPtr> seenHandles = new HashSet<IntPtr>();
            int zOrder = 0;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!targetPids.Contains(pid))
                {
                    return true;
                }

                if (!IsWindowVisible(hWnd))
                {
                    return true;
                }

                bool isMain = mainHandles.ContainsKey(hWnd);
                bool isMin = IsIconic(hWnd);
                string title = GetWindowTitle(hWnd);
                bool hasTitle = !string.IsNullOrWhiteSpace(title);
                bool hasOwner = GetWindow(hWnd, GW_OWNER) != IntPtr.Zero;

                long area = 0;
                RECT rect;
                if (GetWindowRect(hWnd, out rect))
                {
                    long w = (long)rect.Right - rect.Left;
                    long h = (long)rect.Bottom - rect.Top;
                    if (w > 0 && h > 0)
                    {
                        area = w * h;
                    }
                }

                // 过滤无标题且面积极小的非主窗口（例如 Chromium 隐藏/工具提示辅助窗）
                if (!isMain && !isMin && !hasTitle && area < 40000)
                {
                    return true;
                }
                if (!isMain && !isMin && area < 10000)
                {
                    return true;
                }

                WindowCandidate c = new WindowCandidate();
                c.Hwnd = hWnd;
                c.ProcessId = pid;
                c.Title = title;
                c.IsForeground = (hWnd == fgHwnd);
                c.IsMinimized = isMin;
                c.IsMainWindow = isMain;
                c.HasOwner = hasOwner;
                c.Area = area;
                c.ZOrder = zOrder++;
                c.Score = ComputeCandidateScore(c);

                candidates.Add(c);
                seenHandles.Add(hWnd);
                return true;
            }, IntPtr.Zero);

            // 若某些进程 MainWindowHandle 未出现在 EnumWindows 可见列表中，仍做兜底加入
            foreach (KeyValuePair<IntPtr, uint> kv in mainHandles)
            {
                IntPtr mh = kv.Key;
                if (mh != IntPtr.Zero && !seenHandles.Contains(mh) && IsWindow(mh))
                {
                    WindowCandidate c = new WindowCandidate();
                    c.Hwnd = mh;
                    c.ProcessId = kv.Value;
                    c.Title = GetWindowTitle(mh);
                    c.IsForeground = (mh == fgHwnd);
                    c.IsMinimized = IsIconic(mh);
                    c.IsMainWindow = true;
                    c.HasOwner = GetWindow(mh, GW_OWNER) != IntPtr.Zero;
                    c.Area = 0;
                    c.ZOrder = zOrder++;
                    c.Score = ComputeCandidateScore(c) - 5;
                    candidates.Add(c);
                }
            }

            candidates.Sort(delegate(WindowCandidate a, WindowCandidate b)
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                cmp = b.Area.CompareTo(a.Area);
                if (cmp != 0) return cmp;
                return a.ZOrder.CompareTo(b.ZOrder);
            });

            return candidates;
        }

        private static int ComputeCandidateScore(WindowCandidate c)
        {
            int score = 0;
            if (c.IsForeground) score += 1000;
            if (!c.IsMinimized) score += 200;
            if (!c.HasOwner) score += 100;
            if (!string.IsNullOrWhiteSpace(c.Title)) score += 80;
            if (c.IsMainWindow) score += 50;
            return score;
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                int len = GetWindowTextLength(hwnd);
                if (len <= 0) return "";
                StringBuilder sb = new StringBuilder(len + 1);
                GetWindowText(hwnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch
            {
                return "";
            }
        }

        private static string GetWindowTitleOrFallback(IntPtr hwnd, string fallback)
        {
            string current = GetWindowTitle(hwnd);
            return string.IsNullOrWhiteSpace(current) ? fallback : current;
        }

        private static string SafeTitle(string title)
        {
            return string.IsNullOrWhiteSpace(title) ? "(untitled)" : title;
        }

        private static bool TryGetPatternSafe(AutomationElement element, AutomationPattern pattern, out object patternObj)
        {
            patternObj = null;
            if (element == null || pattern == null) return false;

            try
            {
                if (element.TryGetCachedPattern(pattern, out patternObj) && patternObj != null)
                {
                    return true;
                }
                return false;
            }
            catch (InvalidOperationException)
            {
                // 元素未通过 CacheRequest 预取该 Pattern 时，安全降级查询实时 Pattern
                try
                {
                    return element.TryGetCurrentPattern(pattern, out patternObj) && patternObj != null;
                }
                catch
                {
                    patternObj = null;
                    return false;
                }
            }
            catch
            {
                patternObj = null;
                return false;
            }
        }

        /// <summary>
        /// 安全点击通道：InvokePattern -> TogglePattern（仅 Off 才切换）-> SendInput（实时前台/启用/可见/遮挡校验并恢复光标）。
        /// 关键红线：一旦 Invoke() 或 Toggle() 已发起调用后抛异常，绝不回退物理点击！
        /// </summary>
        private static bool InvokeButton(AutomationElement button, IntPtr targetHwnd, Action<string> logger)
        {
            if (button == null || targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd))
            {
                return false;
            }

            // 1. 优先无侵入式 InvokePattern
            object invokeObj;
            if (TryGetPatternSafe(button, InvokePattern.Pattern, out invokeObj))
            {
                InvokePattern invokePattern = invokeObj as InvokePattern;
                if (invokePattern != null)
                {
                    try
                    {
                        if (!button.Current.IsEnabled)
                        {
                            Log(logger, I18n.T("目标按钮当前处于禁用状态，已取消 Invoke 调用。", "Target button is disabled; skipped Invoke."));
                            return false;
                        }
                    }
                    catch
                    {
                        return false;
                    }

                    try
                    {
                        invokePattern.Invoke();
                        return true;
                    }
                    catch (ElementNotAvailableException)
                    {
                        // RT-02 红线：按钮可能在触发瞬间被 React 卸载替换，严禁回退物理点击以防二次误关！
                        Log(logger, I18n.T(
                            "Invoke() 调用后按钮元素已失效（可能已被界面切换），为防重复误点已禁止物理回退。",
                            "Button element became unavailable during Invoke(); blocked physical click fallback to prevent accidental double-toggle."));
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log(logger, I18n.T(
                            "Invoke() 调用异常，为防误点已禁止物理回退: ",
                            "Invoke() threw an exception; blocked physical click fallback: ") + ex.Message);
                        return false;
                    }
                }
            }

            // 2. 次选 TogglePattern：仅当 ToggleState == ToggleState.Off 时调用 Toggle()，若已为 On 绝不误关
            object toggleObj;
            if (TryGetPatternSafe(button, TogglePattern.Pattern, out toggleObj))
            {
                TogglePattern togglePattern = toggleObj as TogglePattern;
                if (togglePattern != null)
                {
                    ToggleState currentState;
                    try
                    {
                        if (!button.Current.IsEnabled)
                        {
                            Log(logger, I18n.T("目标切换按钮当前处于禁用状态，已取消 Toggle 调用。", "Target toggle button is disabled; skipped Toggle."));
                            return false;
                        }
                        currentState = togglePattern.Current.ToggleState;
                    }
                    catch (Exception ex)
                    {
                        Log(logger, I18n.T(
                            "读取按钮 ToggleState 失败，为防误关已中止切换: ",
                            "Failed to read ToggleState; aborted toggle to prevent accidental deactivation: ") + ex.Message);
                        return false;
                    }

                    if (currentState != ToggleState.Off)
                    {
                        Log(logger, string.Format(
                            I18n.T(
                                "目标按钮 ToggleState 当前为 {0}（非 Off），为防误关已跳过 Toggle 并禁止物理回退。",
                                "Target button ToggleState is {0} (not Off); skipped Toggle and blocked physical fallback."),
                            currentState));
                        return false;
                    }

                    try
                    {
                        togglePattern.Toggle();
                        return true;
                    }
                    catch (ElementNotAvailableException)
                    {
                        // RT-02 红线：已发起 Toggle() 后抛异常，严禁回退物理点击
                        Log(logger, I18n.T(
                            "Toggle() 调用后按钮元素已失效，为防重复误点已禁止物理回退。",
                            "Button element became unavailable during Toggle(); blocked physical click fallback."));
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log(logger, I18n.T(
                            "Toggle() 调用异常，为防误点已禁止物理回退: ",
                            "Toggle() threw an exception; blocked physical click fallback: ") + ex.Message);
                        return false;
                    }
                }
            }

            // 3. 仅当控件既不支持 InvokePattern 也不支持 TogglePattern 时，才允许回退物理点击 (SendInput)
            return TryPhysicalClickWithSendInput(button, targetHwnd, logger);
        }

        private static bool TryPhysicalClickWithSendInput(AutomationElement button, IntPtr targetHwnd, Action<string> logger)
        {
            // RT-01 红线：强制实时前台窗口校验（彻底移除旧 isForeground 快照短路）
            if (IsIconic(targetHwnd) || GetForegroundWindow() != targetHwnd)
            {
                Log(logger, I18n.T(
                    "物理点击门禁拦截：目标窗口当前不在最前台，已取消点击。",
                    "Physical click blocked: target window is not currently in foreground."));
                return false;
            }

            Rect rect;
            try
            {
                if (!button.Current.IsEnabled || button.Current.IsOffscreen)
                {
                    Log(logger, I18n.T(
                        "物理点击门禁拦截：目标按钮不可用或位于屏幕外，已取消点击。",
                        "Physical click blocked: target button is disabled or offscreen."));
                    return false;
                }
                rect = button.Current.BoundingRectangle;
            }
            catch
            {
                return false;
            }

            if (rect.IsEmpty
                || double.IsInfinity(rect.X) || double.IsNaN(rect.X)
                || double.IsInfinity(rect.Y) || double.IsNaN(rect.Y)
                || double.IsInfinity(rect.Width) || double.IsNaN(rect.Width)
                || double.IsInfinity(rect.Height) || double.IsNaN(rect.Height)
                || rect.Width <= 0 || rect.Height <= 0)
            {
                return false;
            }

            int cx = (int)Math.Round(rect.X + rect.Width / 2.0);
            int cy = (int)Math.Round(rect.Y + rect.Height / 2.0);

            if (!IsPointOwnedByTargetWindow(cx, cy, targetHwnd))
            {
                Log(logger, I18n.T(
                    "物理点击门禁拦截：按钮坐标被其他窗口遮挡，已取消点击。",
                    "Physical click blocked: target coordinates are covered by another window."));
                return false;
            }

            POINT originalPos;
            bool hasOriginalPos = GetCursorPos(out originalPos);

            try
            {
                if (!SetCursorPos(cx, cy))
                {
                    return false;
                }
                Thread.Sleep(25);

                // 光标就位后再次瞬时核验前台与遮挡，杜绝时间窗竞态误点
                if (GetForegroundWindow() != targetHwnd || !IsPointOwnedByTargetWindow(cx, cy, targetHwnd))
                {
                    Log(logger, I18n.T(
                        "物理点击门禁拦截：落点前窗口焦点或可见性发生变化，已取消点击。",
                        "Physical click blocked: foreground or occlusion changed before click."));
                    return false;
                }

                INPUT[] downInput = new INPUT[1];
                downInput[0].type = INPUT_MOUSE;
                downInput[0].u.mi.dx = 0;
                downInput[0].u.mi.dy = 0;
                downInput[0].u.mi.mouseData = 0;
                downInput[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
                downInput[0].u.mi.time = 0;
                downInput[0].u.mi.dwExtraInfo = UIntPtr.Zero;

                if (SendInput(1, downInput, Marshal.SizeOf(typeof(INPUT))) == 0)
                {
                    return false;
                }

                Thread.Sleep(25);

                INPUT[] upInput = new INPUT[1];
                upInput[0].type = INPUT_MOUSE;
                upInput[0].u.mi.dx = 0;
                upInput[0].u.mi.dy = 0;
                upInput[0].u.mi.mouseData = 0;
                upInput[0].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
                upInput[0].u.mi.time = 0;
                upInput[0].u.mi.dwExtraInfo = UIntPtr.Zero;

                return SendInput(1, upInput, Marshal.SizeOf(typeof(INPUT))) > 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hasOriginalPos)
                {
                    try
                    {
                        Thread.Sleep(15);
                        SetCursorPos(originalPos.X, originalPos.Y);
                    }
                    catch { }
                }
            }
        }

        private static bool IsPointOwnedByTargetWindow(int x, int y, IntPtr targetHwnd)
        {
            POINT pt = new POINT { X = x, Y = y };
            IntPtr hitHwnd = WindowFromPoint(pt);
            if (hitHwnd == IntPtr.Zero)
            {
                return false;
            }
            if (hitHwnd == targetHwnd)
            {
                return true;
            }
            IntPtr hitRoot = GetAncestor(hitHwnd, GA_ROOT);
            return hitRoot == targetHwnd;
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
