using System.Text;
using ExpenseApp.Automation;
using ExpenseApp.Automation.Http;

Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
ExpenseApp.Api — Local REST + OpenAPI + MCP Streamable HTTP server for Masrofi

Options / Environment Variables:
  --host <ip>                  Bind host (default: 127.0.0.1; env: MASROFI_API_HOST)
  --port <port>                Listening port (default: 5177; env: MASROFI_API_PORT)
  --allow-lan                  Allow binding to non-loopback IP (env: MASROFI_API_ALLOW_LAN=true)
  --rate-limit <n>             Max requests/min per IP (default: 120; env: MASROFI_API_RATE_LIMIT)
  --api-key <key>              API key (env: MASROFI_API_KEY)
  --scope <scope>              Scope for --api-key (ReadOnly/ReadWrite/Destructive; env: MASROFI_API_SCOPE)
  --db <path>                  Override ExpenseDB.db path (env: MASROFI_DB_PATH)
  --automation-db <path>       Override ExpenseAutomation.db path (env: MASROFI_AUTOMATION_DB_PATH)
  --backup-dir <path>          Override backup directory (env: MASROFI_BACKUP_DIR)
  --settings <path>            Override automation-settings.json path (env: MASROFI_SETTINGS_PATH)
  --generate-key               Print a new cryptographically random API key and exit

Per-scope keys (recommended):
  MASROFI_API_KEY_READONLY
  MASROFI_API_KEY_READWRITE
  MASROFI_API_KEY_DESTRUCTIVE

Endpoints:
  GET  /health                 Public liveness check
  GET  /openapi.json           OpenAPI 3.0.3 schema
  POST /mcp                    MCP Streamable HTTP (JSON-RPC 2.0)
  *    /api/v1/*               REST API endpoints
""");
    return 0;
}

if (args.Contains("--generate-key"))
{
    Console.WriteLine(ApiKeyAuthenticator.GenerateSecureKey());
    return 0;
}

string host = Environment.GetEnvironmentVariable("MASROFI_API_HOST") ?? "127.0.0.1";
int port = int.TryParse(Environment.GetEnvironmentVariable("MASROFI_API_PORT"), out int envPort) ? envPort : 5177;
bool allowLan = string.Equals(Environment.GetEnvironmentVariable("MASROFI_API_ALLOW_LAN"), "true", StringComparison.OrdinalIgnoreCase);
int rateLimit = int.TryParse(Environment.GetEnvironmentVariable("MASROFI_API_RATE_LIMIT"), out int envRl) ? envRl : 120;

string? singleKey = Environment.GetEnvironmentVariable("MASROFI_API_KEY");
string? singleScopeRaw = Environment.GetEnvironmentVariable("MASROFI_API_SCOPE");
string? roKey = Environment.GetEnvironmentVariable("MASROFI_API_KEY_READONLY");
string? rwKey = Environment.GetEnvironmentVariable("MASROFI_API_KEY_READWRITE");
string? destKey = Environment.GetEnvironmentVariable("MASROFI_API_KEY_DESTRUCTIVE");

string? dbPath = Environment.GetEnvironmentVariable("MASROFI_DB_PATH");
string? automationDbPath = Environment.GetEnvironmentVariable("MASROFI_AUTOMATION_DB_PATH");
string? backupDir = Environment.GetEnvironmentVariable("MASROFI_BACKUP_DIR");
string? settingsPath = Environment.GetEnvironmentVariable("MASROFI_SETTINGS_PATH");

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--host" when i + 1 < args.Length:
            host = args[++i];
            break;
        case "--port" when i + 1 < args.Length:
            if (!int.TryParse(args[++i], out port) || port < 0 || port > 65535)
            {
                Console.Error.WriteLine("Invalid port number.");
                return 2;
            }
            break;
        case "--allow-lan":
            allowLan = true;
            break;
        case "--rate-limit" when i + 1 < args.Length:
            if (!int.TryParse(args[++i], out rateLimit) || rateLimit < 1)
            {
                Console.Error.WriteLine("Invalid rate limit.");
                return 2;
            }
            break;
        case "--api-key" when i + 1 < args.Length:
            singleKey = args[++i];
            break;
        case "--scope" when i + 1 < args.Length:
            singleScopeRaw = args[++i];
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

var keys = new List<ApiKeyEntry>();
if (!string.IsNullOrWhiteSpace(roKey)) keys.Add(new ApiKeyEntry(roKey, PermissionScope.ReadOnly));
if (!string.IsNullOrWhiteSpace(rwKey)) keys.Add(new ApiKeyEntry(rwKey, PermissionScope.ReadWrite));
if (!string.IsNullOrWhiteSpace(destKey)) keys.Add(new ApiKeyEntry(destKey, PermissionScope.Destructive));

if (!string.IsNullOrWhiteSpace(singleKey))
{
    if (!PermissionManager.TryParseScope(singleScopeRaw, out PermissionScope singleScope))
    {
        Console.Error.WriteLine("Invalid MASROFI_API_SCOPE; defaulting to ReadOnly.");
        singleScope = PermissionScope.ReadOnly;
    }
    keys.Add(new ApiKeyEntry(singleKey, singleScope));
}

if (keys.Count == 0)
{
    Console.Error.WriteLine("ERROR: No API keys configured. Set MASROFI_API_KEY (or MASROFI_API_KEY_READONLY/READWRITE/DESTRUCTIVE). Use --generate-key to create one.");
    return 2;
}

var baseOptions = new AutomationOptions
{
    DatabasePath = dbPath,
    AutomationDatabasePath = automationDbPath,
    BackupDirectory = backupDir,
    SettingsBridgePath = settingsPath,
    Scope = PermissionScope.ReadOnly,
    AllowExternalBackupPaths = false,
    ClientSource = "api-http"
};

await using var server = new EmbeddedAutomationServer(new AutomationHttpOptions
{
    BindHost = host,
    Port = port,
    AllowLan = allowLan,
    RateLimitPerMinute = rateLimit,
    ApiKeys = keys,
    BaseAutomationOptions = baseOptions
});

try
{
    server.Start();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Failed to start server: {ex.Message}");
    return 1;
}

Console.WriteLine($"Masrofi API & MCP HTTP server listening on http://{server.BindAddress}:{server.ListeningPort}");
Console.WriteLine($"  Health:  http://{server.BindAddress}:{server.ListeningPort}/health");
Console.WriteLine($"  OpenAPI: http://{server.BindAddress}:{server.ListeningPort}/openapi.json");
Console.WriteLine($"  MCP:     http://{server.BindAddress}:{server.ListeningPort}/mcp");
Console.WriteLine($"  REST:    http://{server.BindAddress}:{server.ListeningPort}/api/v1/...");

using var shutdown = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    shutdown.Set();
};

shutdown.Wait();
await server.StopAsync().ConfigureAwait(false);
return 0;
