using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Automation;

/// <summary>
/// Coordinates concurrent access across processes and suspends writes during backup/restore operations.
/// Never invokes DatabaseInitializer.ClearAbandonedMigrationLock on the live database.
/// </summary>
public sealed class DatabaseAccessCoordinator
{
    private sealed class ProcessGate
    {
        public SemaphoreSlim MaintenanceGate { get; } = new(1, 1);
    }

    private static readonly ConcurrentDictionary<string, ProcessGate> Gates = new(StringComparer.OrdinalIgnoreCase);

    private readonly AutomationOptions _options;

    public DatabaseAccessCoordinator(AutomationOptions options)
    {
        _options = options;
    }

    public string DatabasePath => _options.ResolveDatabasePath();

    public bool DatabaseExists()
    {
        string path = DatabasePath;
        return File.Exists(path) && new FileInfo(path).Length > 0;
    }

    public DBContext OpenReadContext()
    {
        string dbPath = DatabasePath;
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            DefaultTimeout = Math.Max(1, _options.SqliteBusyTimeoutMs / 1000),
            Pooling = false
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();
        ApplyBusyTimeout(connection, _options.SqliteBusyTimeoutMs);

        var optionsBuilder = new DbContextOptionsBuilder<DBContext>();
        optionsBuilder.UseSqlite(connection);
        return new DisposingConnectionDbContext(optionsBuilder.Options, connection);
    }

    public DBContext OpenReadWriteContext()
    {
        string dbPath = DatabasePath;
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            DefaultTimeout = Math.Max(1, _options.SqliteBusyTimeoutMs / 1000),
            Pooling = false
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();
        ApplyBusyTimeout(connection, _options.SqliteBusyTimeoutMs);

        var optionsBuilder = new DbContextOptionsBuilder<DBContext>();
        optionsBuilder.UseSqlite(connection);
        return new DisposingConnectionDbContext(optionsBuilder.Options, connection);
    }

    public async Task<IDisposable?> AcquireLockAsync(bool exclusive, CancellationToken cancellationToken = default)
    {
        string dbPath = DatabasePath;
        var gate = Gates.GetOrAdd(dbPath, _ => new ProcessGate());

        if (!await gate.MaintenanceGate.WaitAsync(_options.LockTimeout, cancellationToken).ConfigureAwait(false))
            return null;

        FileStream? lockFileStream = null;
        try
        {
            // Cross-process advisory lock stored next to the automation lock file (never inside ExpenseDB.db).
            string lockFilePath = GetLockFilePath(dbPath);
            string? lockDir = Path.GetDirectoryName(lockFilePath);
            if (!string.IsNullOrWhiteSpace(lockDir))
                Directory.CreateDirectory(lockDir);

            DateTime deadline = DateTime.UtcNow + _options.LockTimeout;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    FileShare share = exclusive ? FileShare.None : FileShare.Read;
                    FileAccess access = exclusive ? FileAccess.ReadWrite : FileAccess.Read;
                    lockFileStream = new FileStream(lockFilePath, FileMode.OpenOrCreate, access, share);
                    break;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    gate.MaintenanceGate.Release();
                    return null;
                }
            }

            return new LockLease(gate.MaintenanceGate, lockFileStream);
        }
        catch
        {
            lockFileStream?.Dispose();
            gate.MaintenanceGate.Release();
            throw;
        }
    }

    private string GetLockFilePath(string dbPath)
    {
        string dataDir = Path.GetDirectoryName(dbPath) ?? Path.GetTempPath();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(dbPath.ToUpperInvariant()));
        string suffix = Convert.ToHexString(hash)[..12].ToLowerInvariant();
        return Path.Combine(dataDir, $".masrofi_automation_{suffix}.lock");
    }

    private static void ApplyBusyTimeout(SqliteConnection connection, int timeoutMs)
    {
        int clamped = Math.Clamp(timeoutMs, 100, 60000);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA busy_timeout = {clamped};";
        cmd.ExecuteNonQuery();
    }

    private sealed class LockLease : IDisposable
    {
        private SemaphoreSlim? _gate;
        private FileStream? _stream;

        public LockLease(SemaphoreSlim gate, FileStream stream)
        {
            _gate = gate;
            _stream = stream;
        }

        public void Dispose()
        {
            _stream?.Dispose();
            _stream = null;
            _gate?.Release();
            _gate = null;
        }
    }

    private sealed class DisposingConnectionDbContext : DBContext
    {
        private SqliteConnection? _ownedConnection;

        public DisposingConnectionDbContext(DbContextOptions<DBContext> options, SqliteConnection ownedConnection)
            : base(options)
        {
            _ownedConnection = ownedConnection;
        }

        public override void Dispose()
        {
            base.Dispose();
            _ownedConnection?.Dispose();
            _ownedConnection = null;
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync().ConfigureAwait(false);
            if (_ownedConnection != null)
            {
                await _ownedConnection.DisposeAsync().ConfigureAwait(false);
                _ownedConnection = null;
            }
        }
    }
}
