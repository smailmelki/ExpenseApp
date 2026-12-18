using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApp.Tests;

public class MigrationSafetyTests : IDisposable
{
    private readonly string _tempDir;

    public MigrationSafetyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppMigrationSafety_{Guid.NewGuid():N}");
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

    private const string LegacySchema =
        """
        CREATE TABLE "TreeItem" (
            "id" INTEGER NOT NULL CONSTRAINT "PK_TreeItem" PRIMARY KEY AUTOINCREMENT,
            "Title" TEXT NOT NULL,
            "color" TEXT NULL,
            "iconPath" TEXT NULL
        );
        CREATE TABLE "DetailItem" (
            "id" INTEGER NOT NULL CONSTRAINT "PK_DetailItem" PRIMARY KEY AUTOINCREMENT,
            "ParentID" INTEGER NOT NULL,
            "Date" TEXT NULL,
            "Amount" REAL NOT NULL,
            "Note" TEXT NULL,
            CONSTRAINT "FK_DetailItem_TreeItem_ParentID" FOREIGN KEY ("ParentID") REFERENCES "TreeItem" ("id") ON DELETE CASCADE
        );
        CREATE TABLE "__EFMigrationsHistory" (
            "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
            "ProductVersion" TEXT NOT NULL
        );
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261215000001_InitialCreate', '10.0.16');
        INSERT INTO "TreeItem" ("id", "Title", "color", "iconPath") VALUES (1, 'طعام', '#00FFFF', NULL);
        """;

    private static void Execute(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long TableCount(string dbPath, string tableName)
        => Scalar(dbPath, $"SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = '{tableName}';");

    [Fact]
    public void RebuildMigration_FailingMidway_RollsBackCompletely()
    {
        string dbPath = Path.Combine(_tempDir, "midway_failure.db");
        Execute(dbPath, LegacySchema + """
            INSERT INTO "DetailItem" ("ParentID", "Date", "Amount", "Note") VALUES
                (1, '2026-12-01 10:00:00', 10, 'a'),
                (1, NULL, 20, 'poisoned row: Date is NOT NULL in the rebuilt table');
            """);

        using (var db = new DBContext(dbPath))
        {
            // الصف ذو Date = NULL يُفشل خطوة INSERT بعد أن نُفِّذت CREATE TABLE ef_temp_DetailItem.
            Assert.ThrowsAny<Exception>(() => db.Database.Migrate());
        }
        SqliteConnection.ClearAllPools();

        // بدون معاملة كان يبقى جدول ef_temp_DetailItem؛ الآن يجب أن يتراجع كل شيء.
        Assert.Equal(0, TableCount(dbPath, "ef_temp_DetailItem"));
        Assert.Equal(1, TableCount(dbPath, "DetailItem"));
        Assert.Equal(2, Scalar(dbPath, "SELECT COUNT(1) FROM \"DetailItem\";"));
        Assert.Equal(1, Scalar(dbPath, "SELECT COUNT(1) FROM \"__EFMigrationsHistory\";"));
    }

    [Fact]
    public void Initialize_ClearsAbandonedMigrationLock_InsteadOfHanging()
    {
        string dbPath = Path.Combine(_tempDir, "abandoned_lock.db");
        DatabaseInitializer.Initialize(dbPath);
        SqliteConnection.ClearAllPools();

        // محاكاة قفل متروك بعد قتل التطبيق أثناء الترحيل
        Execute(dbPath,
            """
            CREATE TABLE IF NOT EXISTS "__EFMigrationsLock" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK___EFMigrationsLock" PRIMARY KEY,
                "Timestamp" TEXT NOT NULL
            );
            INSERT OR REPLACE INTO "__EFMigrationsLock" ("Id", "Timestamp") VALUES (1, '2026-01-01 00:00:00');
            """);

        var run = Task.Run(() => DatabaseInitializer.Initialize(dbPath));

        Assert.True(run.Wait(TimeSpan.FromSeconds(30)), "Initialize علق على قفل الترحيل المتروك.");
        Assert.Null(run.Exception);
    }

    [Fact]
    public void Initialize_RestoresGoodBackup_WhenPreviousMigrationWasInterrupted()
    {
        string dbPath = Path.Combine(_tempDir, "interrupted.db");
        string backupPath = dbPath + ".pre_migration.bak";

        Execute(dbPath, LegacySchema + """
            INSERT INTO "DetailItem" ("ParentID", "Date", "Amount", "Note") VALUES
                (1, '2026-12-01 10:00:00', 10.5, 'a'),
                (1, '2026-12-01 11:00:00', 20, 'b');
            """);
        SqliteConnection.ClearAllPools();

        // النسخة السليمة التي أخذها التشغيل السابق قبل الترحيل
        File.Copy(dbPath, backupPath);

        // حالة القاعدة بعد انقطاع الترحيل القديم (غير الذري) بين DROP و RENAME:
        // جدول DetailItem اختفى وبقي الجدول المؤقت
        Execute(dbPath, "ALTER TABLE \"DetailItem\" RENAME TO \"ef_temp_DetailItem\";");
        SqliteConnection.ClearAllPools();

        DatabaseInitializer.Initialize(dbPath);
        SqliteConnection.ClearAllPools();

        Assert.Equal(0, TableCount(dbPath, "ef_temp_DetailItem"));
        using var db = new DBContext(dbPath);
        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.Equal(2, db.DetailItems.Count());
        Assert.Equal(30.5m, db.DetailItems.AsEnumerable().Sum(d => d.Amount));
    }
}
