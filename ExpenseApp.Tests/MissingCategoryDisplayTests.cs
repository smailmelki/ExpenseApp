using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExpenseApp.Tests;

public class MissingCategoryDisplayTests : IDisposable
{
    private readonly string _tempDir;

    public MissingCategoryDisplayTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppMissingCatTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void GetDayExpenses_ShowsExpenseWithMissingCategory_PreservesNormalExpensesAndParentId()
    {
        string dbPath = Path.Combine(_tempDir, "missing_category.db");
        DatabaseInitializer.Initialize(dbPath);

        var today = new DateTime(2026, 12, 20);
        var normalTime = today.AddHours(9);
        var orphanTime = today.AddHours(14);
        const string fallbackTitle = "تصنيف غير معروف";

        using (var db = new DBContext(dbPath))
        {
            db.DetailItems.Add(new DetailItem
            {
                ParentID = 1,
                Date = normalTime,
                Amount = 45.25m,
                Note = "غداء"
            });
            db.SaveChanges();
        }

        // محاكاة صف قديم يشير إلى تصنيف محذوف/غير موجود (ParentID = 999)
        SqliteConnection.ClearAllPools();
        using (var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite;Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                $"""
                PRAGMA foreign_keys = OFF;
                INSERT INTO "DetailItem" ("ParentID", "Date", "Amount", "Note")
                VALUES (999, '{orphanTime:yyyy-MM-dd HH:mm:ss}', '19.75', 'مصروف قديم');
                PRAGMA foreign_keys = ON;
                """;
            cmd.ExecuteNonQuery();
        }

        using (var db = new DBContext(dbPath))
        {
            var rows = ExpenseSummaryLogic.GetDayExpenses(db, today, fallbackTitle);

            Assert.Equal(2, rows.Count);
            // الترتيب التنازلي حسب التاريخ محفوظ
            Assert.Equal(999, rows[0].ParentID);
            Assert.Equal(fallbackTitle, rows[0].CategoryTitle);
            Assert.Equal(19.75m, rows[0].Amount);
            Assert.Equal("مصروف قديم", rows[0].Note);

            Assert.Equal(1, rows[1].ParentID);
            Assert.Equal("طعام", rows[1].CategoryTitle);
            Assert.Equal(45.25m, rows[1].Amount);
            Assert.Equal("غداء", rows[1].Note);

            // مجموع اليوم يطابق ExpenseSummaryLogic.GetDayTotal ويشمل المصروف اليتيم
            decimal listTotal = rows.Sum(r => r.Amount);
            decimal dbTotal = ExpenseSummaryLogic.GetDayTotal(db, today);
            Assert.Equal(65.00m, listTotal);
            Assert.Equal(dbTotal, listTotal);

            // التحقق من عدم تعديل ParentID تلقائياً في قاعدة البيانات
            var storedOrphan = db.DetailItems.Single(d => d.Note == "مصروف قديم");
            Assert.Equal(999, storedOrphan.ParentID);
        }
    }

    [Fact]
    public void GetDayExpenses_UsesFallbackWhenCategoryTitleIsWhitespace()
    {
        string dbPath = Path.Combine(_tempDir, "blank_category.db");
        DatabaseInitializer.Initialize(dbPath);

        var today = new DateTime(2026, 12, 20);
        using (var db = new DBContext(dbPath))
        {
            db.TreeItems.Add(new TreeItem { ID = 50, Title = "   ", color = "#808080" });
            db.DetailItems.Add(new DetailItem { ParentID = 50, Date = today.AddHours(10), Amount = 12.00m, Note = null });
            db.SaveChanges();
        }

        using (var db = new DBContext(dbPath))
        {
            var rows = ExpenseSummaryLogic.GetDayExpenses(db, today, "Unknown category");
            var row = Assert.Single(rows);
            Assert.Equal("Unknown category", row.CategoryTitle);
            Assert.Equal(50, row.ParentID);
        }
    }
}
