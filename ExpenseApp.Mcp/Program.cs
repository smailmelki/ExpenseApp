using System.Text;
using ExpenseApp.Automation;
using ExpenseApp.Mcp;

var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.InputEncoding = utf8NoBom;
Console.OutputEncoding = utf8NoBom;

string? scopeRaw = Environment.GetEnvironmentVariable("MASROFI_MCP_SCOPE");
string? dbPath = Environment.GetEnvironmentVariable("MASROFI_DB_PATH");
string? automationDbPath = Environment.GetEnvironmentVariable("MASROFI_AUTOMATION_DB_PATH");
string? backupDir = Environment.GetEnvironmentVariable("MASROFI_BACKUP_DIR");
string? settingsPath = Environment.GetEnvironmentVariable("MASROFI_SETTINGS_PATH");

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--scope" when i + 1 < args.Length:
            scopeRaw = args[++i];
            break;
        case "--db" when i + 1 < args.Length:
            dbPath = args[++i];
            break;
        case "--automation-db" when i + 1 < args.Length:
            automationDbPath = args[++i];
            break;
        case "--backup-dir" when i + 1 < args.Length:
            backupDir = args[++i];
            break;
        case "--settings" when i + 1 < args.Length:
            settingsPath = args[++i];
            break;
    }
}

if (!PermissionManager.TryParseScope(scopeRaw, out PermissionScope scope))
{
    await Console.Error.WriteLineAsync($"[masrofi-mcp] Invalid MASROFI_MCP_SCOPE value; falling back to ReadOnly.").ConfigureAwait(false);
    scope = PermissionScope.ReadOnly;
}

var options = new AutomationOptions
{
    DatabasePath = dbPath,
    AutomationDatabasePath = automationDbPath,
    BackupDirectory = backupDir,
    SettingsBridgePath = settingsPath,
    Scope = scope,
    AllowExternalBackupPaths = false, // Always confined for AI/MCP clients.
    ClientSource = "mcp"
};

var engine = new AutomationEngine(options);
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var server = new McpServer(engine, Console.In, Console.Out, Console.Error);
await server.RunAsync(cts.Token).ConfigureAwait(false);
