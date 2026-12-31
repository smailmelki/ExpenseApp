using ExpenseApp.Resources.languag;
using System.Globalization;
using System.Linq;

namespace ExpenseApp.Classes
{
    public class CultureManeger
    {
        // قائمة العملات مع رموزها
        public List<Currency> currencies = new List<Currency>
        {
            new Currency { Name = AppResource.Cur_DZD, Symbol = AppResource.Sym_DZD, Culture = "ar-DZ" },
            new Currency { Name = AppResource.Cur_SAR, Symbol = "﷼", Culture = "ar-SA" },
            new Currency { Name = AppResource.Cur_USD, Symbol = "$", Culture = "en-US" },
            new Currency { Name = AppResource.Cur_euro, Symbol = "€", Culture = "fr-FR" },
            new Currency { Name = AppResource.Cur_GBP, Symbol = "£", Culture = "en-GB" },
            new Currency { Name = AppResource.Cur_JPY, Symbol = "¥", Culture = "ja-JP" }
        };

        /// <summary>
        /// تغيير لغة التطبيق وتحديث ثقافة الخيوط وإعادة إنشاء الصفحة.
        /// </summary>
        public static void ChangeLanguage(string languageCode)
        {
            var culture = GetCultureInfo(languageCode);

            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;

            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;

            // استخدام النافذة الحالية بدلاً من MainPage
            var window = Application.Current?.Windows.FirstOrDefault();

            if (window != null)
            {
                window.Page = new AppShell();
            }
        }

        /// <summary>
        /// ثقافة التواريخ وأسماء الشهور حسب لغة الواجهة،
        /// وبالتقويم الميلادي دائماً، دون التأثر بثقافة العملة.
        /// </summary>
        public static CultureInfo GetDateCulture()
        {
            return DateCultureHelper.Resolve(Tools.Long, Tools.MyCultureInfo);
        }

        public static CultureInfo GetCultureInfo(string culture)
        {
            CultureInfo cultureInfo = new CultureInfo(culture);

            cultureInfo.NumberFormat.CurrencySymbol =
                Preferences.Default.Get<string>("Caruncy", "دج");

            return cultureInfo;
        }
    }

    // كائن لتمثيل العملة
    public class Currency
    {
        public string? Name { get; set; }
        public string? Symbol { get; set; }
        public string? Culture { get; set; }
    }
}
