using System;
using System.Globalization;

namespace FolaWake
{
    public static class I18n
    {
        public static bool IsChinese { get; private set; }

        static I18n()
        {
            Apply("auto");
        }

        public static void Apply(string uiLanguage)
        {
            if (string.Equals(uiLanguage, "en", StringComparison.OrdinalIgnoreCase))
            {
                IsChinese = false;
                return;
            }
            if (string.Equals(uiLanguage, "zh", StringComparison.OrdinalIgnoreCase))
            {
                IsChinese = true;
                return;
            }
            IsChinese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);
        }

        public static string T(string zh, string en)
        {
            return IsChinese ? zh : en;
        }
    }
}
