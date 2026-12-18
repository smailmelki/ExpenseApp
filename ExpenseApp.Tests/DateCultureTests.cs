using System.Globalization;
using ExpenseApp.Classes;
using Xunit;

namespace ExpenseApp.Tests;

public class DateCultureTests
{
    [Theory]
    [InlineData("ar", "ar-SA")]
    [InlineData("ar", "ar-DZ")]
    [InlineData("ar", "en-US")]
    [InlineData("en", "ar-SA")]
    [InlineData("en", "ar-DZ")]
    [InlineData("en", "fr-FR")]
    public void Resolve_AlwaysUsesGregorianCalendar(string language, string currencyCulture)
    {
        CultureInfo culture = DateCultureHelper.Resolve(language, currencyCulture);

        Assert.IsAssignableFrom<GregorianCalendar>(culture.DateTimeFormat.Calendar);
        // السنة الهجرية لهذا التاريخ هي 1448؛ يجب أن تبقى 2026 مهما كانت العملة.
        Assert.Equal("2026", new DateTime(2026, 12, 17).ToString("yyyy", culture));
    }

    [Theory]
    [InlineData("ar", "en-US", "ar")]
    [InlineData("ar", "ar-SA", "ar")]
    [InlineData("en", "ar-DZ", "en")]
    [InlineData("en", "fr-FR", "en")]
    [InlineData("en", "ja-JP", "en")]
    public void Resolve_FollowsUiLanguageNotCurrencyCulture(string language, string currencyCulture, string expectedLanguage)
    {
        CultureInfo culture = DateCultureHelper.Resolve(language, currencyCulture);

        Assert.Equal(expectedLanguage, culture.TwoLetterISOLanguageName);
    }

    [Fact]
    public void Resolve_KeepsRegionalVariantWhenCurrencyCultureHasSameLanguage()
    {
        CultureInfo culture = DateCultureHelper.Resolve("ar", "ar-DZ");

        Assert.Equal("ar-DZ", culture.Name);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("ar", null)]
    [InlineData("en", "   ")]
    public void Resolve_NeverThrowsOnMissingValues(string? language, string? currencyCulture)
    {
        CultureInfo culture = DateCultureHelper.Resolve(language, currencyCulture);

        Assert.NotNull(culture);
        Assert.IsAssignableFrom<GregorianCalendar>(culture.DateTimeFormat.Calendar);
    }
}
