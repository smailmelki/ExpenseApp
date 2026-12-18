using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApp.Tests;

public class ExpenseNoteTests : IDisposable
{
    private readonly string _tempDir;

    public ExpenseNoteTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppNoteTests_{Guid.NewGuid():N}");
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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplyExpenseChanges_StoresNullWhenNoteIsEmpty(string? note)
    {
        var item = new DetailItem();

        ExpenseEditorLogic.ApplyExpenseChanges(item, parentId: 1, amount: 10m, note: note, isEditMode: false);

        Assert.Null(item.Note);
    }

    [Fact]
    public void ApplyExpenseChanges_TrimsProvidedNote()
    {
        var item = new DetailItem();

        ExpenseEditorLogic.ApplyExpenseChanges(item, parentId: 1, amount: 10m, note: "  غداء  ", isEditMode: false);

        Assert.Equal("غداء", item.Note);
    }

    [Fact]
    public void Migration_ClearsLegacyDefaultNotes_AndKeepsRealNotes()
    {
        string dbPath = Path.Combine(_tempDir, "legacy_notes.db");

        // قاعدة قديمة تحاكي ما كانت تحفظه الإصدارات السابقة من نص افتراضي داخل Note
        using (var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadWriteCreate"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                CREATE TABLE "TreeItem" (
                    "id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                    "Title" TEXT NOT NULL,
                    "color" TEXT NULL,
                    "iconPath" TEXT NULL
                );
                CREATE TABLE "DetailItem" (
                    "id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                    "ParentID" INTEGER NOT NULL,
                    "Date" TEXT NOT NULL,
                    "Amount" REAL NOT NULL,
                    "Note" TEXT NULL,
                    FOREIGN KEY ("ParentID") REFERENCES "TreeItem" ("id") ON DELETE CASCADE
                );
                INSERT INTO "TreeItem" ("id", "Title", "color", "iconPath") VALUES (1, 'طعام', '#00FFFF', NULL);
                INSERT INTO "DetailItem" ("id", "ParentID", "Date", "Amount", "Note") VALUES
                    (1, 1, '2026-12-01 10:00:00', 10, 'بدون تفاصيل'),
                    (2, 1, '2026-12-01 11:00:00', 20, 'No details'),
                    (3, 1, '2026-12-01 12:00:00', 30, '  no DETAILS  '),
                    (4, 1, '2026-12-01 13:00:00', 40, 'غداء'),
                    (5, 1, '2026-12-01 14:00:00', 50, ''),
                    (6, 1, '2026-12-01 15:00:00', 60, NULL),
                    (7, 1, '2026-12-01 16:00:00', 70, 'No details about the trip');
                """;
            cmd.ExecuteNonQuery();
        }

        DatabaseInitializer.Initialize(dbPath);

        using var db = new DBContext(dbPath);
        Assert.Empty(db.Database.GetPendingMigrations());

        var notes = db.DetailItems.OrderBy(d => d.ID).ToDictionary(d => d.ID, d => d.Note);
        Assert.Null(notes[1]);
        Assert.Null(notes[2]);
        Assert.Null(notes[3]);
        Assert.Equal("غداء", notes[4]);
        Assert.Null(notes[5]);
        Assert.Null(notes[6]);
        Assert.Equal("No details about the trip", notes[7]);
    }
}
