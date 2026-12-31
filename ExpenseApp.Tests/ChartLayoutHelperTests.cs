using ExpenseApp.Classes;
using Xunit;

namespace ExpenseApp.Tests;

public class ChartLayoutHelperTests
{
    [Theory]
    [InlineData(320f, 4, 56f, 320f)]
    [InlineData(320f, 12, 48f, 576f)]
    [InlineData(300f, 0, 56f, 300f)]
    [InlineData(0f, 5, 56f, 280f)]
    public void CalculateChartWidth_ExpandsOnlyWhenBarsExceedViewport(
        float availableWidth,
        int count,
        float minSlotWidth,
        float expected)
    {
        Assert.Equal(expected, ChartLayoutHelper.CalculateChartWidth(availableWidth, count, minSlotWidth));
    }

    [Theory]
    [InlineData(320f, 4, 50f)]
    [InlineData(120f, 4, 30f)]
    [InlineData(200f, 4, 50f)]
    [InlineData(320f, 0, 0f)]
    public void CalculateSlotWidth_RespectsMaxWidthAndBounds(float width, int count, float expected)
    {
        Assert.Equal(expected, ChartLayoutHelper.CalculateSlotWidth(width, count));
    }

    [Fact]
    public void CalculateBarCenterX_PlacesHighestBarOnRightInRtl_WithoutMirroringCanvas()
    {
        const float width = 320f;
        const int count = 4; // slot = 50, margin = 60

        float firstRtl = ChartLayoutHelper.CalculateBarCenterX(width, count, 0, isRightToLeft: true);
        float secondRtl = ChartLayoutHelper.CalculateBarCenterX(width, count, 1, isRightToLeft: true);
        float thirdRtl = ChartLayoutHelper.CalculateBarCenterX(width, count, 2, isRightToLeft: true);
        float fourthRtl = ChartLayoutHelper.CalculateBarCenterX(width, count, 3, isRightToLeft: true);

        Assert.Equal(235f, firstRtl);
        Assert.Equal(185f, secondRtl);
        Assert.Equal(135f, thirdRtl);
        Assert.Equal(85f, fourthRtl);
    }

    [Fact]
    public void CalculateBarCenterX_PlacesFirstBarOnLeftInLtr_AndMatchesMirroredSlots()
    {
        const float width = 320f;
        const int count = 4; // slot = 50, margin = 60

        float firstLtr = ChartLayoutHelper.CalculateBarCenterX(width, count, 0, isRightToLeft: false);
        float lastLtr = ChartLayoutHelper.CalculateBarCenterX(width, count, 3, isRightToLeft: false);

        Assert.Equal(85f, firstLtr);
        Assert.Equal(235f, lastLtr);
        Assert.Equal(firstLtr, ChartLayoutHelper.CalculateBarCenterX(width, count, 3, isRightToLeft: true));
        Assert.Equal(lastLtr, ChartLayoutHelper.CalculateBarCenterX(width, count, 0, isRightToLeft: true));
    }

    [Theory]
    [InlineData("رفاهية", "رفاهية")]
    [InlineData("صحة", "صحة")]
    [InlineData("طعام", "طعام")]
    [InlineData("مواصلات", "مواصلات")]
    [InlineData("Food", "Food")]
    [InlineData("2026", "2026")]
    [InlineData("طعام 2026", "طعام 2026")]
    [InlineData("Bills & Tax (15%)", "Bills & Tax (15%)")]
    [InlineData(null, "")]
    public void PrepareLabel_PreservesArabicEnglishNumbersAndMixedTextUntouched(string? input, string expected)
    {
        Assert.Equal(expected, ChartLayoutHelper.PrepareLabel(input));
    }
}
