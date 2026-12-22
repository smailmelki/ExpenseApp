using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExpenseApp.Tests;

public class DateRangeSearchTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public DateRangeSearchTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppDateRangeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "search_range.db");
        DatabaseInitializer.Initialize(_dbPath);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    private void Seed(params DetailItem[] items)
    {
        using var db = new DBContext(_dbPath);
        db.DetailItems.AddRange(items);
        db.SaveChanges();
    }

    [Fact]
    public void SearchExpensesByDateRange_ReturnsItemsBetweenDates_OrderedNewestFirst()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 6, 1, 9, 0, 0), Amount = 10.25m, Note = "أول" },
            new DetailItem { ParentID = 2, Date = new DateTime(2026, 6, 10, 14, 30, 0), Amount = 25.50m, Note = "ثاني" },
            new DetailItem { ParentID = 3, Date = new DateTime(2026, 6, 15, 20, 0, 0), Amount = 40.00m, Note = "ثالث" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 6, 1),
            new DateTime(2026, 6, 15),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Equal(3, result.Count);
        Assert.Equal(75.75m, result.Total);
        Assert.Equal(["ثالث", "ثاني", "أول"], result.Items.Select(i => i.Note).ToList());
    }

    [Fact]
    public void SearchExpensesByDateRange_IncludesStartDayAndLateEndDay_ExcludesOutside()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 6, 9, 23, 59, 59), Amount = 100.00m, Note = "قبل البداية" },
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 6, 10, 0, 0, 0), Amount = 15.10m, Note = "بداية اليوم" },
            new DetailItem { ParentID = 2, Date = new DateTime(2026, 6, 12, 23, 59, 59), Amount = 20.20m, Note = "نهاية اليوم" },
            new DetailItem { ParentID = 2, Date = new DateTime(2026, 6, 12, 23, 59, 59, 999), Amount = 0.05m, Note = "آخر لحظة" },
            new DetailItem { ParentID = 3, Date = new DateTime(2026, 6, 13, 0, 0, 0), Amount = 200.00m, Note = "بعد النهاية" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 6, 10, 15, 0, 0),
            new DateTime(2026, 6, 12, 8, 0, 0),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Equal(3, result.Count);
        Assert.Equal(35.35m, result.Total);
        Assert.Equal(["آخر لحظة", "نهاية اليوم", "بداية اليوم"], result.Items.Select(i => i.Note).ToList());
    }

    [Fact]
    public void SearchExpensesByDateRange_SpansAcrossMultipleYears()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2024, 12, 31, 22, 0, 0), Amount = 50.00m, Note = "2024" },
            new DetailItem { ParentID = 2, Date = new DateTime(2025, 6, 15, 12, 0, 0), Amount = 75.50m, Note = "2025" },
            new DetailItem { ParentID = 3, Date = new DateTime(2026, 1, 2, 8, 30, 0), Amount = 24.50m, Note = "2026" },
            new DetailItem { ParentID = 4, Date = new DateTime(2024, 12, 30, 23, 59, 0), Amount = 999.00m, Note = "خارج" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2024, 12, 31),
            new DateTime(2026, 1, 31),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Equal(3, result.Count);
        Assert.Equal(150.00m, result.Total);
        Assert.Equal(["2026", "2025", "2024"], result.Items.Select(i => i.Note).ToList());
    }

    [Fact]
    public void SearchExpensesByDateRange_SingleDay_ReturnsAllExpensesOnThatDayOnly()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 3, 4, 23, 59, 59), Amount = 1.00m, Note = "الأمس" },
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 3, 5, 0, 0, 0), Amount = 10.00m, Note = "صباحاً" },
            new DetailItem { ParentID = 2, Date = new DateTime(2026, 3, 5, 12, 30, 0), Amount = 20.00m, Note = "ظهراً" },
            new DetailItem { ParentID = 3, Date = new DateTime(2026, 3, 5, 23, 59, 59), Amount = 30.00m, Note = "ليلاً" },
            new DetailItem { ParentID = 4, Date = new DateTime(2026, 3, 6, 0, 0, 0), Amount = 2.00m, Note = "الغد" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 3, 5),
            new DateTime(2026, 3, 5),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Equal(3, result.Count);
        Assert.Equal(60.00m, result.Total);
        Assert.Equal(["ليلاً", "ظهراً", "صباحاً"], result.Items.Select(i => i.Note).ToList());
    }

    [Fact]
    public void SearchExpensesByDateRange_HandlesLeapYearDate()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2024, 2, 28, 18, 0, 0), Amount = 10.00m, Note = "28" },
            new DetailItem { ParentID = 1, Date = new DateTime(2024, 2, 29, 21, 30, 0), Amount = 29.00m, Note = "29" },
            new DetailItem { ParentID = 1, Date = new DateTime(2024, 3, 1, 7, 0, 0), Amount = 30.00m, Note = "1" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2024, 2, 29),
            new DateTime(2024, 2, 29),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        var item = Assert.Single(result.Items);
        Assert.Equal("29", item.Note);
        Assert.Equal(29.00m, result.Total);
    }

    [Fact]
    public void SearchExpensesByDateRange_EmptyRange_ReturnsValidEmptyResult()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 1, 10, 12, 0, 0), Amount = 50.00m, Note = "قديم" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 5, 1),
            new DateTime(2026, 5, 31),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Empty(result.Items);
        Assert.Equal(0, result.Count);
        Assert.Equal(0m, result.Total);
    }

    [Fact]
    public void SearchExpensesByDateRange_StartAfterEnd_ReturnsInvalidResult()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 6, 10, 12, 0, 0), Amount = 50.00m, Note = "اختبار" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 6, 20),
            new DateTime(2026, 6, 10),
            "تصنيف غير معروف");

        Assert.False(result.IsValid);
        Assert.Equal("invalid_date_range", result.ErrorCode);
        Assert.Empty(result.Items);
        Assert.Equal(0, result.Count);
        Assert.Equal(0m, result.Total);
    }

    [Fact]
    public void SearchExpensesByDateRange_UsesExactDecimalPrecision()
    {
        Seed(
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 7, 1, 9, 0, 0), Amount = 0.10m, Note = "1" },
            new DetailItem { ParentID = 1, Date = new DateTime(2026, 7, 1, 10, 0, 0), Amount = 0.20m, Note = "2" },
            new DetailItem { ParentID = 2, Date = new DateTime(2026, 7, 2, 11, 0, 0), Amount = 19.9999m, Note = "3" },
            new DetailItem { ParentID = 3, Date = new DateTime(2026, 7, 3, 12, 0, 0), Amount = 80.0001m, Note = "4" }
        );

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 7, 1),
            new DateTime(2026, 7, 3),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        Assert.Equal(4, result.Count);
        Assert.Equal(100.3000m, result.Total);
    }

    [Fact]
    public void SearchExpensesByDateRange_MissingCategory_UsesFallbackTitle()
    {
        SqliteConnection.ClearAllPools();
        using (var conn = new SqliteConnection($"Data Source={_dbPath};Mode=ReadWrite;Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                PRAGMA foreign_keys = OFF;
                INSERT INTO "DetailItem" ("ParentID", "Date", "Amount", "Note")
                VALUES (999, '2026-08-15 16:45:00', '33.50', 'يتيم');
                PRAGMA foreign_keys = ON;
                """;
            cmd.ExecuteNonQuery();
        }

        using var db = new DBContext(_dbPath);
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            new DateTime(2026, 8, 1),
            new DateTime(2026, 8, 31),
            "تصنيف غير معروف");

        Assert.True(result.IsValid);
        var item = Assert.Single(result.Items);
        Assert.Equal("تصنيف غير معروف", item.CategoryTitle);
        Assert.Equal(33.50m, result.Total);
    }
}
