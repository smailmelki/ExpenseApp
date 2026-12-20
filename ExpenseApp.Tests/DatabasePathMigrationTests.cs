using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExpenseApp.Tests;

public class DatabasePathMigrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _legacyDir;
    private readonly string _targetDir;

    public DatabasePathMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ExpenseAppPathMigTests_{Guid.NewGuid():N}");
        _legacyDir = Path.Combine(_tempDir, "legacy");
        _targetDir = Path.Combine(_tempDir, "target");
        Directory.CreateDirectory(_legacyDir);
        Directory.CreateDirectory(_targetDir);
    }

    public void Dispose()
    {
        DatabasePathHelper.SetTestDirectory(null);
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    private static void SeedLegacyDatabase(string dbPath, decimal amount, string note)
    {
        DatabaseInitializer.Initialize(dbPath);
        using var db = new DBContext(dbPath);
        db.DetailItems.Add(new DetailItem
        {
            ParentID = 1,
            Date = new DateTime(2026, 12, 10, 14, 30, 0),
            Amount = amount,
            Note = note
        });
        db.SaveChanges();
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public void MigrateLegacyDatabase_CopiesHealthyLegacyDb_AndPreservesSource()
    {
        string legacyPath = Path.Combine(_legacyDir, DatabasePathHelper.DatabaseFileName);
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        SeedLegacyDatabase(legacyPath, 150.75m, "قديم سليم");

        bool migrated = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(targetPath, [legacyPath]);

        Assert.True(migrated);
        Assert.True(File.Exists(targetPath));
        Assert.True(File.Exists(legacyPath), "Legacy database must not be deleted.");
        Assert.Empty(Directory.GetFiles(_targetDir, "*.tmp*"));

        using var db = new DBContext(targetPath);
        var items = db.DetailItems.ToList();
        Assert.Single(items);
        Assert.Equal(150.75m, items[0].Amount);
        Assert.Equal("قديم سليم", items[0].Note);
    }

    [Fact]
    public void MigrateLegacyDatabase_IncludesUncheckpointedWalTransactions()
    {
        string legacyPath = Path.Combine(_legacyDir, DatabasePathHelper.DatabaseFileName);
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        SeedLegacyDatabase(legacyPath, 50.00m, "أساسي");

        // تفعيل WAL وإبقاء قارئ نشط يمنع الدمج التلقائي أثناء كتابة معاملة جديدة
        using var readerConn = new SqliteConnection($"Data Source={legacyPath};Mode=ReadOnly;Pooling=False");
        using var writerConn = new SqliteConnection($"Data Source={legacyPath};Mode=ReadWrite;Pooling=False");

        writerConn.Open();
        using (var walCmd = writerConn.CreateCommand())
        {
            walCmd.CommandText = "PRAGMA journal_mode=WAL;";
            walCmd.ExecuteNonQuery();
        }

        readerConn.Open();
        using var readerTx = readerConn.BeginTransaction();
        using (var holdCmd = readerConn.CreateCommand())
        {
            holdCmd.Transaction = readerTx;
            holdCmd.CommandText = "SELECT COUNT(1) FROM DetailItem;";
            _ = holdCmd.ExecuteScalar();
        }

        // كتابة صف وتأكيد المعاملة داخل WAL دون دمجها في الملف الرئيسي
        using (var insertCmd = writerConn.CreateCommand())
        {
            insertCmd.CommandText =
                "INSERT INTO DetailItem (ParentID, Date, Amount, Note) VALUES (1, '2026-12-11 09:00:00', '75.25', 'WAL غير مدمج');";
            insertCmd.ExecuteNonQuery();
        }

        Assert.True(File.Exists(legacyPath + "-wal"), "WAL file should exist with committed uncheckpointed data.");

        bool migrated = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(targetPath, [legacyPath]);

        Assert.True(migrated);
        Assert.True(File.Exists(targetPath));

        using var db = new DBContext(targetPath);
        var items = db.DetailItems.OrderBy(d => d.ID).ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal(125.25m, items.Sum(d => d.Amount));
        Assert.Contains(items, d => d.Note == "WAL غير مدمج" && d.Amount == 75.25m);
    }

    [Fact]
    public void MigrateLegacyDatabase_WhenFinalizeFails_LeavesNoPartialTarget_AndCleansTemp()
    {
        string legacyPath = Path.Combine(_legacyDir, DatabasePathHelper.DatabaseFileName);
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        SeedLegacyDatabase(legacyPath, 99.99m, "بيانات مهمة");

        bool migrated = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(
            targetPath,
            [legacyPath],
            beforeFinalizeHook: () => throw new IOException("Simulated crash before final move"));

        Assert.False(migrated);
        Assert.False(File.Exists(targetPath));
        Assert.Empty(Directory.GetFiles(_targetDir, "*.tmp*"));
        Assert.True(File.Exists(legacyPath));

        // التأكد من بقاء البيانات الأصلية سليمة
        using var legacyDb = new DBContext(legacyPath);
        var item = Assert.Single(legacyDb.DetailItems.ToList());
        Assert.Equal(99.99m, item.Amount);
        Assert.Equal("بيانات مهمة", item.Note);
    }

    [Fact]
    public void MigrateLegacyDatabase_DoesNotOverwriteExistingHealthyTarget()
    {
        string legacyPath = Path.Combine(_legacyDir, DatabasePathHelper.DatabaseFileName);
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        SeedLegacyDatabase(legacyPath, 10.00m, "قديم");
        SeedLegacyDatabase(targetPath, 500.00m, "جديد موجود مسبقاً");

        bool migrated = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(targetPath, [legacyPath]);

        Assert.False(migrated);

        using var db = new DBContext(targetPath);
        var item = Assert.Single(db.DetailItems.ToList());
        Assert.Equal(500.00m, item.Amount);
        Assert.Equal("جديد موجود مسبقاً", item.Note);
    }

    [Fact]
    public void MigrateLegacyDatabase_RetriesSuccessfullyAfterPreviousFailure_AndReplacesEmptyStub()
    {
        string legacyPath = Path.Combine(_legacyDir, DatabasePathHelper.DatabaseFileName);
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        SeedLegacyDatabase(legacyPath, 240.50m, "قابل لإعادة المحاولة");

        // محاكاة ملف مؤقت متروك وملف هدف فارغ (0 بايت) من محاولة قديمة فاشلة
        string staleTemp = Path.Combine(_targetDir, $"{DatabasePathHelper.DatabaseFileName}.migration.old.tmp");
        File.WriteAllText(staleTemp, "stale");
        File.WriteAllBytes(targetPath, []);

        bool firstAttempt = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(
            targetPath,
            [legacyPath],
            beforeFinalizeHook: () => throw new IOException("Transient failure"));

        Assert.False(firstAttempt);
        Assert.False(File.Exists(staleTemp), "Stale temp files should be cleaned up.");
        Assert.Equal(0, new FileInfo(targetPath).Length);

        // إعادة المحاولة بعد زوال الخطأ
        bool secondAttempt = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(targetPath, [legacyPath]);

        Assert.True(secondAttempt);
        Assert.True(new FileInfo(targetPath).Length > 0);

        using var db = new DBContext(targetPath);
        var item = Assert.Single(db.DetailItems.ToList());
        Assert.Equal(240.50m, item.Amount);
        Assert.Equal("قابل لإعادة المحاولة", item.Note);
    }

    [Fact]
    public void MigrateLegacyDatabase_RejectsCorruptAndEmptySources_WithoutCreatingTarget()
    {
        string corruptPath = Path.Combine(_legacyDir, "corrupt.db");
        string emptyPath = Path.Combine(_legacyDir, "empty.db");
        string targetPath = Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName);

        File.WriteAllText(corruptPath, "NOT A VALID SQLITE FILE");
        File.WriteAllBytes(emptyPath, []);

        bool migrated = DatabasePathHelper.MigrateLegacyDatabaseIfNeeded(targetPath, [emptyPath, corruptPath]);

        Assert.False(migrated);
        Assert.False(File.Exists(targetPath));
        Assert.Empty(Directory.GetFiles(_targetDir, "*.tmp*"));
        Assert.True(File.Exists(corruptPath));
        Assert.True(File.Exists(emptyPath));
    }

    [Fact]
    public void MigrateLegacyDatabasePathIfNeeded_RespectsTestDirectoryOverride()
    {
        DatabasePathHelper.SetTestDirectory(_targetDir);
        DatabasePathHelper.MigrateLegacyDatabasePathIfNeeded();

        Assert.False(File.Exists(Path.Combine(_targetDir, DatabasePathHelper.DatabaseFileName)));
    }
}
