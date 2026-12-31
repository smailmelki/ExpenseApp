using ExpenseApp.Models;

namespace ExpenseApp.Automation;

/// <summary>
/// Runtime configuration for the automation engine. Never mutates ExpenseDB.db schema.
/// </summary>
public sealed class AutomationOptions
{
    public const string AppVersion = "1.3.6";
    public const string DefaultAutomationDbFileName = "ExpenseAutomation.db";
    public const string DefaultSettingsFileName = "automation-settings.json";
    public const string DefaultBackupFolderName = "backups";

    /// <summary>
    /// Full path to ExpenseDB.db. When null, falls back to DatabasePathHelper.GetDatabasePath().
    /// </summary>
    public string? DatabasePath { get; init; }

    /// <summary>
    /// Full path to the separate automation SQLite DB (audit log + idempotency store).
    /// When null, stored beside DatabasePath as ExpenseAutomation.db.
    /// </summary>
    public string? AutomationDatabasePath { get; init; }

    /// <summary>
    /// Dedicated safe folder for backups created/restored by automation commands.
    /// </summary>
    public string? BackupDirectory { get; init; }

    /// <summary>
    /// Optional JSON file path exported by the app for non-sensitive display settings.
    /// </summary>
    public string? SettingsBridgePath { get; init; }

    /// <summary>
    /// Active permission scope. Defaults to ReadOnly.
    /// </summary>
    public PermissionScope Scope { get; init; } = PermissionScope.ReadOnly;

    /// <summary>
    /// SQLite busy_timeout in milliseconds for external process connections.
    /// </summary>
    public int SqliteBusyTimeoutMs { get; init; } = 5000;

    /// <summary>
    /// How long to wait for the cross-process lock before returning concurrency_busy.
    /// </summary>
    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Fallback display title when an expense references a missing category.
    /// </summary>
    public string UnknownCategoryTitle { get; init; } = "Unknown";

    /// <summary>
    /// Allows CLI/tests to restore from a backup file outside BackupDirectory. Must remain false for MCP.
    /// </summary>
    public bool AllowExternalBackupPaths { get; init; } = false;

    /// <summary>
    /// Optional source tag recorded in the audit log (e.g. "mcp", "cli", "test").
    /// </summary>
    public string ClientSource { get; init; } = "automation";

    public string ResolveDatabasePath()
    {
        if (!string.IsNullOrWhiteSpace(DatabasePath))
            return Path.GetFullPath(DatabasePath);

        return Path.GetFullPath(DatabasePathHelper.GetDatabasePath());
    }

    public string ResolveDataDirectory()
    {
        string dbPath = ResolveDatabasePath();
        return Path.GetDirectoryName(dbPath) ?? DatabasePathHelper.GetAppDataDirectory();
    }

    public string ResolveAutomationDatabasePath()
    {
        if (!string.IsNullOrWhiteSpace(AutomationDatabasePath))
            return Path.GetFullPath(AutomationDatabasePath);

        return Path.Combine(ResolveDataDirectory(), DefaultAutomationDbFileName);
    }

    public string ResolveBackupDirectory()
    {
        if (!string.IsNullOrWhiteSpace(BackupDirectory))
            return Path.GetFullPath(BackupDirectory);

        return Path.Combine(ResolveDataDirectory(), DefaultBackupFolderName);
    }

    public string ResolveSettingsBridgePath()
    {
        if (!string.IsNullOrWhiteSpace(SettingsBridgePath))
            return Path.GetFullPath(SettingsBridgePath);

        return Path.Combine(ResolveDataDirectory(), DefaultSettingsFileName);
    }
}
