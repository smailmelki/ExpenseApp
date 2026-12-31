using ExpenseApp.Classes;
using ExpenseApp.Models;
using Xunit;

namespace ExpenseApp.Tests;

public class YearlySummaryChartTests
{
    [Fact]
    public void BuildYearlyCategoryTotals_GroupsDescending_AndUsesFallbackForMissingOrBlankCategory()
    {
        var categories = new Dictionary<int, TreeItem>
        {
            [1] = new() { ID = 1, Title = "طعام", color = "#FF0000" },
            [2] = new() { ID = 2, Title = "   ", color = "" }
        };

        var items = new List<DetailItem>
        {
            new() { ParentID = 1, Amount = 100.25m, Date = new DateTime(2026, 1, 5) },
            new() { ParentID = 1, Amount = 49.75m, Date = new DateTime(2026, 6, 10) },
            new() { ParentID = 2, Amount = 200.50m, Date = new DateTime(2026, 3, 12) },
            new() { ParentID = 99, Amount = 75.00m, Date = new DateTime(2026, 8, 1) },
            new() { ParentID = 3, Amount = 0m, Date = new DateTime(2026, 9, 1) }
        };

        var result = ExpenseSummaryLogic.BuildYearlyCategoryTotals(items, categories, "تصنيف غير معروف");

        Assert.Equal(3, result.Count);
        Assert.Equal(2, result[0].ParentID);
        Assert.Equal("تصنيف غير معروف", result[0].Title);
        Assert.Equal("#808080", result[0].Color);
        Assert.Equal(200.50m, result[0].Total);

        Assert.Equal(1, result[1].ParentID);
        Assert.Equal("طعام", result[1].Title);
        Assert.Equal("#FF0000", result[1].Color);
        Assert.Equal(150.00m, result[1].Total);

        Assert.Equal(99, result[2].ParentID);
        Assert.Equal("تصنيف غير معروف", result[2].Title);
        Assert.Equal("#808080", result[2].Color);
        Assert.Equal(75.00m, result[2].Total);
    }

    [Fact]
    public void BuildYearlyMonthTotals_ReturnsAll12Months_AndFiltersToRequestedYear()
    {
        var items = new List<DetailItem>
        {
            new() { ParentID = 1, Amount = 120.10m, Date = new DateTime(2026, 1, 3) },
            new() { ParentID = 2, Amount = 79.90m, Date = new DateTime(2026, 1, 20) },
            new() { ParentID = 1, Amount = 350.00m, Date = new DateTime(2026, 12, 31) },
            new() { ParentID = 1, Amount = 999.00m, Date = new DateTime(2025, 1, 15) }
        };

        var result = ExpenseSummaryLogic.BuildYearlyMonthTotals(items, 2026);

        Assert.Equal(12, result.Count);
        Assert.Equal(1, result[0].Month);
        Assert.Equal(200.00m, result[0].Total);
        Assert.Equal(0m, result[1].Total);
        Assert.Equal(12, result[11].Month);
        Assert.Equal(350.00m, result[11].Total);
        Assert.Equal(550.00m, result.Sum(m => m.Total));
    }
}
