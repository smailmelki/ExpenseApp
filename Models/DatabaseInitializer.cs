using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Models;

/// <summary>
/// يدير تهيئة قاعدة البيانات وتنفيذ EF Core Migrations بأمان مع دعم ترقية قواعد البيانات القديمة.
/// </summary>
public static class DatabaseInitializer
{
    public const string InitialMigrationId = "20261215000001_InitialCreate";
    public const string LatestSchemaVersion = "20261217000004_ClearDefaultNoDetailsNotes";
    private const string ProductVersion = "10.0.16";

    public static void Initialize(string? customDatabasePath = null)
    {
        if (string.IsNullOrWhiteSpace(customDatabasePath))
        {
            DatabasePathHelper.MigrateLegacyDatabasePathIfNeeded();
        }

        string dbPath = string.IsNullOrWhiteSpace(customDatabasePath)
            ? DatabasePathHelper.GetDatabasePath()
            : customDatabasePath;

        string? preMigrationBackup = null;

        try
        {
            bool dbExisted = File.Exists(dbPath) && new FileInfo(dbPath).Length > 0;

            using var db = string.IsNullOrWhiteSpace(customDatabasePath)
                ? new DBContext()
                : new DBContext(customDatabasePath);

            if (dbExisted)
            {
                ClearAbandonedMigrationLock(dbPath);
                BaselineLegacyEnsureCreatedIfNeeded(dbPath);

                var pending = db.Database.GetPendingMigrations().ToList();
                if (pending.Count > 0)
                {
                    preMigrationBackup = dbPath + ".pre_migration.bak";
                    PrepareMigrationBackup(dbPath, preMigrationBackup);
                }
            }

            db.Database.Migrate();

            if (!string.IsNullOrEmpty(preMigrationBackup) && File.Exists(preMigrationBackup))
            {
                SqliteConnection.ClearAllPools();
                File.Delete(preMigrationBackup);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Database migration failed: {ex}");

            // استعادة النسخة الاحتياطية التلقائية عند فشل الترحيل لمنع تلف قاعدة البيانات
            if (!string.IsNullOrEmpty(preMigrationBackup) && File.Exists(preMigrationBackup))
            {
                try
                {
                    RestoreDatabaseFromBackup(preMigrationBackup, dbPath);
                }
                catch (Exception restoreEx)
                {
                    Debug.WriteLine($"Failed to restore pre-migration backup: {restoreEx}");
                }
            }

            throw;
        }
    }

    public static string GetCurrentSchemaVersion(DBContext db)
    {
        try
        {
            var applied = db.Database.GetAppliedMigrations().ToList();
            return applied.LastOrDefault() ?? "0";
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>
    /// EF Core 9+ يحجز جدول __EFMigrationsLock أثناء الترحيل. إذا قُتل التطبيق في تلك اللحظة يبقى القفل
    /// ويعلق كل ترحيل لاحق للأبد. التطبيق يعمل بعملية واحدة، فأي قفل موجود عند الإقلاع هو قفل متروك.
    /// </summary>
    private static void ClearAbandonedMigrationLock(string dbPath)
    {
        try
        {
            using var conn = new SqliteConnection(BuildConnectionString(dbPath, SqliteOpenMode.ReadWrite));
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TABLE IF EXISTS \"__EFMigrationsLock\";";
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            // لا نمنع الإقلاع هنا: إن كانت القاعدة معطوبة فسيظهر الخطأ الحقيقي عند الترحيل.
            Debug.WriteLine($"Failed to clear migration lock: {ex.Message}");
        }
    }

    /// <summary>
    /// يجهّز نسخة ما قبل الترحيل. إذا وُجدت نسخة قديمة والقاعدة الحالية نصف مرحّلة (محاولة سابقة انقطعت)،
    /// نعود إلى النسخة السليمة أولاً بدل كتابة القاعدة التالفة فوقها.
    /// </summary>
    private static void PrepareMigrationBackup(string dbPath, string backupPath)
    {
        if (File.Exists(backupPath) && LooksPartiallyMigrated(dbPath))
        {
            RestoreDatabaseFromBackup(backupPath, dbPath);
        }

        CreateAtomicFileBackup(dbPath, backupPath);
    }

    /// <summary>
    /// جداول ef_temp_* هي أثر إعادة بناء جدول لم تكتمل. تعذّر قراءة القاعدة نفسه يُعامل كأنها تالفة.
    /// </summary>
    private static bool LooksPartiallyMigrated(string dbPath)
    {
        try
        {
            using var conn = new SqliteConnection(BuildConnectionString(dbPath, SqliteOpenMode.ReadOnly));
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name LIKE 'ef\_temp\_%' ESCAPE '\';""";
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not inspect database before migration: {ex.Message}");
            return true;
        }
    }

    private static void RestoreDatabaseFromBackup(string backupPath, string dbPath)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(dbPath + "-wal")) File.Delete(dbPath + "-wal");
        if (File.Exists(dbPath + "-shm")) File.Delete(dbPath + "-shm");
        CreateAtomicFileBackup(backupPath, dbPath);
    }

    private static string BuildConnectionString(string dbPath, SqliteOpenMode mode)
    {
        return new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = mode,
            Pooling = false
        }.ToString();
    }

    private static void BaselineLegacyEnsureCreatedIfNeeded(string dbPath)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite");
        conn.Open();

        bool hasTreeItem = TableExists(conn, "TreeItem");
        bool hasDetailItem = TableExists(conn, "DetailItem");
        bool hasMigrationsHistory = TableExists(conn, "__EFMigrationsHistory");

        if (hasTreeItem && hasDetailItem && !hasMigrationsHistory)
        {
            using var tx = conn.BeginTransaction();
            using (var createCmd = conn.CreateCommand())
            {
                createCmd.Transaction = tx;
                createCmd.CommandText =
                    """
                    CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                        "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                        "ProductVersion" TEXT NOT NULL
                    );
                    """;
                createCmd.ExecuteNonQuery();
            }

            using (var insertCmd = conn.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText =
                    """
                    INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                    VALUES ($id, $ver);
                    """;
                insertCmd.Parameters.AddWithValue("$id", InitialMigrationId);
                insertCmd.Parameters.AddWithValue("$ver", ProductVersion);
                insertCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private static bool TableExists(SqliteConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM sqlite_master WHERE type='table' AND name=$name;";
        cmd.Parameters.AddWithValue("$name", tableName);
        var count = Convert.ToInt32(cmd.ExecuteScalar());
        return count > 0;
    }

    private static void CreateAtomicFileBackup(string sourcePath, string backupPath)
    {
        SqliteConnection.ClearAllPools();
        using var sourceConn = new SqliteConnection($"Data Source={sourcePath};Mode=ReadOnly;Pooling=False");
        using var destConn = new SqliteConnection($"Data Source={backupPath};Mode=ReadWriteCreate;Pooling=False");
        sourceConn.Open();
        destConn.Open();
        sourceConn.BackupDatabase(destConn);
    }
}
