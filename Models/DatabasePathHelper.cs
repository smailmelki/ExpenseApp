using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace ExpenseApp.Models;

/// <summary>
/// يوفر المسار الموحد لقاعدة بيانات SQLite عبر جميع المنصات مع دعم ترحيل المسارات القديمة.
/// </summary>
public static class DatabasePathHelper
{
    public const string DatabaseFileName = "ExpenseDB.db";

    private static string? _overrideDirectory;

    /// <summary>
    /// يتيح تحديد مجلد مخصص للاختبارات الآلية فقط.
    /// </summary>
    public static void SetTestDirectory(string? directory)
    {
        _overrideDirectory = directory;
    }

    public static string GetAppDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_overrideDirectory))
            return _overrideDirectory;

#if ANDROID || IOS || MACCATALYST || WINDOWS
        try
        {
            return FileSystem.AppDataDirectory;
        }
        catch
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }
#else
        return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
#endif
    }

    public static string GetDatabasePath()
    {
        string directory = GetAppDataDirectory();
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, DatabaseFileName);
    }

    /// <summary>
    /// يتحقق من وجود قاعدة بيانات قديمة في مسار ApplicationData (الإصدارات السابقة على Android)
    /// وينقلها بأمان إلى المسار الموحد إذا لم تكن قاعدة البيانات الجديدة موجودة بعد.
    /// </summary>
    public static void MigrateLegacyDatabasePathIfNeeded()
    {
        if (!string.IsNullOrWhiteSpace(_overrideDirectory))
            return;

        string targetPath = GetDatabasePath();
        string legacyAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(legacyAppData))
            return;

        string[] legacyCandidates =
        [
            Path.Combine(legacyAppData, DatabaseFileName),
            $"{legacyAppData}\\{DatabaseFileName}"
        ];

        MigrateLegacyDatabaseIfNeeded(targetPath, legacyCandidates);
    }

    /// <summary>
    /// ينقل أول قاعدة بيانات قديمة سليمة من قائمة المرشحين إلى المسار النهائي باستخدام SQLite Backup API
    /// وملف مؤقت مع فحص السلامة وقراءة الجداول قبل النقل الذري النهائي. لا يُحذف الملف القديم مطلقاً.
    /// </summary>
    public static bool MigrateLegacyDatabaseIfNeeded(
        string targetPath,
        IEnumerable<string> legacyCandidates,
        Action? beforeFinalizeHook = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return false;

        if (HasNonEmptyFile(targetPath))
            return false;

        string? targetDir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrWhiteSpace(targetDir))
            return false;

        Directory.CreateDirectory(targetDir);
        CleanupStaleTempFiles(targetDir, Path.GetFileName(targetPath));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawCandidate in legacyCandidates)
        {
            if (string.IsNullOrWhiteSpace(rawCandidate))
                continue;

            string candidate = rawCandidate;
            if (string.Equals(candidate, targetPath, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!seen.Add(candidate))
                continue;

            if (!HasNonEmptyFile(candidate))
                continue;

            if (TryMigrateLegacyCandidate(candidate, targetPath, targetDir, beforeFinalizeHook))
                return true;
        }

        return false;
    }

    private static bool TryMigrateLegacyCandidate(
        string sourcePath,
        string targetPath,
        string targetDir,
        Action? beforeFinalizeHook)
    {
        string tempPath = Path.Combine(targetDir, $"{Path.GetFileName(targetPath)}.migration.{Guid.NewGuid():N}.tmp");

        try
        {
            SqliteConnection.ClearAllPools();

            using (var sourceConn = new SqliteConnection(BuildConnectionString(sourcePath, SqliteOpenMode.ReadOnly)))
            using (var destConn = new SqliteConnection(BuildConnectionString(tempPath, SqliteOpenMode.ReadWriteCreate)))
            {
                sourceConn.Open();
                destConn.Open();
                sourceConn.BackupDatabase(destConn);
            }

            if (!HasNonEmptyFile(tempPath))
            {
                Debug.WriteLine($"Legacy DB migration aborted: temp backup is empty for '{sourcePath}'.");
                return false;
            }

            // دمج أي صفحات WAL محتملة في الملف المؤقت ليصبح مستقلاً بالكامل
            if (!TryCheckpointAndDetachWal(tempPath))
            {
                Debug.WriteLine($"Legacy DB migration aborted: WAL checkpoint failed for '{tempPath}'.");
                return false;
            }

            // التحقق من سلامة القاعدة المؤقتة وإمكانية قراءة جداولها وبياناتها
            if (!VerifyMigratedDatabase(tempPath))
            {
                Debug.WriteLine($"Legacy DB migration aborted: integrity/table verification failed for '{sourcePath}'.");
                return false;
            }

            SqliteConnection.ClearAllPools();

            beforeFinalizeHook?.Invoke();

            // منع استبدال قاعدة بيانات سليمة أُنشئت في هذه الأثناء
            if (HasNonEmptyFile(targetPath))
                return false;

            // لا نحذف الملفات الجانبية إلا إذا كان الهدف غير موجود أو فارغاً (بقايا فشل قديم)
            TryDeleteFile(targetPath + "-wal");
            TryDeleteFile(targetPath + "-shm");

            File.Move(tempPath, targetPath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Legacy DB migration failed from '{sourcePath}' to '{targetPath}': {ex}");
            return false;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteFile(tempPath);
            TryDeleteFile(tempPath + "-wal");
            TryDeleteFile(tempPath + "-shm");
        }
    }

    private static bool TryCheckpointAndDetachWal(string dbPath)
    {
        try
        {
            using var conn = new SqliteConnection(BuildConnectionString(dbPath, SqliteOpenMode.ReadWrite));
            conn.Open();

            using (var ckptCmd = conn.CreateCommand())
            {
                ckptCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                using var reader = ckptCmd.ExecuteReader();
                if (reader.Read())
                {
                    int busy = reader.GetInt32(0);
                    int log = reader.GetInt32(1);
                    int checkpointed = reader.GetInt32(2);
                    if (busy != 0 || (log >= 0 && checkpointed < log))
                        return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"TryCheckpointAndDetachWal failed for '{dbPath}': {ex.Message}");
            return false;
        }
    }

    private static bool VerifyMigratedDatabase(string dbPath)
    {
        try
        {
            using var conn = new SqliteConnection(BuildConnectionString(dbPath, SqliteOpenMode.ReadOnly));
            conn.Open();

            using (var integrityCmd = conn.CreateCommand())
            {
                integrityCmd.CommandText = "PRAGMA integrity_check;";
                var result = integrityCmd.ExecuteScalar()?.ToString();
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            var tableNames = new List<string>();
            using (var tablesCmd = conn.CreateCommand())
            {
                tablesCmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";
                using var reader = tablesCmd.ExecuteReader();
                while (reader.Read())
                {
                    tableNames.Add(reader.GetString(0));
                }
            }

            if (tableNames.Count == 0)
                return false;

            foreach (string tableName in tableNames)
            {
                string escapedName = tableName.Replace("\"", "\"\"");
                using var countCmd = conn.CreateCommand();
                countCmd.CommandText = $"SELECT COUNT(1) FROM \"{escapedName}\";";
                _ = Convert.ToInt64(countCmd.ExecuteScalar());
            }

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"VerifyMigratedDatabase failed for '{dbPath}': {ex.Message}");
            return false;
        }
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

    private static bool HasNonEmptyFile(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static void CleanupStaleTempFiles(string directory, string baseFileName)
    {
        try
        {
            string pattern = $"{baseFileName}.migration.*.tmp*";
            foreach (string file in Directory.EnumerateFiles(directory, pattern))
            {
                TryDeleteFile(file);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CleanupStaleTempFiles failed in '{directory}': {ex.Message}");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"TryDeleteFile failed for '{path}': {ex.Message}");
        }
    }
}
