using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExpenseApp.Automation;

var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.OutputEncoding = utf8NoBom;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintHelp();
    return 0;
}

string commandName = args[0];
bool jsonOutput = false;
bool confirm = false;
bool allowExternalBackup = false;
string? argsJson = null;
string? argsFile = null;
string? scopeRaw = Environment.GetEnvironmentVariable("MASROFI_CLI_SCOPE");
string? dbPath = Environment.GetEnvironmentVariable("MASROFI_DB_PATH");
string? automationDbPath = Environment.GetEnvironmentVariable("MASROFI_AUTOMATION_DB_PATH");
string? backupDir = Environment.GetEnvironmentVariable("MASROFI_BACKUP_DIR");
string? settingsPath = Environment.GetEnvironmentVariable("MASROFI_SETTINGS_PATH");
var convenienceArgs = new JsonObject();

for (int i = 1; i < args.Length; i++)
{
    string token = args[i];
    switch (token)
    {
        case "--json":
            jsonOutput = true;
            break;
        case "--confirm":
            confirm = true;
            convenienceArgs["confirm"] = true;
            break;
        case "--allow-external-backup":
            allowExternalBackup = true;
            break;
        case "--args" when i + 1 < args.Length:
            argsJson = args[++i];
            break;
        case "--args-file" when i + 1 < args.Length:
            argsFile = args[++i];
            break;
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
        case "--date" when i + 1 < args.Length:
            convenienceArgs["date"] = args[++i];
            break;
        case "--start-date" when i + 1 < args.Length:
            convenienceArgs["startDate"] = args[++i];
            break;
        case "--end-date" when i + 1 < args.Length:
            convenienceArgs["endDate"] = args[++i];
            break;
        case "--period-a-start" when i + 1 < args.Length:
            convenienceArgs["periodAStart"] = args[++i];
            break;
        case "--period-a-end" when i + 1 < args.Length:
            convenienceArgs["periodAEnd"] = args[++i];
            break;
        case "--period-b-start" when i + 1 < args.Length:
            convenienceArgs["periodBStart"] = args[++i];
            break;
        case "--period-b-end" when i + 1 < args.Length:
            convenienceArgs["periodBEnd"] = args[++i];
            break;
        case "--year" when i + 1 < args.Length:
            if (!TrySetInt(convenienceArgs, "year", args[++i]))
                return FailUsage("--year must be an integer.", jsonOutput);
            break;
        case "--month" when i + 1 < args.Length:
            if (!TrySetInt(convenienceArgs, "month", args[++i]))
                return FailUsage("--month must be an integer.", jsonOutput);
            break;
        case "--id" when i + 1 < args.Length:
            if (!TrySetInt(convenienceArgs, "id", args[++i]))
                return FailUsage("--id must be an integer.", jsonOutput);
            break;
        case "--parent-id" when i + 1 < args.Length:
            if (!TrySetInt(convenienceArgs, "parentId", args[++i]))
                return FailUsage("--parent-id must be an integer.", jsonOutput);
            break;
        case "--amount" when i + 1 < args.Length:
            convenienceArgs["amount"] = args[++i];
            break;
        case "--budget" when i + 1 < args.Length:
            convenienceArgs["monthlyBudget"] = args[++i];
            break;
        case "--note" when i + 1 < args.Length:
            convenienceArgs["note"] = args[++i];
            break;
        case "--title" when i + 1 < args.Length:
            convenienceArgs["title"] = args[++i];
            break;
        case "--color" when i + 1 < args.Length:
            convenienceArgs["color"] = args[++i];
            break;
        case "--icon-path" when i + 1 < args.Length:
            convenienceArgs["iconPath"] = args[++i];
            break;
        case "--idempotency-key" when i + 1 < args.Length:
            convenienceArgs["idempotencyKey"] = args[++i];
            break;
        case "--backup-file" when i + 1 < args.Length:
            convenienceArgs["backupFileName"] = args[++i];
            break;
        default:
            return FailUsage($"Unknown or incomplete option: {token}", jsonOutput);
    }
}

if (!PermissionManager.TryParseScope(scopeRaw, out PermissionScope scope))
{
    return FailUsage($"Invalid scope '{scopeRaw}'. Use ReadOnly, ReadWrite, or Destructive.", jsonOutput);
}

var options = new AutomationOptions
{
    DatabasePath = dbPath,
    AutomationDatabasePath = automationDbPath,
    BackupDirectory = backupDir,
    SettingsBridgePath = settingsPath,
    Scope = scope,
    AllowExternalBackupPaths = allowExternalBackup,
    ClientSource = "cli"
};

var engine = new AutomationEngine(options);

