using System;
using System.Text;
using System.Text.RegularExpressions;

namespace FolaWake
{
    public enum VoiceButtonRole
    {
        None = 0,
        Start = 1,
        Unmute = 2,
        EndVoice = 3
    }

    public class VoiceButtonEvaluation
    {
        public VoiceButtonRole Role { get; set; }
        public bool IsEndVoice { get; set; }
        public bool IsUnmute { get; set; }
        public bool IsStartCandidate { get; set; }
        public int StartPriority { get; set; }
        public string DisplayLabel { get; set; }
    }

    /// <summary>
    /// 语音按钮纯逻辑匹配器（零 UIA/WinForms 依赖，支持独立单元测试）。
    /// </summary>
    public static class VoiceButtonMatcher
    {
        public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

        private const RegexOptions DefaultRegexOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex EndVoiceRegex = new Regex(
            @"结束语音|停止语音|关闭语音|退出语音|結束語音|停止語音|關閉語音|退出語音|\bEnd\s+voice\b|\bStop\s+voice\b|\bLeave\s+voice\b|\bExit\s+voice\b",
            DefaultRegexOptions,
            RegexTimeout);

        private static readonly Regex UnmuteRegex = new Regex(
            @"取消麦克风静音|取消静音|开启麦克风|解除静音|取消麥克風靜音|取消靜音|開啟麥克風|解除靜音|\bUnmute\b",
            DefaultRegexOptions,
            RegexTimeout);

        private static readonly Regex StrongStartRegex = new Regex(
            @"语音|語音|通话|通話|\bVoice\b",
            DefaultRegexOptions,
            RegexTimeout);

        private static readonly Regex StartCandidateRegex = new Regex(
            @"语音|語音|通话|通話|\bVoice\b|\bLive\b|\bSpeak\b",
            DefaultRegexOptions,
            RegexTimeout);

        private static readonly Regex ExcludeRegex = new Regex(
            @"结束|停止|关闭|退出|记录|历史|很棒|欠佳|静音|设置|选项|偏好|反馈|赞|踩|朗读|播报|" +
            @"結束|關閉|記錄|歷史|靜音|設定|選項|回饋|朗讀|" +
            @"\bEnd\b|\bStop\b|\bClose\b|\bExit\b|\bMute\b|\bMuted\b|\bUnmute\b|" +
            @"\bTranscript\b|\bHistory\b|\bFeedback\b|\bSettings?\b|\bPreferences?\b|\bOptions?\b|" +
            @"\bGo\s+Live\b|\bLive\s+Share\b|\bLive\s+Preview\b|\bLive\s+Server\b|\bLive\s+Reload\b|" +
            @"\bRead\s+Aloud\b|\bSpeak\s+Selection\b|\bText\s+to\s+Speech\b",
            DefaultRegexOptions,
            RegexTimeout);

        private static readonly Regex PreferredStartRegex = new Regex(
            @"^(开始|开启|启动|进入|打开|開始|開啟|啟動|進入|打開)?\s*(语音|語音)(模式|对话|對話|通话|通話)?$|" +
            @"^(Start|Enter|Open|Launch|Toggle)?\s*Voice(\s*(mode|chat|call))?$",
            DefaultRegexOptions,
            RegexTimeout);

        /// <summary>
        /// 规范化目标进程名：去除首尾空白与引号，并自动剥离末尾 .exe 后缀（忽略大小写）。
        /// </summary>
        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            string cleaned = name.Trim();
            if (cleaned.Length >= 2 && cleaned[0] == '"' && cleaned[cleaned.Length - 1] == '"')
            {
                cleaned = cleaned.Substring(1, cleaned.Length - 2).Trim();
            }

            if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(0, cleaned.Length - 4).Trim();
            }

