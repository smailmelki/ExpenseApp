using System.Globalization;

namespace ExpenseApp.Classes;

/// <summary>
/// يحدد ثقافة عرض التواريخ وأسماء الشهور: تتبع لغة الواجهة دائماً، وبالتقويم الميلادي دائماً.
/// ثقافة العملة (مثل ar-SA) تُستعمل لتنسيق المبالغ فقط، حتى لا تظهر تواريخ هجرية أو شهور بلغة مختلفة.
/// </summary>
public static class DateCultureHelper
{
    public static CultureInfo Resolve(string? uiLanguage, string? currencyCultureName)
    {
        string language = string.IsNullOrWhiteSpace(uiLanguage) ? "ar" : uiLanguage.Trim();

        CultureInfo baseCulture = TryCreate(language) ?? CultureInfo.InvariantCulture;

        // نستفيد من ثقافة العملة (مثل ar-DZ) فقط إذا كانت بنفس لغة الواجهة،
        // فتظهر أسماء الشهور المحلية (جانفي، فيفري...) دون أن تتغير لغة التاريخ.
        if (!string.IsNullOrWhiteSpace(currencyCultureName))
        {
            CultureInfo? regional = TryCreate(currencyCultureName.Trim());
            if (regional != null &&
                string.Equals(regional.TwoLetterISOLanguageName, baseCulture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
            {
                baseCulture = regional;
            }
        }

        return ForceGregorian(baseCulture);
    }

    private static CultureInfo? TryCreate(string name)
    {
        try
        {
            // new CultureInfo يعيد نسخة قابلة للتعديل (على عكس GetCultureInfo).
            return new CultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static CultureInfo ForceGregorian(CultureInfo culture)
    {
        if (culture.DateTimeFormat.Calendar is GregorianCalendar)
            return culture;

        try
        {
            culture.DateTimeFormat.Calendar = new GregorianCalendar();
            return culture;
        }
        catch (ArgumentOutOfRangeException)
        {
            // الثقافة لا تدعم التقويم الميلادي ضمن تقاويمها الاختيارية: نرجع للثقافة المحايدة للغة.
            return TryCreate(culture.TwoLetterISOLanguageName) ?? CultureInfo.InvariantCulture;
        }
    }
}