if (string.Equals(commandName, "list-commands", StringComparison.OrdinalIgnoreCase))
{
    var commands = engine.Registry.GetAll()
        .Select(c => new
        {
            name = c.Name,
            category = c.Category,
            requiredScope = c.RequiredScope.ToString(),
            requiresConfirmation = c.RequiresConfirmation,
            description = c.Description
        })
        .ToList();

    if (jsonOutput)
    {
        Console.WriteLine(JsonSerializer.Serialize(ExecutionResult.Ok(commands, command: "list-commands"), ExecutionResult.JsonOptions));
    }
    else
    {
        foreach (var c in commands)
        {
            string confirmTag = c.requiresConfirmation ? " [confirm]" : string.Empty;
            Console.WriteLine($"{c.name,-26} {c.requiredScope,-12}{confirmTag}  {c.description}");
        }
    }

    return 0;
}

JsonObject mergedArgs;
try
{
    if (!string.IsNullOrWhiteSpace(argsFile))
    {
        if (!File.Exists(argsFile))
            return FailUsage($"Arguments file not found: {argsFile}", jsonOutput);
        string fileJson = await File.ReadAllTextAsync(argsFile, utf8NoBom).ConfigureAwait(false);
        mergedArgs = JsonNode.Parse(fileJson)?.AsObject() ?? new JsonObject();
    }
    else if (!string.IsNullOrWhiteSpace(argsJson))
    {
        mergedArgs = JsonNode.Parse(argsJson)?.AsObject() ?? new JsonObject();
    }
    else
    {
        mergedArgs = new JsonObject();
    }
}
catch (Exception ex)
{
    return FailUsage($"Failed to parse arguments JSON: {ex.Message}", jsonOutput);
}

foreach (var kvp in convenienceArgs)
{
    mergedArgs[kvp.Key] = kvp.Value?.DeepClone();
}

if (confirm)
    mergedArgs["confirm"] = true;

using var doc = JsonDocument.Parse(mergedArgs.ToJsonString());
ExecutionResult result = await engine.ExecuteAsync(commandName, doc.RootElement).ConfigureAwait(false);

if (jsonOutput)
{
    Console.WriteLine(JsonSerializer.Serialize(result, ExecutionResult.JsonOptions));
}
else if (result.Success)
{
    if (!string.IsNullOrWhiteSpace(result.Message))
        Console.WriteLine(result.Message);
    if (result.Data != null)
    {
        var prettyOptions = new JsonSerializerOptions(ExecutionResult.JsonOptions) { WriteIndented = true };
        Console.WriteLine(JsonSerializer.Serialize(result.Data, prettyOptions));
    }
}
else
{
    Console.Error.WriteLine($"Error ({result.ErrorCode}): {result.Message}");
}

return result.Success ? 0 : 1;

static bool TrySetInt(JsonObject obj, string key, string raw)
{
    if (!int.TryParse(raw, out int value))
        return false;
    obj[key] = value;
    return true;
}

static int FailUsage(string message, bool json)
{
    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(
            ExecutionResult.Fail(ErrorCodes.ValidationError, message, "cli"),
            ExecutionResult.JsonOptions));
    }
    else
    {
        Console.Error.WriteLine(message);
    }

    return 2;
}

static void PrintHelp()
{
    Console.WriteLine("""
masrofi-cli — Local automation CLI for Masrofi / ExpenseApp

Usage:
  masrofi-cli list-commands [--json]
  masrofi-cli <command> [options]

Global options:
  --json                       Output unified JSON ExecutionResult
  --scope <scope>              ReadOnly (default), ReadWrite, or Destructive
  --db <path>                  Override ExpenseDB.db path
  --automation-db <path>       Override ExpenseAutomation.db path
  --backup-dir <path>          Override dedicated backup directory
  --settings <path>            Override automation-settings.json bridge path
  --args <json>                Raw JSON arguments object
  --args-file <path>           Path to JSON arguments file
  --confirm                    Explicit confirmation for destructive commands
  --allow-external-backup      Allow restoring from a path outside backup-dir

Convenience options:
  --date YYYY-MM-DD            --start-date YYYY-MM-DD     --end-date YYYY-MM-DD
  --year YYYY                  --month 1..12               --budget <amount>
  --id <int>                   --parent-id <int>           --amount <decimal>
  --note <text>                --title <text>              --color <hex>
  --icon-path <path>           --idempotency-key <key>     --backup-file <name>
  --period-a-start YYYY-MM-DD  --period-a-end YYYY-MM-DD
  --period-b-start YYYY-MM-DD  --period-b-end YYYY-MM-DD
""");
}
