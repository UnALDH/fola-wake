using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace FolaWake
{
    public class AppConfig
    {
        public const int DefaultEndSilenceTimeoutMs = 320;
        public const int MinEndSilenceTimeoutMs = 150;
        public const int MaxEndSilenceTimeoutMs = 2000;
        public const double MinConfidenceThreshold = 0.05;
        public const double MaxConfidenceThreshold = 1.0;
        public const int MinCooldownSeconds = 0;
        public const int MaxCooldownSeconds = 300;

        public string AppName { get; set; }
        public string UiLanguage { get; set; }
        public string[] WakeWords { get; set; }
        public string Culture { get; set; }
        public double ConfidenceThreshold { get; set; }
        public int CooldownSeconds { get; set; }
        public int EndSilenceTimeoutMs { get; set; }
        public string TargetProcessName { get; set; }
        public string CustomVoiceButtonRegex { get; set; }
        public string ActivationHotkey { get; set; }
        public bool PlayBeep { get; set; }
        public bool ShowTrayBalloonOnWake { get; set; }
        public bool LogBackgroundSpeech { get; set; }

        public AppConfig()
        {
            AppName = "FolaWake";
            UiLanguage = "auto";
            WakeWords = new string[]
            {
                "Fola",
                "Hey Fola",
                "Hello Fola",
                "Hi Fola",
                "佛拉",
                "福拉",
                "弗拉",
                "扶拉",
                "嗨佛拉",
                "你好佛拉",
                "唤醒语音"
            };
            Culture = "auto";
            ConfidenceThreshold = 0.55;
            CooldownSeconds = 4;
            EndSilenceTimeoutMs = DefaultEndSilenceTimeoutMs;
            TargetProcessName = "Antigravity";
            CustomVoiceButtonRegex = "";
            ActivationHotkey = "";
            PlayBeep = true;
            ShowTrayBalloonOnWake = false;
            LogBackgroundSpeech = false;
        }

        public static string GetConfigPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(baseDir, "config.json");
        }

        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            string normalized = name.Trim();
            if (normalized.Length >= 2 && normalized[0] == '"' && normalized[normalized.Length - 1] == '"')
            {
                normalized = normalized.Substring(1, normalized.Length - 2).Trim();
            }

            while (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(0, normalized.Length - 4).Trim();
            }
            return normalized;
        }

        public string Validate()
        {
            if (WakeWords == null)
            {
                return I18n.T("WakeWords 不能为空，请至少配置一个唤醒词。", "WakeWords cannot be null. Please specify at least one wake word.");
            }

            int validWordCount = 0;
            for (int i = 0; i < WakeWords.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(WakeWords[i]))
                {
                    validWordCount++;
                }
            }
            if (validWordCount == 0)
            {
                return I18n.T("请至少配置一个非空唤醒词。", "Please specify at least one non-empty wake word.");
            }

            if (double.IsNaN(ConfidenceThreshold) || double.IsInfinity(ConfidenceThreshold) ||
                ConfidenceThreshold < MinConfidenceThreshold || ConfidenceThreshold > MaxConfidenceThreshold)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T("ConfidenceThreshold 必须在 {0:0.##} 到 {1:0.##} 之间。", "ConfidenceThreshold must be between {0:0.##} and {1:0.##}."),
                    MinConfidenceThreshold,
                    MaxConfidenceThreshold);
            }

            if (CooldownSeconds < MinCooldownSeconds || CooldownSeconds > MaxCooldownSeconds)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T("CooldownSeconds 必须在 {0} 到 {1} 之间。", "CooldownSeconds must be between {0} and {1}."),
                    MinCooldownSeconds,
                    MaxCooldownSeconds);
            }

            if (EndSilenceTimeoutMs < MinEndSilenceTimeoutMs || EndSilenceTimeoutMs > MaxEndSilenceTimeoutMs)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    I18n.T("EndSilenceTimeoutMs 必须在 {0} 到 {1} 毫秒之间。", "EndSilenceTimeoutMs must be between {0} and {1} ms."),
                    MinEndSilenceTimeoutMs,
                    MaxEndSilenceTimeoutMs);
            }

            string normalizedTarget = NormalizeProcessName(TargetProcessName);
            if (string.IsNullOrEmpty(normalizedTarget))
            {
                return I18n.T("TargetProcessName 不能为空。", "TargetProcessName cannot be empty.");
            }

            if (!string.IsNullOrWhiteSpace(UiLanguage))
            {
                string lang = UiLanguage.Trim();
                if (!string.Equals(lang, "auto", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase))
                {
                    return I18n.T("UiLanguage 仅支持 \"auto\"、\"zh\" 或 \"en\"。", "UiLanguage must be \"auto\", \"zh\", or \"en\".");
                }
            }

            if (!string.IsNullOrWhiteSpace(CustomVoiceButtonRegex))
            {
                try
                {
                    new Regex(CustomVoiceButtonRegex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
                }
                catch (ArgumentException ex)
                {
                    return I18n.T("CustomVoiceButtonRegex 正则表达式语法无效: ", "Invalid CustomVoiceButtonRegex syntax: ") + ex.Message;
                }
            }

            if (string.IsNullOrWhiteSpace(ActivationHotkey))
            {
                ActivationHotkey = "";
            }
            else
            {
                HotkeySpec parsedHotkey;
                string hotkeyError;
                if (!HotkeySender.TryParse(ActivationHotkey, out parsedHotkey, out hotkeyError))
                {
                    return I18n.T("ActivationHotkey 快捷键无效: ", "Invalid ActivationHotkey: ") + hotkeyError;
                }
                ActivationHotkey = HotkeySender.Normalize(ActivationHotkey);
            }

            return null;
        }

        public static AppConfig ParseStrict(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidOperationException(I18n.T("配置 JSON 内容不能为空。", "Configuration JSON content cannot be empty."));
            }

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            AppConfig parsed = serializer.Deserialize<AppConfig>(json);
            if (parsed == null)
            {
                throw new InvalidOperationException(I18n.T("配置 JSON 内容无效。", "Configuration JSON content is invalid."));
            }

            AppConfig defaults = new AppConfig();
            if (string.IsNullOrWhiteSpace(parsed.AppName)) parsed.AppName = defaults.AppName;
            if (string.IsNullOrWhiteSpace(parsed.UiLanguage)) parsed.UiLanguage = defaults.UiLanguage;
            else parsed.UiLanguage = parsed.UiLanguage.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(parsed.Culture)) parsed.Culture = defaults.Culture;
            else parsed.Culture = parsed.Culture.Trim();
            if (parsed.CustomVoiceButtonRegex == null) parsed.CustomVoiceButtonRegex = "";
            if (parsed.ActivationHotkey == null) parsed.ActivationHotkey = "";
            else parsed.ActivationHotkey = parsed.ActivationHotkey.Trim();
            parsed.TargetProcessName = NormalizeProcessName(parsed.TargetProcessName);
            parsed.WakeWords = CleanWakeWords(parsed.WakeWords);

            string validationError = parsed.Validate();
            if (validationError != null)
            {
                throw new InvalidOperationException(validationError);
            }

            return parsed;
        }

        public static AppConfig LoadOrCreate(Action<string> logger)
        {
            string path = GetConfigPath();
            AppConfig defaults = new AppConfig();

            if (!File.Exists(path))
            {
                try
                {
                    Save(defaults, path);
                    if (logger != null)
                    {
                        logger(I18n.T("已自动生成默认配置文件 (config.json)", "Created default configuration file (config.json)."));
                    }
                }
                catch (Exception ex)
                {
                    if (logger != null)
                    {
                        logger(I18n.T("写入默认配置失败（将使用内存默认配置运行）: ", "Failed to write default config (running with in-memory defaults): ") + ex.Message);
                    }
                }
                return defaults;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                AppConfig loaded = serializer.Deserialize<AppConfig>(json);
                if (loaded == null)
                {
                    return defaults;
                }

                if (string.IsNullOrWhiteSpace(loaded.AppName)) loaded.AppName = defaults.AppName;
                if (string.IsNullOrWhiteSpace(loaded.UiLanguage)) loaded.UiLanguage = defaults.UiLanguage;
                else
                {
                    string lang = loaded.UiLanguage.Trim().ToLowerInvariant();
                    loaded.UiLanguage = (lang == "zh" || lang == "en" || lang == "auto") ? lang : defaults.UiLanguage;
                }

                string[] cleanedWords = CleanWakeWords(loaded.WakeWords);
                loaded.WakeWords = cleanedWords.Length > 0 ? cleanedWords : defaults.WakeWords;

                if (string.IsNullOrWhiteSpace(loaded.Culture)) loaded.Culture = defaults.Culture;
                else loaded.Culture = loaded.Culture.Trim();

                if (double.IsNaN(loaded.ConfidenceThreshold) || double.IsInfinity(loaded.ConfidenceThreshold) ||
                    loaded.ConfidenceThreshold < MinConfidenceThreshold || loaded.ConfidenceThreshold > MaxConfidenceThreshold)
                {
                    loaded.ConfidenceThreshold = defaults.ConfidenceThreshold;
                }

                if (loaded.CooldownSeconds < MinCooldownSeconds || loaded.CooldownSeconds > MaxCooldownSeconds)
                {
                    loaded.CooldownSeconds = defaults.CooldownSeconds;
                }

                if (loaded.EndSilenceTimeoutMs < MinEndSilenceTimeoutMs || loaded.EndSilenceTimeoutMs > MaxEndSilenceTimeoutMs)
                {
                    loaded.EndSilenceTimeoutMs = defaults.EndSilenceTimeoutMs;
                }

                string normalizedTarget = NormalizeProcessName(loaded.TargetProcessName);
                loaded.TargetProcessName = string.IsNullOrEmpty(normalizedTarget) ? defaults.TargetProcessName : normalizedTarget;

                if (loaded.CustomVoiceButtonRegex == null)
                {
                    loaded.CustomVoiceButtonRegex = "";
                }
                else if (!string.IsNullOrWhiteSpace(loaded.CustomVoiceButtonRegex))
                {
                    try
                    {
                        new Regex(loaded.CustomVoiceButtonRegex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
                    }
                    catch (ArgumentException ex)
                    {
                        if (logger != null)
                        {
                            logger(I18n.T("CustomVoiceButtonRegex 语法无效，已忽略该正则: ", "Invalid CustomVoiceButtonRegex syntax, ignoring custom regex: ") + ex.Message);
                        }
                        loaded.CustomVoiceButtonRegex = "";
                    }
                }

                if (string.IsNullOrWhiteSpace(loaded.ActivationHotkey))
                {
                    loaded.ActivationHotkey = "";
                }
                else
                {
                    HotkeySpec parsedHotkey;
                    string hotkeyError;
                    if (!HotkeySender.TryParse(loaded.ActivationHotkey, out parsedHotkey, out hotkeyError))
                    {
                        if (logger != null)
                        {
                            logger(I18n.T("ActivationHotkey 配置无效，已忽略兜底快捷键: ", "Invalid ActivationHotkey, ignoring fallback hotkey: ") + hotkeyError);
                        }
                        loaded.ActivationHotkey = "";
                    }
                    else
                    {
                        loaded.ActivationHotkey = HotkeySender.Normalize(loaded.ActivationHotkey);
                    }
                }

                return loaded;
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger(I18n.T("解析 config.json 失败，将使用默认配置: ", "Failed to parse config.json, using default config: ") + ex.Message);
                }
                return defaults;
            }
        }

        private static string[] CleanWakeWords(string[] words)
        {
            if (words == null || words.Length == 0)
            {
                return new string[0];
            }

            List<string> result = new List<string>(words.Length);
            for (int i = 0; i < words.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(words[i]))
                {
                    result.Add(words[i].Trim());
                }
            }
            return result.ToArray();
        }

        public static string ToJson(AppConfig config)
        {
            if (config == null)
            {
                config = new AppConfig();
            }

            string[] words = config.WakeWords ?? new string[0];
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"AppName\": \"").Append(EscapeJson(config.AppName)).Append("\",\n");
            sb.Append("  \"UiLanguage\": \"").Append(EscapeJson(config.UiLanguage)).Append("\",\n");
            sb.Append("  \"WakeWords\": [\n");
            for (int i = 0; i < words.Length; i++)
            {
                string comma = (i < words.Length - 1) ? "," : "";
                sb.Append("    \"").Append(EscapeJson(words[i])).Append("\"").Append(comma).Append("\n");
            }
            sb.Append("  ],\n");
            sb.Append("  \"Culture\": \"").Append(EscapeJson(config.Culture)).Append("\",\n");
            sb.Append("  \"ConfidenceThreshold\": ").Append(config.ConfidenceThreshold.ToString("0.###", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"CooldownSeconds\": ").Append(config.CooldownSeconds.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"EndSilenceTimeoutMs\": ").Append(config.EndSilenceTimeoutMs.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"TargetProcessName\": \"").Append(EscapeJson(NormalizeProcessName(config.TargetProcessName))).Append("\",\n");
            sb.Append("  \"CustomVoiceButtonRegex\": \"").Append(EscapeJson(config.CustomVoiceButtonRegex)).Append("\",\n");
            sb.Append("  \"ActivationHotkey\": \"").Append(EscapeJson(config.ActivationHotkey)).Append("\",\n");
            sb.Append("  \"PlayBeep\": ").Append(config.PlayBeep ? "true" : "false").Append(",\n");
            sb.Append("  \"ShowTrayBalloonOnWake\": ").Append(config.ShowTrayBalloonOnWake ? "true" : "false").Append(",\n");
            sb.Append("  \"LogBackgroundSpeech\": ").Append(config.LogBackgroundSpeech ? "true" : "false").Append("\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        public static string Save(AppConfig config, string path)
        {
            string json = ToJson(config);
            return SaveRawAtomic(json, path);
        }

        public static string SaveRawAtomic(string content, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Config path cannot be empty.", "path");
            }

            string normalizedContent = content ?? "";
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = path + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, normalizedContent, new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tempPath, path, null, true);
                    }
                    catch
                    {
                        File.Copy(tempPath, path, true);
                        File.Delete(tempPath);
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }

                return ComputeContentHash(normalizedContent);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException(
                    I18n.T(
                        "程序所在目录没有写入权限（如位于 Program Files 等受保护目录），请将 FolaWake 移至可写目录后再保存配置。",
                        "No write permission in the application directory (for example under Program Files). Move FolaWake to a writable folder to save configuration."),
                    ex);
            }
            catch (IOException ex)
            {
                if (IsReadOnlyDirectory(dir))
                {
                    throw new IOException(
                        I18n.T(
                            "程序目录为只读或受系统保护，无法保存 config.json。请将 FolaWake 移至可写目录。",
                            "The application directory is read-only or protected. Move FolaWake to a writable folder to save config.json."),
                        ex);
                }
                throw;
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }
        }

        private static bool IsReadOnlyDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                DirectoryInfo info = new DirectoryInfo(dir);
                return info.Exists && ((info.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly);
            }
            catch
            {
                return false;
            }
        }

        public static string ComputeContentHash(string content)
        {
            string normalized = (content ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            if (normalized.Length > 0 && normalized[0] == '\uFEFF')
            {
                normalized = normalized.Substring(1);
            }

            byte[] bytes = Encoding.UTF8.GetBytes(normalized);
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(bytes);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public static string ComputeFileHash(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return null;
                }
                string content = File.ReadAllText(path, Encoding.UTF8);
                return ComputeContentHash(content);
            }
            catch
            {
                return null;
            }
        }

        public static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }

            StringBuilder sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '\"':
                        sb.Append("\\\"");
                        break;
                    case '\b':
                        sb.Append("\\b");
                        break;
                    case '\f':
                        sb.Append("\\f");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
