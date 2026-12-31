using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ExpenseApp.Automation;

public sealed record IdempotencyLookup(bool Found, bool RequestMatches, string? CachedResultJson);

public sealed record AuditEntry(
    long Id,
    DateTime TimestampUtc,
    string Command,
    string Source,
    string Scope,
    bool Success,
    string? ErrorCode,
    string? Summary,
    bool Replayed);

/// <summary>
/// Separate SQLite store for IdempotencyStore so ExpenseDB.db schema is never modified.
/// </summary>
public sealed class IdempotencyStore
{
    private readonly string _automationDbPath;
    private readonly int _busyTimeoutMs;

    public IdempotencyStore(string automationDbPath, int busyTimeoutMs = 5000)
    {
        _automationDbPath = automationDbPath;
        _busyTimeoutMs = Math.Clamp(busyTimeoutMs, 100, 60000);
        EnsureInitialized();
    }

    public IdempotencyLookup Lookup(string key, string commandName, string requestHash)
    {
        if (string.IsNullOrWhiteSpace(key))
            return new IdempotencyLookup(false, false, null);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT CommandName, RequestHash, ResultJson
            FROM AutomationIdempotency
            WHERE IdempotencyKey = $key
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$key", key);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return new IdempotencyLookup(false, false, null);

        string storedCommand = reader.GetString(0);
        string storedHash = reader.GetString(1);
        string resultJson = reader.GetString(2);

        bool matches = string.Equals(storedCommand, commandName, StringComparison.Ordinal)
                       && string.Equals(storedHash, requestHash, StringComparison.Ordinal);

        return new IdempotencyLookup(true, matches, matches ? resultJson : null);
    }

    public void Save(string key, string commandName, string requestHash, ExecutionResult result)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        string json = JsonSerializer.Serialize(result, ExecutionResult.JsonOptions);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AutomationIdempotency (IdempotencyKey, CommandName, RequestHash, ResultJson, CreatedAtUtc)
            VALUES ($key, $cmd, $hash, $json, $created)
            ON CONFLICT(IdempotencyKey) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$cmd", commandName);
        cmd.Parameters.AddWithValue("$hash", requestHash);
        cmd.Parameters.AddWithValue("$json", json);
        cmd.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public static string ComputeRequestHash(string commandName, string canonicalPayload)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{commandName}\n{canonicalPayload}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private void EnsureInitialized()
    {
        string? dir = Path.GetDirectoryName(_automationDbPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS AutomationIdempotency (
                IdempotencyKey TEXT NOT NULL PRIMARY KEY,
                CommandName    TEXT NOT NULL,
                RequestHash    TEXT NOT NULL,
                ResultJson     TEXT NOT NULL,
                CreatedAtUtc   TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _automationDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA busy_timeout = {_busyTimeoutMs};";
        cmd.ExecuteNonQuery();
        return conn;
    }
}

/// <summary>
/// Separate SQLite audit log so every executed command is recorded without altering ExpenseDB.db
/// and without storing secrets or full internal file paths.
/// </summary>
public sealed class AuditLogger
{
    private readonly string _automationDbPath;
    private readonly int _busyTimeoutMs;

    public AuditLogger(string automationDbPath, int busyTimeoutMs = 5000)
    {
        _automationDbPath = automationDbPath;
        _busyTimeoutMs = Math.Clamp(busyTimeoutMs, 100, 60000);
        EnsureInitialized();
    }

    public void Log(
        string command,
        string source,
        PermissionScope scope,
        ExecutionResult result,
        string? sanitizedSummary = null,
        params string?[] sensitivePaths)
    {
        try
        {
            string? summary = sanitizedSummary ?? result.Message;
            summary = summary == null ? null : ErrorSanitizer.SanitizeAuditDetail(summary, sensitivePaths);

            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AutomationAuditLog (TimestampUtc, CommandName, ClientSource, Scope, Success, ErrorCode, Summary, Replayed)
                VALUES ($ts, $cmd, $src, $scope, $ok, $err, $sum, $rep);
                """;
            cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$cmd", command);
            cmd.Parameters.AddWithValue("$src", source);
            cmd.Parameters.AddWithValue("$scope", scope.ToString());
            cmd.Parameters.AddWithValue("$ok", result.Success ? 1 : 0);
            cmd.Parameters.AddWithValue("$err", (object?)result.ErrorCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sum", (object?)summary ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$rep", result.Replayed ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // Never fail a user command solely because writing an audit entry hit a transient IO issue.
        }
    }

    public List<AuditEntry> GetRecent(int limit = 50)
    {
        int clamped = Math.Clamp(limit, 1, 500);
        var entries = new List<AuditEntry>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, TimestampUtc, CommandName, ClientSource, Scope, Success, ErrorCode, Summary, Replayed
            FROM AutomationAuditLog
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", clamped);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            DateTime.TryParse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind, out var ts);
            entries.Add(new AuditEntry(
                reader.GetInt64(0),
                ts,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5) != 0,
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetInt32(8) != 0));
        }

        return entries;
    }

    private void EnsureInitialized()
    {
        string? dir = Path.GetDirectoryName(_automationDbPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS AutomationAuditLog (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                TimestampUtc TEXT NOT NULL,
                CommandName  TEXT NOT NULL,
                ClientSource TEXT NOT NULL,
                Scope        TEXT NOT NULL,
                Success      INTEGER NOT NULL,
                ErrorCode    TEXT NULL,
                Summary      TEXT NULL,
                Replayed     INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_AutomationAuditLog_TimestampUtc ON AutomationAuditLog (TimestampUtc);
            """;
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _automationDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA busy_timeout = {_busyTimeoutMs};";
        cmd.ExecuteNonQuery();
        return conn;
    }
}
