using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace FolaWake
{
    public class AppConfig
    {
        public string AppName { get; set; }
        public string UiLanguage { get; set; }
        public string[] WakeWords { get; set; }
        public string Culture { get; set; }
        public double ConfidenceThreshold { get; set; }
        public int CooldownSeconds { get; set; }
        public string TargetProcessName { get; set; }
        public string CustomVoiceButtonRegex { get; set; }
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
            TargetProcessName = "Antigravity";
            CustomVoiceButtonRegex = "";
            PlayBeep = true;
            ShowTrayBalloonOnWake = false;
            LogBackgroundSpeech = false;
        }

        public static string GetConfigPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(baseDir, "config.json");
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
                        logger(I18n.T("写入默认配置失败: ", "Failed to write default config: ") + ex.Message);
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
                if (loaded.WakeWords == null || loaded.WakeWords.Length == 0) loaded.WakeWords = defaults.WakeWords;
                if (string.IsNullOrWhiteSpace(loaded.Culture)) loaded.Culture = defaults.Culture;
                if (loaded.ConfidenceThreshold <= 0 || loaded.ConfidenceThreshold > 1.0) loaded.ConfidenceThreshold = defaults.ConfidenceThreshold;
                if (loaded.CooldownSeconds < 0) loaded.CooldownSeconds = defaults.CooldownSeconds;
                if (string.IsNullOrWhiteSpace(loaded.TargetProcessName)) loaded.TargetProcessName = defaults.TargetProcessName;
                if (loaded.CustomVoiceButtonRegex == null) loaded.CustomVoiceButtonRegex = "";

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

        public static void Save(AppConfig config, string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"AppName\": \"" + EscapeJson(config.AppName) + "\",");
            sb.AppendLine("  \"UiLanguage\": \"" + EscapeJson(config.UiLanguage) + "\",");
            sb.AppendLine("  \"WakeWords\": [");
            for (int i = 0; i < config.WakeWords.Length; i++)
            {
                string comma = (i < config.WakeWords.Length - 1) ? "," : "";
                sb.AppendLine("    \"" + EscapeJson(config.WakeWords[i]) + "\"" + comma);
            }
            sb.AppendLine("  ],");
            sb.AppendLine("  \"Culture\": \"" + EscapeJson(config.Culture) + "\",");
            sb.AppendLine("  \"ConfidenceThreshold\": " + config.ConfidenceThreshold.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ",");
            sb.AppendLine("  \"CooldownSeconds\": " + config.CooldownSeconds + ",");
            sb.AppendLine("  \"TargetProcessName\": \"" + EscapeJson(config.TargetProcessName) + "\",");
            sb.AppendLine("  \"CustomVoiceButtonRegex\": \"" + EscapeJson(config.CustomVoiceButtonRegex) + "\",");
            sb.AppendLine("  \"PlayBeep\": " + (config.PlayBeep ? "true" : "false") + ",");
            sb.AppendLine("  \"ShowTrayBalloonOnWake\": " + (config.ShowTrayBalloonOnWake ? "true" : "false") + ",");
            sb.AppendLine("  \"LogBackgroundSpeech\": " + (config.LogBackgroundSpeech ? "true" : "false"));
            sb.AppendLine("}");

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static string EscapeJson(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
