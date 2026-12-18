using ExpenseApp.Classes;
using Xunit;

namespace ExpenseApp.Tests;

public class ArabicAmountParsingTests
{
    [Theory]
    [InlineData("٣٫٥", "3.5")]
    [InlineData("١٢٥٫٥٠", "125.50")]
    [InlineData("1٫5", "1.5")]
    [InlineData("٣،٥", "3.5")]
    [InlineData("۱۲٫۷۵", "12.75")]   // أرقام فارسية/أردية مع الفاصلة العربية
    [InlineData("٧٥", "75")]
    public void TryParseAmount_AcceptsArabicDecimalSeparators(string input, string expected)
    {
        Assert.True(AmountHelper.TryParseAmount(input, out decimal amount));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    [Theory]
    [InlineData("٣٬٥")]        // الفاصلة العربية للآلاف ليست فاصلة عشرية: تبقى مرفوضة
    [InlineData("١٫٢٫٣")]
    [InlineData("٠٫٠٠")]       // صفر غير مسموح للمصروف
    [InlineData("٫")]
    [InlineData("١٢٣٫٤٥٦٧٨")]  // أكثر من 4 خانات عشرية
    public void TryParseAmount_StillRejectsInvalidArabicInput(string input)
    {
        Assert.False(AmountHelper.TryParseAmount(input, out _));
    }

    [Fact]
    public void ParseBudget_AcceptsArabicDecimalSeparator()
    {
        Assert.Equal(5000.5m, AmountHelper.ParseBudget("٥٠٠٠٫٥"));
    }
}
