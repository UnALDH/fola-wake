using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace FolaWake
{
    public class HotkeySpec
    {
        private readonly ushort[] _modifierVirtualKeys;
        private readonly string[] _modifierNames;

        public ushort[] ModifierVirtualKeys
        {
            get
            {
                ushort[] copy = new ushort[_modifierVirtualKeys.Length];
                Array.Copy(_modifierVirtualKeys, copy, _modifierVirtualKeys.Length);
                return copy;
            }
        }

        public string[] ModifierNames
        {
            get
            {
                string[] copy = new string[_modifierNames.Length];
                Array.Copy(_modifierNames, copy, _modifierNames.Length);
                return copy;
            }
        }

        public ushort PrimaryVirtualKey { get; private set; }
        public string PrimaryKeyName { get; private set; }
        public bool IsFunctionKey { get; private set; }
        public string NormalizedExpression { get; private set; }

        internal HotkeySpec(
            ushort[] modifierVirtualKeys,
            string[] modifierNames,
            ushort primaryVirtualKey,
            string primaryKeyName,
            bool isFunctionKey,
            string normalizedExpression)
        {
            _modifierVirtualKeys = modifierVirtualKeys ?? new ushort[0];
            _modifierNames = modifierNames ?? new string[0];
            PrimaryVirtualKey = primaryVirtualKey;
            PrimaryKeyName = primaryKeyName ?? "";
            IsFunctionKey = isFunctionKey;
            NormalizedExpression = normalizedExpression ?? "";
        }

        public override string ToString()
        {
            return NormalizedExpression;
        }
    }

    public class HotkeySendResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public bool BlockedByUipi { get; set; }
        public bool BlockedByModifierHeld { get; set; }
        public bool BlockedByForeground { get; set; }
        public string NormalizedHotkey { get; set; }
    }

    /// <summary>
    /// 快捷键纯逻辑解析校验与强门禁 SendInput 发送器（零 WinForms/UIA 依赖，可直接参与单元测试）。
    /// </summary>
    public static class HotkeySender
    {
        private const int MaxModifierCount = 3;
        private const int ModifierReleaseWaitMaxMs = 250;
        private const int ModifierPollIntervalMs = 25;

        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_RWIN = 0x5C;
        private const ushort VK_LSHIFT = 0xA0;
        private const ushort VK_RSHIFT = 0xA1;
        private const ushort VK_LCONTROL = 0xA2;
        private const ushort VK_RCONTROL = 0xA3;
        private const ushort VK_LMENU = 0xA4;
        private const ushort VK_RMENU = 0xA5;

        private const ushort VK_TAB = 0x09;
        private const ushort VK_RETURN = 0x0D;
        private const ushort VK_ESCAPE = 0x1B;
        private const ushort VK_SPACE = 0x20;
        private const ushort VK_PRIOR = 0x21;
        private const ushort VK_NEXT = 0x22;
        private const ushort VK_END = 0x23;
        private const ushort VK_HOME = 0x24;
        private const ushort VK_LEFT = 0x25;
        private const ushort VK_UP = 0x26;
        private const ushort VK_RIGHT = 0x27;
        private const ushort VK_DOWN = 0x28;
        private const ushort VK_INSERT = 0x2D;
        private const ushort VK_DELETE = 0x2E;
        private const ushort VK_F1 = 0x70;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MAPVK_VK_TO_VSC = 0;

        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenElevation = 20;
        private const int TokenIntegrityLevel = 25;
        private const int ERROR_ACCESS_DENIED = 5;

        private static readonly int[] PhysicalModifierCheckKeys = new int[]
        {
            VK_CONTROL, VK_LCONTROL, VK_RCONTROL,
            VK_MENU, VK_LMENU, VK_RMENU,
            VK_SHIFT, VK_LSHIFT, VK_RSHIFT,
            VK_LWIN, VK_RWIN
        };

#pragma warning disable 0649
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            // 必须保留 MOUSEINPUT 占位以保证 x86/x64 下 INPUT 结构体字节大小与 Win32 SendInput 要求一致
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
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

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_ELEVATION
        {
            public uint TokenIsElevated;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }
#pragma warning restore 0649

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            IntPtr tokenInformation,
            int tokenInformationLength,
            out int returnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

        /// <summary>
        /// 规范化快捷键表达式。空/空白返回 ""；解析成功返回规范格式（如 "Ctrl+Shift+V"）；
        /// 解析失败时保留修剪后的原文本，避免静默吞掉无效配置。
        /// </summary>
        public static string Normalize(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return "";
            }

            HotkeySpec spec;
            string error;
            if (TryParse(expression, out spec, out error) && spec != null)
            {
                return spec.NormalizedExpression;
            }

            return expression.Trim();
        }

        /// <summary>
        /// 解析并校验快捷键表达式（纯逻辑，零 UI 依赖）。
        /// 规则：支持修饰键 Ctrl/Control、Alt、Shift、Win（最多 3 个，禁止重复）+ 单一主键；
        /// 非功能键（除 F1-F24 外）必须至少包含 1 个修饰键以防误触。
        /// </summary>
        public static bool TryParse(string expression, out HotkeySpec spec, out string error)
        {
            spec = null;
            error = null;

            if (string.IsNullOrWhiteSpace(expression))
            {
                error = I18n.T(
                    "快捷键表达式不能为空。",
                    "Hotkey expression cannot be empty.");
                return false;
            }

            string[] rawParts = expression.Split('+');
            bool hasCtrl = false;
            bool hasAlt = false;
            bool hasShift = false;
            bool hasWin = false;
            int modifierCount = 0;

            bool hasPrimary = false;
            ushort primaryVk = 0;
            string primaryName = null;
            bool isFunctionKey = false;

            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = rawParts[i].Trim();
                if (string.IsNullOrEmpty(token))
                {
                    error = I18n.T(
                        "快捷键表达式格式无效（存在多余的 \"+\" 号或空键名）。",
                        "Invalid hotkey format (extra '+' or empty key token).");
                    return false;
                }

                string upper = token.ToUpperInvariant();
                if (upper == "CTRL" || upper == "CONTROL")
                {
                    if (hasCtrl)
                    {
                        error = I18n.T(
                            "快捷键包含重复的修饰键: Ctrl。",
                            "Hotkey contains duplicate modifier key: Ctrl.");
                        return false;
                    }
                    hasCtrl = true;
                    modifierCount++;
                    continue;
                }
                if (upper == "ALT")
                {
                    if (hasAlt)
                    {
                        error = I18n.T(
                            "快捷键包含重复的修饰键: Alt。",
                            "Hotkey contains duplicate modifier key: Alt.");
                        return false;
                    }
                    hasAlt = true;
                    modifierCount++;
                    continue;
                }
                if (upper == "SHIFT")
                {
                    if (hasShift)
                    {
                        error = I18n.T(
                            "快捷键包含重复的修饰键: Shift。",
                            "Hotkey contains duplicate modifier key: Shift.");
                        return false;
                    }
                    hasShift = true;
                    modifierCount++;
                    continue;
                }
                if (upper == "WIN" || upper == "WINDOWS")
                {
                    if (hasWin)
                    {
                        error = I18n.T(
                            "快捷键包含重复的修饰键: Win。",
                            "Hotkey contains duplicate modifier key: Win.");
                        return false;
                    }
                    hasWin = true;
                    modifierCount++;
                    continue;
                }

                ushort vk;
                string canonicalName;
                bool isFn;
                if (!TryParsePrimaryKey(upper, out vk, out canonicalName, out isFn))
                {
                    error = string.Format(
                        I18n.T(
                            "不支持的快捷键键名: \"{0}\"。",
                            "Unsupported hotkey key name: \"{0}\"."),
                        token);
                    return false;
                }

                if (hasPrimary)
                {
                    error = string.Format(
                        I18n.T(
                            "快捷键只能包含一个主键，发现多余键名: \"{0}\"。",
                            "Hotkey must contain only one primary key; found extra key: \"{0}\"."),
                        token);
                    return false;
                }

                hasPrimary = true;
                primaryVk = vk;
                primaryName = canonicalName;
                isFunctionKey = isFn;
            }

            if (modifierCount > MaxModifierCount)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T(
                        "修饰键数量不能超过 {0} 个。",
                        "At most {0} modifier keys are allowed."),
                    MaxModifierCount);
                return false;
            }

            if (!hasPrimary)
            {
                error = I18n.T(
                    "快捷键缺少主键（例如 V、F9 或 Space）。",
                    "Hotkey is missing a primary key (e.g. V, F9, or Space).");
                return false;
            }

            if (!isFunctionKey && modifierCount == 0)
            {
                error = I18n.T(
                    "为防误触，非功能键（除 F1-F24 外）必须至少包含一个修饰键（例如 Ctrl+Shift+V）。",
                    "To prevent accidental triggers, non-function keys (other than F1-F24) must include at least one modifier key (e.g. Ctrl+Shift+V).");
                return false;
            }

            List<ushort> modVks = new List<ushort>(modifierCount);
            List<string> modNames = new List<string>(modifierCount);
            if (hasCtrl)
            {
                modVks.Add(VK_CONTROL);
                modNames.Add("Ctrl");
            }
            if (hasAlt)
            {
                modVks.Add(VK_MENU);
                modNames.Add("Alt");
            }
            if (hasShift)
            {
                modVks.Add(VK_SHIFT);
                modNames.Add("Shift");
            }
            if (hasWin)
            {
                modVks.Add(VK_LWIN);
                modNames.Add("Win");
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < modNames.Count; i++)
            {
                sb.Append(modNames[i]).Append('+');
            }
            sb.Append(primaryName);

            spec = new HotkeySpec(
                modVks.ToArray(),
                modNames.ToArray(),
                primaryVk,
                primaryName,
                isFunctionKey,
                sb.ToString());
            return true;
        }

        private static bool TryParsePrimaryKey(string upperToken, out ushort vk, out string canonicalName, out bool isFunctionKey)
        {
            vk = 0;
            canonicalName = null;
            isFunctionKey = false;

            if (string.IsNullOrEmpty(upperToken))
            {
                return false;
            }

            if (upperToken.Length == 1)
            {
                char c = upperToken[0];
                if (c >= 'A' && c <= 'Z')
                {
                    vk = (ushort)c;
                    canonicalName = upperToken;
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    vk = (ushort)c;
                    canonicalName = upperToken;
                    return true;
                }
                return false;
            }

            if (upperToken[0] == 'F' && upperToken.Length >= 2 && upperToken.Length <= 3)
            {
                string numPart = upperToken.Substring(1);
                int fnNum;
                if (int.TryParse(numPart, NumberStyles.None, CultureInfo.InvariantCulture, out fnNum)
                    && fnNum >= 1 && fnNum <= 24
                    && string.Equals(fnNum.ToString(CultureInfo.InvariantCulture), numPart, StringComparison.Ordinal))
                {
                    vk = (ushort)(VK_F1 + (fnNum - 1));
                    canonicalName = "F" + fnNum.ToString(CultureInfo.InvariantCulture);
                    isFunctionKey = true;
                    return true;
                }
            }

            switch (upperToken)
            {
                case "SPACE":
                    vk = VK_SPACE;
                    canonicalName = "Space";
                    return true;
                case "ENTER":
                case "RETURN":
                    vk = VK_RETURN;
                    canonicalName = "Enter";
                    return true;
                case "TAB":
                    vk = VK_TAB;
                    canonicalName = "Tab";
                    return true;
                case "ESCAPE":
                case "ESC":
                    vk = VK_ESCAPE;
                    canonicalName = "Esc";
                    return true;
                case "INSERT":
                case "INS":
                    vk = VK_INSERT;
                    canonicalName = "Insert";
                    return true;
                case "DELETE":
                case "DEL":
                    vk = VK_DELETE;
                    canonicalName = "Delete";
                    return true;
                case "HOME":
                    vk = VK_HOME;
                    canonicalName = "Home";
                    return true;
                case "END":
                    vk = VK_END;
                    canonicalName = "End";
                    return true;
                case "PAGEUP":
                case "PGUP":
                    vk = VK_PRIOR;
                    canonicalName = "PageUp";
                    return true;
                case "PAGEDOWN":
                case "PGDN":
                    vk = VK_NEXT;
                    canonicalName = "PageDown";
                    return true;
                case "UP":
                    vk = VK_UP;
                    canonicalName = "Up";
                    return true;
                case "DOWN":
                    vk = VK_DOWN;
                    canonicalName = "Down";
                    return true;
                case "LEFT":
                    vk = VK_LEFT;
                    canonicalName = "Left";
                    return true;
                case "RIGHT":
                    vk = VK_RIGHT;
                    canonicalName = "Right";
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 强门禁发送快捷键至目标窗口：
        /// 门禁 1：实时前台与非最小化校验；
        /// 门禁 2：目标进程权限与 UIPI 跨权限阻断检测；
        /// 门禁 3：物理修饰键按住检测（最多等待 250ms 释放，超时放弃防串键）；
        /// 发送：按序按下修饰键 -> 主键按下/释放 -> finally 中逆序释放全部已按修饰键。
        /// </summary>
        public static HotkeySendResult TrySendToWindow(IntPtr targetHwnd, string expression)
        {
            HotkeySpec spec;
            string parseError;
            if (!TryParse(expression, out spec, out parseError))
            {
                return new HotkeySendResult
                {
                    Success = false,
                    Message = parseError
                };
            }

            // 门禁 1：实时窗口有效性、非最小化与前台焦点核验
            if (!IsTargetWindowReadyForInput(targetHwnd))
            {
                return new HotkeySendResult
                {
                    Success = false,
                    BlockedByForeground = true,
                    NormalizedHotkey = spec.NormalizedExpression,
                    Message = I18n.T(
                        "快捷键发送门禁拦截：目标窗口当前不在最前台或处于最小化状态。",
                        "Hotkey send blocked: target window is not foreground or is minimized.")
                };
            }

            // 门禁 2：UIPI 与进程权限检测
            string uipiReason;
            if (IsBlockedByPrivilegeOrUipi(targetHwnd, out uipiReason))
            {
                return new HotkeySendResult
                {
                    Success = false,
                    BlockedByUipi = true,
                    NormalizedHotkey = spec.NormalizedExpression,
                    Message = uipiReason
                };
            }

            // 门禁 3：检测用户是否正按住物理修饰键，最多等待 250ms 释放以防串键
            if (!WaitForPhysicalModifiersReleased(ModifierReleaseWaitMaxMs))
            {
                return new HotkeySendResult
                {
                    Success = false,
                    BlockedByModifierHeld = true,
                    NormalizedHotkey = spec.NormalizedExpression,
                    Message = I18n.T(
                        "快捷键发送门禁拦截：检测到用户正按住物理修饰键（Ctrl/Alt/Shift/Win），为防串键已取消发送。",
                        "Hotkey send blocked: a physical modifier key (Ctrl/Alt/Shift/Win) is currently held down; aborted to prevent key chord collision.")
                };
            }

            // 发送前瞬时二次前台校验（防止等待期间前台焦点切换）
            if (!IsTargetWindowReadyForInput(targetHwnd))
            {
                return new HotkeySendResult
                {
                    Success = false,
                    BlockedByForeground = true,
                    NormalizedHotkey = spec.NormalizedExpression,
                    Message = I18n.T(
                        "快捷键发送门禁拦截：发键前目标窗口焦点发生变化，已取消发送。",
                        "Hotkey send blocked: target window lost foreground focus before sending.")
                };
            }

            ushort[] modVks = spec.ModifierVirtualKeys;
            List<ushort> pressedModifiers = new List<ushort>(modVks.Length);
            bool primaryDown = false;
            int sendErr = 0;

            try
            {
                for (int i = 0; i < modVks.Length; i++)
                {
                    if (!SendKeyEvent(modVks[i], false, out sendErr))
                    {
                        return BuildSendFailureResult(spec.NormalizedExpression, sendErr);
                    }
                    pressedModifiers.Add(modVks[i]);
                }

                if (pressedModifiers.Count > 0)
                {
                    Thread.Sleep(15);
                }

                if (!SendKeyEvent(spec.PrimaryVirtualKey, false, out sendErr))
                {
                    return BuildSendFailureResult(spec.NormalizedExpression, sendErr);
                }
                primaryDown = true;

                Thread.Sleep(20);

                if (!SendKeyEvent(spec.PrimaryVirtualKey, true, out sendErr))
                {
                    return BuildSendFailureResult(spec.NormalizedExpression, sendErr);
                }
                primaryDown = false;
            }
            catch (Exception ex)
            {
                return new HotkeySendResult
                {
                    Success = false,
                    NormalizedHotkey = spec.NormalizedExpression,
                    Message = I18n.T("发送快捷键时发生异常: ", "Exception while sending hotkey: ") + ex.Message
                };
            }
            finally
            {
                if (primaryDown)
                {
                    int ignoredErr;
                    try { SendKeyEvent(spec.PrimaryVirtualKey, true, out ignoredErr); } catch { }
                }

                // 逆序释放所有已按下修饰键，确保绝不卡键
                for (int i = pressedModifiers.Count - 1; i >= 0; i--)
                {
                    int ignoredErr;
                    try { SendKeyEvent(pressedModifiers[i], true, out ignoredErr); } catch { }
                }
            }

            return new HotkeySendResult
            {
                Success = true,
                NormalizedHotkey = spec.NormalizedExpression,
                Message = string.Format(
                    I18n.T("已向目标窗口发送快捷键 [{0}]。", "Sent hotkey [{0}] to target window."),
                    spec.NormalizedExpression)
            };
        }

        private static HotkeySendResult BuildSendFailureResult(string normalizedHotkey, int win32Error)
        {
            bool uipiSuspected = (win32Error == ERROR_ACCESS_DENIED);
            string msg = uipiSuspected
                ? I18n.T(
                    "SendInput 发送快捷键被系统权限/UIPI 拒绝（目标窗口可能处于更高权限级别）。",
                    "SendInput was denied by system privilege/UIPI (target window may run at a higher privilege level).")
                : string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T(
                        "SendInput 发送快捷键 [{0}] 失败（Win32 错误码: {1}，可能被安全策略或 UIPI 拦截）。",
                        "SendInput failed for hotkey [{0}] (Win32 error {1}; may be blocked by security policy or UIPI)."),
                    normalizedHotkey,
                    win32Error);

            return new HotkeySendResult
            {
                Success = false,
                BlockedByUipi = uipiSuspected,
                NormalizedHotkey = normalizedHotkey,
                Message = msg
            };
        }

        private static bool IsTargetWindowReadyForInput(IntPtr targetHwnd)
        {
            return targetHwnd != IntPtr.Zero
                && IsWindow(targetHwnd)
                && !IsIconic(targetHwnd)
                && GetForegroundWindow() == targetHwnd;
        }

        private static bool IsBlockedByPrivilegeOrUipi(IntPtr targetHwnd, out string reason)
        {
            reason = null;

            uint targetPid;
            GetWindowThreadProcessId(targetHwnd, out targetPid);
            if (targetPid == 0)
            {
                reason = I18n.T(
                    "快捷键发送门禁拦截：无法解析目标窗口所属进程，已取消发键。",
                    "Hotkey send blocked: unable to resolve target window process.");
                return true;
            }

            uint currentPid;
            using (Process currentProc = Process.GetCurrentProcess())
            {
                currentPid = (uint)currentProc.Id;
            }
            if (targetPid == currentPid)
            {
                return false;
            }

            bool currentElevated = IsCurrentProcessElevated();
            uint currentIntegrityRid;
            bool hasCurrentIntegrity = TryGetCurrentProcessIntegrityRid(out currentIntegrityRid);

            IntPtr hTargetProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, targetPid);
            if (hTargetProc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T(
                        "快捷键发送门禁拦截：无法查询目标进程权限（Win32 错误码: {0}，目标可能以更高权限运行，存在 UIPI 阻断）。",
                        "Hotkey send blocked: cannot query target process privileges (Win32 error {0}; target may be elevated / blocked by UIPI)."),
                    err);
                return true;
            }

            try
            {
                IntPtr hToken = IntPtr.Zero;
                if (OpenProcessToken(hTargetProc, TOKEN_QUERY, out hToken) && hToken != IntPtr.Zero)
                {
                    try
                    {
                        uint targetIntegrityRid;
                        if (hasCurrentIntegrity && TryGetTokenIntegrityRid(hToken, out targetIntegrityRid))
                        {
                            if (targetIntegrityRid > currentIntegrityRid)
                            {
                                reason = I18n.T(
                                    "快捷键发送门禁拦截：目标窗口完整性级别高于当前进程（UIPI 跨权限阻断），请以同等管理员权限运行 FolaWake 或以普通权限运行目标应用。",
                                    "Hotkey send blocked: target window runs at a higher integrity level (UIPI block). Run FolaWake with matching elevation or run the target app non-elevated.");
                                return true;
                            }
                            return false;
                        }

                        bool targetElevated;
                        if (TryGetTokenElevated(hToken, out targetElevated))
                        {
                            if (targetElevated && !currentElevated)
                            {
                                reason = I18n.T(
                                    "快捷键发送门禁拦截：目标窗口以管理员权限运行而 FolaWake 为标准权限（UIPI 阻断），已取消发键。",
                                    "Hotkey send blocked: target window is elevated while FolaWake runs non-elevated (UIPI block).");
                                return true;
                            }
                            return false;
                        }
                    }
                    finally
                    {
                        CloseHandle(hToken);
                    }
                }
                else
                {
                    int tokenErr = Marshal.GetLastWin32Error();
                    if (!currentElevated && tokenErr == ERROR_ACCESS_DENIED)
                    {
                        reason = I18n.T(
                            "快捷键发送门禁拦截：目标进程拒绝读取安全令牌（目标可能以管理员或更高完整性级别运行，受 UIPI 阻断），已取消发键。",
                            "Hotkey send blocked: access denied reading target process token (target is likely elevated / UIPI blocked).");
                        return true;
                    }
                }

                // 降级兜底：若未能读取目标令牌，再用 PROCESS_QUERY_INFORMATION 交叉核验
                if (!currentElevated)
                {
                    IntPtr hFull = OpenProcess(PROCESS_QUERY_INFORMATION, false, targetPid);
                    if (hFull != IntPtr.Zero)
                    {
                        CloseHandle(hFull);
                    }
                    else if (Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED)
                    {
                        reason = I18n.T(
                            "快捷键发送门禁拦截：无法以完整查询权限访问目标进程（目标可能以管理员权限运行，受 UIPI 阻断），已取消发键。",
                            "Hotkey send blocked: full process query access denied (target may be elevated / UIPI blocked).");
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                CloseHandle(hTargetProc);
            }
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

        private static bool TryGetCurrentProcessIntegrityRid(out uint rid)
        {
            rid = 0;
            IntPtr hToken = IntPtr.Zero;
            try
            {
                using (Process current = Process.GetCurrentProcess())
                {
                    if (!OpenProcessToken(current.Handle, TOKEN_QUERY, out hToken) || hToken == IntPtr.Zero)
                    {
                        return false;
                    }
                }
                return TryGetTokenIntegrityRid(hToken, out rid);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hToken != IntPtr.Zero)
                {
                    CloseHandle(hToken);
                }
            }
        }

        private static bool TryGetTokenElevated(IntPtr hToken, out bool isElevated)
        {
            isElevated = false;
            int size = Marshal.SizeOf(typeof(TOKEN_ELEVATION));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                int returnLength;
                if (!GetTokenInformation(hToken, TokenElevation, buffer, size, out returnLength))
                {
                    return false;
                }
                TOKEN_ELEVATION elevation = (TOKEN_ELEVATION)Marshal.PtrToStructure(buffer, typeof(TOKEN_ELEVATION));
                isElevated = (elevation.TokenIsElevated != 0);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static bool TryGetTokenIntegrityRid(IntPtr hToken, out uint rid)
        {
            rid = 0;
            int neededLength = 0;
            GetTokenInformation(hToken, TokenIntegrityLevel, IntPtr.Zero, 0, out neededLength);
            if (neededLength <= 0)
            {
                return false;
            }

            IntPtr buffer = Marshal.AllocHGlobal(neededLength);
            try
            {
                int actualLength;
                if (!GetTokenInformation(hToken, TokenIntegrityLevel, buffer, neededLength, out actualLength))
                {
                    return false;
                }

                TOKEN_MANDATORY_LABEL label = (TOKEN_MANDATORY_LABEL)Marshal.PtrToStructure(buffer, typeof(TOKEN_MANDATORY_LABEL));
                if (label.Label.Sid == IntPtr.Zero)
                {
                    return false;
                }

                IntPtr countPtr = GetSidSubAuthorityCount(label.Label.Sid);
                if (countPtr == IntPtr.Zero)
                {
                    return false;
                }

                byte subAuthCount = Marshal.ReadByte(countPtr);
                if (subAuthCount == 0)
                {
                    return false;
                }

                IntPtr ridPtr = GetSidSubAuthority(label.Label.Sid, (uint)(subAuthCount - 1));
                if (ridPtr == IntPtr.Zero)
                {
                    return false;
                }

                rid = (uint)Marshal.ReadInt32(ridPtr);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static bool WaitForPhysicalModifiersReleased(int maxWaitMs)
        {
            if (!IsAnyModifierPhysicallyDown())
            {
                return true;
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < maxWaitMs)
            {
                Thread.Sleep(ModifierPollIntervalMs);
                if (!IsAnyModifierPhysicallyDown())
                {
                    return true;
                }
            }

            return !IsAnyModifierPhysicallyDown();
        }

        private static bool IsAnyModifierPhysicallyDown()
        {
            for (int i = 0; i < PhysicalModifierCheckKeys.Length; i++)
            {
                if ((GetAsyncKeyState(PhysicalModifierCheckKeys[i]) & 0x8000) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsExtendedVirtualKey(ushort vk)
        {
            switch (vk)
            {
                case VK_LWIN:
                case VK_RWIN:
                case VK_INSERT:
                case VK_DELETE:
                case VK_HOME:
                case VK_END:
                case VK_PRIOR:
                case VK_NEXT:
                case VK_UP:
                case VK_DOWN:
                case VK_LEFT:
                case VK_RIGHT:
                    return true;
                default:
                    return false;
            }
        }

        private static bool SendKeyEvent(ushort vk, bool keyUp, out int win32Error)
        {
            win32Error = 0;
            uint flags = 0;
            if (IsExtendedVirtualKey(vk))
            {
                flags |= KEYEVENTF_EXTENDEDKEY;
            }
            if (keyUp)
            {
                flags |= KEYEVENTF_KEYUP;
            }

            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = vk;
            inputs[0].u.ki.wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);
            inputs[0].u.ki.dwFlags = flags;
            inputs[0].u.ki.time = 0;
            inputs[0].u.ki.dwExtraInfo = UIntPtr.Zero;

            uint sent = SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
            return true;
        }
    }
}
