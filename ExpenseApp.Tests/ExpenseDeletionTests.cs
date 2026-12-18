using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApp.Tests;

public class ExpenseDeletionTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 17, 10, 30, 0);
    private readonly string _tempDir;

    public ExpenseDeletionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppDeleteTests_{Guid.NewGuid():N}");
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

    private string CreateDb(string name)
    {
        string dbPath = Path.Combine(_tempDir, name);
        DatabaseInitializer.Initialize(dbPath);
        return dbPath;
    }

    private static int AddExpense(DBContext db, decimal amount, string? note, int parentId = 1)
    {
        var item = new DetailItem { ParentID = parentId, Date = Day, Amount = amount, Note = note };
        db.DetailItems.Add(item);
        db.SaveChanges();
        return item.ID;
    }

    [Fact]
    public void Delete_RemovesExpenseImmediately_AndReturnsSnapshot()
    {
        string dbPath = CreateDb("delete_snapshot.db");

        using var db = new DBContext(dbPath);
        int firstId = AddExpense(db, 100.25m, "A");
        AddExpense(db, 49.75m, "B");

        DetailItem? snapshot = ExpenseDeletionLogic.Delete(db, firstId);

        Assert.NotNull(snapshot);
        Assert.Equal(1, snapshot!.ParentID);
        Assert.Equal(Day, snapshot.Date);
        Assert.Equal(100.25m, snapshot.Amount);
        Assert.Equal("A", snapshot.Note);

        Assert.Null(db.DetailItems.Find(firstId));
        Assert.Equal(49.75m, ExpenseSummaryLogic.GetDayTotal(db, Day));
    }

    [Fact]
    public void Delete_ReturnsNullWhenExpenseDoesNotExist()
    {
        string dbPath = CreateDb("delete_missing.db");

        using var db = new DBContext(dbPath);

        Assert.Null(ExpenseDeletionLogic.Delete(db, 9999));
    }

    [Fact]
    public void Restore_ReinsertsSameData_WithoutDuplicates_AndTotalsReturn()
    {
        string dbPath = CreateDb("restore_ok.db");

        using var db = new DBContext(dbPath);
        int id = AddExpense(db, 100.25m, "A");
        AddExpense(db, 49.75m, null);

        var snapshot = ExpenseDeletionLogic.Delete(db, id)!;
        Assert.Equal(49.75m, ExpenseSummaryLogic.GetDayTotal(db, Day));

        var restored = ExpenseDeletionLogic.Restore(db, snapshot);

        Assert.True(restored.ID > 0);
        Assert.Equal(2, db.DetailItems.Count());
        Assert.Equal(150.00m, ExpenseSummaryLogic.GetDayTotal(db, Day));

        var reloaded = db.DetailItems.AsNoTracking().Single(d => d.ID == restored.ID);
        Assert.Equal(Day, reloaded.Date);
        Assert.Equal(100.25m, reloaded.Amount);
        Assert.Equal("A", reloaded.Note);
        Assert.Equal(1, reloaded.ParentID);
    }

    [Fact]
    public void Restore_Fails_WhenCategoryWasDeletedMeanwhile()
    {
        string dbPath = CreateDb("restore_missing_category.db");

        using var db = new DBContext(dbPath);
        int id = AddExpense(db, 20m, "x", parentId: 5);
        var snapshot = ExpenseDeletionLogic.Delete(db, id)!;

        // بعد حذف المصروف الوحيد يصبح حذف التصنيف مسموحاً؛ التراجع بعدها يجب أن يفشل بوضوح لا أن يُنشئ بيانات يتيمة.
        Assert.True(CategoryLogic.TryDeleteCategory(db, 5).Success);

        Assert.ThrowsAny<DbUpdateException>(() => ExpenseDeletionLogic.Restore(db, snapshot));
    }
}
