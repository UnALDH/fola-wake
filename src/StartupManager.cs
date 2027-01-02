using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FolaWake
{
    public static class StartupManager
    {
        private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "FolaWake";

        /// <summary>
        /// 纯只读查询当前可执行文件是否已启用开机自启（严禁产生任何注册表写入副作用）。
        /// </summary>
        public static bool IsAutoStartEnabled()
        {
            return IsAutoStartEnabledForPath(Application.ExecutablePath);
        }

        public static bool IsAutoStartEnabledForPath(string executablePath)
        {
            string saved = ReadRunCommand();
            if (string.IsNullOrWhiteSpace(saved))
            {
                return false;
            }

            string registeredExe = ExtractExecutablePathFromCommand(saved);
            return PathsEqual(registeredExe, executablePath);
        }

        /// <summary>
        /// 显式迁移旧版未携带 --minimized 参数的自启项（与只读查询分离）。
        /// </summary>
        public static bool MigrateLegacyAutoStartIfNeeded(Action<string> logger)
        {
            try
            {
                string saved = ReadRunCommand();
                if (string.IsNullOrWhiteSpace(saved))
                {
                    return false;
                }

                string registeredExe = ExtractExecutablePathFromCommand(saved);
                string currentExe = Application.ExecutablePath;
                if (!PathsEqual(registeredExe, currentExe))
                {
                    return false;
                }

                if (HasMinimizedArg(saved))
                {
                    return false;
                }

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegPath))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    key.SetValue(RunValueName, BuildAutoStartCommand(currentExe));
                }

                if (logger != null)
                {
                    logger(I18n.T(
                        "已自动将旧版开机自启项迁移为静默进托盘模式 (--minimized)。",
                        "Migrated legacy startup entry to silent tray mode (--minimized)."));
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 设置开机自启并返回核验后的真实注册表状态，保证 UI 勾选与实际状态完全一致。
        /// </summary>
        public static bool SetAutoStart(bool enable, Action<string> logger, out string errorMessage)
        {
            errorMessage = null;
            try
            {
                if (enable)
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegPath))
                    {
                        if (key == null)
                        {
                            errorMessage = I18n.T("无法创建或打开开机自启注册表项。", "Unable to create or open the startup registry key.");
                            return IsAutoStartEnabled();
                        }
                        key.SetValue(RunValueName, BuildAutoStartCommand(Application.ExecutablePath));
                    }
                }
                else
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, true))
                    {
                        if (key != null && key.GetValue(RunValueName) != null)
                        {
                            key.DeleteValue(RunValueName, false);
                        }
                    }
                }

                bool actual = IsAutoStartEnabled();
                if (actual != enable)
                {
                    errorMessage = I18n.T(
                        "注册表写入后核验状态不匹配，可能被安全软件拦截。",
                        "Startup registry verification did not match the requested state (possibly blocked by security software).");
                    if (logger != null)
                    {
                        logger(I18n.T("设置开机自启未生效: ", "Startup setting did not take effect: ") + errorMessage);
                    }
                    return actual;
                }

                if (logger != null)
                {
                    logger(enable
                        ? I18n.T("已开启开机自动启动（静默进托盘）。", "Enabled Start with Windows (starts minimized to tray).")
                        : I18n.T("已取消开机自动启动。", "Disabled Start with Windows."));
                }
                return actual;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                if (logger != null)
                {
                    logger(I18n.T("设置开机自启失败: ", "Failed to update startup setting: ") + ex.Message);
                }
                return IsAutoStartEnabled();
            }
        }

        public static string BuildAutoStartCommand(string executablePath)
        {
            string fullPath = NormalizeFullPath(executablePath);
            return "\"" + fullPath + "\" --minimized";
        }

        public static string ExtractExecutablePathFromCommand(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine))
            {
                return "";
            }

            string trimmed = commandLine.Trim();
            if (trimmed[0] == '\"')
            {
                int closingQuote = trimmed.IndexOf('\"', 1);
                if (closingQuote > 1)
                {
                    return trimmed.Substring(1, closingQuote - 1).Trim();
                }
                return trimmed.Substring(1).Trim();
            }

            int exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex >= 0)
            {
                int endPos = exeIndex + 4;
                if (endPos == trimmed.Length || char.IsWhiteSpace(trimmed[endPos]))
                {
                    return trimmed.Substring(0, endPos).Trim();
                }
            }

            int firstSpace = trimmed.IndexOf(' ');
            if (firstSpace > 0)
            {
                return trimmed.Substring(0, firstSpace).Trim();
            }

            return trimmed;
        }

        public static bool PathsEqual(string pathA, string pathB)
        {
            string normA = NormalizeFullPath(pathA);
            string normB = NormalizeFullPath(pathB);
            if (string.IsNullOrEmpty(normA) || string.IsNullOrEmpty(normB))
            {
                return false;
            }
            return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeFullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "";
            }

            string trimmed = path.Trim().Trim('\"');
            if (trimmed.Length == 0)
            {
                return "";
            }

            try
            {
                return Path.GetFullPath(trimmed).TrimEnd('\\', '/');
            }
            catch
            {
                return trimmed.TrimEnd('\\', '/');
            }
        }

        private static bool HasMinimizedArg(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine))
            {
                return false;
            }

            string trimmed = commandLine.Trim();
            string argsPart = "";
            if (trimmed[0] == '\"')
            {
                int closingQuote = trimmed.IndexOf('\"', 1);
                if (closingQuote > 0 && closingQuote + 1 < trimmed.Length)
                {
                    argsPart = trimmed.Substring(closingQuote + 1);
                }
            }
            else
            {
                string exe = ExtractExecutablePathFromCommand(trimmed);
                if (exe.Length < trimmed.Length)
                {
                    argsPart = trimmed.Substring(exe.Length);
                }
            }

            string[] tokens = argsPart.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (string.Equals(tokens[i], "--minimized", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tokens[i], "-m", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReadRunCommand()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
                {
                    if (key == null) return null;
                    object val = key.GetValue(RunValueName);
                    return val != null ? val.ToString() : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