            return cleaned;
        }

        /// <summary>
        /// 使用 200ms 防 ReDoS 超时编译自定义按钮正则。
        /// </summary>
        public static Regex CreateCustomRegex(string pattern, out string error)
        {
            Regex regex;
            TryCreateCustomRegex(pattern, out regex, out error);
            return regex;
        }

        public static bool TryCreateCustomRegex(string pattern, out Regex regex, out string error)
        {
            regex = null;
            error = null;

            if (string.IsNullOrWhiteSpace(pattern))
            {
                return true;
            }

            try
            {
                regex = new Regex(pattern, RegexOptions.IgnoreCase, RegexTimeout);
                return true;
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string SelectBestDisplayLabel(string name, string helpText, string automationId)
        {
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
            if (!string.IsNullOrWhiteSpace(helpText)) return helpText.Trim();
            if (!string.IsNullOrWhiteSpace(automationId)) return automationId.Trim();
            return "";
        }

        public static bool IsEndVoiceButton(string name, string helpText, string automationId)
        {
            string normId = NormalizeIdentifierForMatching(automationId);
            return SafeIsMatch(EndVoiceRegex, name)
                || SafeIsMatch(EndVoiceRegex, helpText)
                || SafeIsMatch(EndVoiceRegex, automationId)
                || SafeIsMatch(EndVoiceRegex, normId);
        }

        public static bool IsUnmuteButton(string name, string helpText, string automationId)
        {
            string normId = NormalizeIdentifierForMatching(automationId);
            return SafeIsMatch(UnmuteRegex, name)
                || SafeIsMatch(UnmuteRegex, helpText)
                || SafeIsMatch(UnmuteRegex, automationId)
                || SafeIsMatch(UnmuteRegex, normId);
        }

        public static bool IsExcluded(string name, string helpText, string automationId)
        {
            string normId = NormalizeIdentifierForMatching(automationId);
            return SafeIsMatch(ExcludeRegex, name)
                || SafeIsMatch(ExcludeRegex, helpText)
                || SafeIsMatch(ExcludeRegex, automationId)
                || SafeIsMatch(ExcludeRegex, normId);
        }

        public static int MatchStartPriority(string name, string helpText, string automationId, Regex customStartRegex)
        {
            VoiceButtonEvaluation eval = Evaluate(name, helpText, automationId, customStartRegex);
            return eval.IsStartCandidate ? eval.StartPriority : 0;
        }

        /// <summary>
        /// 综合检查 Name、HelpText 与 AutomationId，返回按钮角色与启动候选优先级。
        /// </summary>
        public static VoiceButtonEvaluation Evaluate(string name, string helpText, string automationId, Regex customStartRegex)
        {
            VoiceButtonEvaluation eval = new VoiceButtonEvaluation();
            eval.Role = VoiceButtonRole.None;
            eval.DisplayLabel = SelectBestDisplayLabel(name, helpText, automationId);

            if (string.IsNullOrEmpty(eval.DisplayLabel))
            {
                return eval;
            }

            string cleanName = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
            string cleanHelp = string.IsNullOrWhiteSpace(helpText) ? "" : helpText.Trim();
            string cleanId = string.IsNullOrWhiteSpace(automationId) ? "" : automationId.Trim();
            string normId = NormalizeIdentifierForMatching(cleanId);

            bool isEnd = SafeIsMatch(EndVoiceRegex, cleanName)
                || SafeIsMatch(EndVoiceRegex, cleanHelp)
                || SafeIsMatch(EndVoiceRegex, cleanId)
                || SafeIsMatch(EndVoiceRegex, normId);

            bool isUnmute = SafeIsMatch(UnmuteRegex, cleanName)
                || SafeIsMatch(UnmuteRegex, cleanHelp)
                || SafeIsMatch(UnmuteRegex, cleanId)
                || SafeIsMatch(UnmuteRegex, normId);

            eval.IsEndVoice = isEnd;
            eval.IsUnmute = isUnmute;

            if (isEnd)
            {
                eval.Role = VoiceButtonRole.EndVoice;
                return eval;
            }

            if (isUnmute)
            {
                eval.Role = VoiceButtonRole.Unmute;
                return eval;
            }

            // 无论默认规则还是自定义正则，均必须经过排除保护，防止误关语音或误点设置/插件按钮
            bool isExcluded = SafeIsMatch(ExcludeRegex, cleanName)
                || SafeIsMatch(ExcludeRegex, cleanHelp)
                || SafeIsMatch(ExcludeRegex, cleanId)
                || SafeIsMatch(ExcludeRegex, normId);

            if (isExcluded)
            {
                return eval;
            }

            int bestPriority = 0;
            if (customStartRegex != null)
            {
                bestPriority = Math.Max(bestPriority, ScoreCustomMatch(customStartRegex, cleanName, 90));
                bestPriority = Math.Max(bestPriority, ScoreCustomMatch(customStartRegex, cleanHelp, 70));
                bestPriority = Math.Max(bestPriority, ScoreCustomMatch(customStartRegex, cleanId, 50));
                if (bestPriority == 0 && !string.Equals(normId, cleanId, StringComparison.Ordinal))
                {
                    bestPriority = Math.Max(bestPriority, ScoreCustomMatch(customStartRegex, normId, 45));
                }
            }
            else
            {
                bestPriority = Math.Max(bestPriority, ScoreDefaultMatch(cleanName, 20));
                bestPriority = Math.Max(bestPriority, ScoreDefaultMatch(cleanHelp, 10));
                bestPriority = Math.Max(bestPriority, ScoreDefaultMatch(normId, 0));
                if (bestPriority == 0 && !string.Equals(cleanId, normId, StringComparison.Ordinal))
                {
                    bestPriority = Math.Max(bestPriority, ScoreDefaultMatch(cleanId, 0));
                }
            }

            if (bestPriority > 0)
            {
                eval.IsStartCandidate = true;
                eval.StartPriority = bestPriority;
                eval.Role = VoiceButtonRole.Start;
            }

            return eval;
        }

        private static int ScoreCustomMatch(Regex customRegex, string text, int baseScore)
        {
            if (string.IsNullOrEmpty(text)) return 0;

            Match m = SafeMatch(customRegex, text);
            if (m == null) return 0;

            int score = baseScore;
            if (m.Length == text.Length)
            {
                score += 10;
            }
            if (SafeIsMatch(PreferredStartRegex, text))
            {
                score += 15;
            }
            return score;
        }

        private static int ScoreDefaultMatch(string text, int fieldBonus)
        {
            if (string.IsNullOrEmpty(text)) return 0;

            if (SafeIsMatch(PreferredStartRegex, text))
            {
                return 80 + fieldBonus;
            }
            if (SafeIsMatch(StrongStartRegex, text))
            {
                return 40 + fieldBonus;
            }
            if (SafeIsMatch(StartCandidateRegex, text))
            {
                return 10 + fieldBonus;
            }
            return 0;
        }

        private static string NormalizeIdentifierForMatching(string automationId)
        {
            if (string.IsNullOrWhiteSpace(automationId))
            {
                return "";
            }

            StringBuilder sb = new StringBuilder(automationId.Length + 8);
            char prev = '\0';
            for (int i = 0; i < automationId.Length; i++)
            {
                char ch = automationId[i];
                if (ch == '_' || ch == '-' || ch == '.' || ch == '/' || ch == ':')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    {
                        sb.Append(' ');
                    }
                    prev = ' ';
                    continue;
                }

                if (char.IsUpper(ch) && (char.IsLower(prev) || char.IsDigit(prev)))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    {
                        sb.Append(' ');
                    }
                }

                sb.Append(ch);
                prev = ch;
            }

            return sb.ToString().Trim();
        }

        private static bool SafeIsMatch(Regex regex, string input)
        {
            if (regex == null || string.IsNullOrEmpty(input))
            {
                return false;
            }
            try
            {
                return regex.IsMatch(input);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        private static Match SafeMatch(Regex regex, string input)
        {
            if (regex == null || string.IsNullOrEmpty(input))
            {
                return null;
            }
            try
            {
                Match m = regex.Match(input);
                return (m != null && m.Success) ? m : null;
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }
    }
}
