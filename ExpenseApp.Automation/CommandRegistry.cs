namespace ExpenseApp.Automation;

public sealed record CommandDefinition(
    string Name,
    string Category,
    string Description,
    PermissionScope RequiredScope,
    bool RequiresConfirmation,
    string InputSchemaJson);

/// <summary>
/// Central registry of all automation commands exposed by Masrofi / ExpenseApp.
/// Every command maps strictly to existing application tables and logic.
/// </summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<string, CommandDefinition> _commands;

    public CommandRegistry()
    {
        var list = BuildDefinitions();
        _commands = list.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<CommandDefinition> GetAll() => _commands.Values;

    public bool TryGet(string name, out CommandDefinition definition) =>
        _commands.TryGetValue(name, out definition!);

    private static List<CommandDefinition> BuildDefinitions() =>
    [
        // 1. Expenses (DetailItem)
        new(
            "expense.list_by_day",
            "expense",
            "List all expenses for a specific calendar date (YYYY-MM-DD).",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"date":{"type":"string","format":"date","description":"Target date in YYYY-MM-DD format."}},"required":["date"],"additionalProperties":false}"""),

        new(
            "expense.search",
            "expense",
            "Search expenses inclusively between two dates (startDate to endDate).",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"startDate":{"type":"string","format":"date","description":"Inclusive start date (YYYY-MM-DD)."},"endDate":{"type":"string","format":"date","description":"Inclusive end date (YYYY-MM-DD)."}},"required":["startDate","endDate"],"additionalProperties":false}"""),

        new(
            "expense.get",
            "expense",
            "Fetch a single expense record by its ID.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID."}},"required":["id"],"additionalProperties":false}"""),

        new(
            "expense.create",
            "expense",
            "Create a new expense linked to an existing category. Supports idempotencyKey to prevent duplicate entries.",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"parentId":{"type":"integer","minimum":1,"description":"Existing category ID (TreeItem.id)."},"amount":{"type":["string","number"],"description":"Positive decimal amount (up to 4 decimal places; supports Arabic digits)."},"note":{"type":["string","null"],"maxLength":100,"description":"Optional note (max 100 chars)."},"date":{"type":["string","null"],"description":"Optional ISO date/datetime (YYYY-MM-DD or ISO-8601). Defaults to now."},"idempotencyKey":{"type":["string","null"],"maxLength":128,"description":"Optional key to prevent duplicate expense creation on retry."}},"required":["parentId","amount"],"additionalProperties":false}"""),

        new(
            "expense.update",
            "expense",
            "Update an existing expense while preserving its original date.",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID to update."},"parentId":{"type":"integer","minimum":1,"description":"Existing category ID (TreeItem.id)."},"amount":{"type":["string","number"],"description":"Positive decimal amount (up to 4 decimal places)."},"note":{"type":["string","null"],"maxLength":100,"description":"Optional note (max 100 chars)."}},"required":["id","parentId","amount"],"additionalProperties":false}"""),

        new(
            "expense.delete",
            "expense",
            "Delete an expense by ID. Requires Destructive scope and confirm: true.",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID to delete."},"confirm":{"type":"boolean","const":true,"description":"Must be true to confirm deletion."}},"required":["id","confirm"],"additionalProperties":false}"""),

        // 2. Categories (TreeItem)
        new(
            "category.list",
            "category",
            "List all expense categories with their linked expense counts.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "category.create",
            "category",
            "Create a new expense category (unique title, max 20 chars).",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"title":{"type":"string","minLength":1,"maxLength":20,"description":"Unique category title (max 20 chars)."},"color":{"type":["string","null"],"maxLength":20,"description":"Optional hex color (max 20 chars)."},"iconPath":{"type":["string","null"],"maxLength":100,"description":"Optional icon resource path (max 100 chars)."}},"required":["title"],"additionalProperties":false}"""),

        new(
            "category.update",
            "category",
            "Update an existing expense category.",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Category ID to update."},"title":{"type":"string","minLength":1,"maxLength":20,"description":"Unique category title (max 20 chars)."},"color":{"type":["string","null"],"maxLength":20,"description":"Optional hex color (max 20 chars)."},"iconPath":{"type":["string","null"],"maxLength":100,"description":"Optional icon resource path (max 100 chars)."}},"required":["id","title"],"additionalProperties":false}"""),

        new(
            "category.delete",
            "category",
            "Delete a category if it has no linked expenses. Requires Destructive scope and confirm: true.",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Category ID to delete."},"confirm":{"type":"boolean","const":true,"description":"Must be true to confirm deletion."}},"required":["id","confirm"],"additionalProperties":false}"""),

        // 3. Summaries & Reports (ReadOnly)
        new(
            "summary.day",
            "summary",
            "Calculate total spending for a single day using decimal precision.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"date":{"type":"string","format":"date","description":"Target date in YYYY-MM-DD format."}},"required":["date"],"additionalProperties":false}"""),

        new(
            "summary.month",
            "summary",
            "Calculate total spending for a month and optional remaining balance vs monthly budget.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"year":{"type":"integer","minimum":1,"maximum":9999},"month":{"type":"integer","minimum":1,"maximum":12},"monthlyBudget":{"type":["string","number","null"],"description":"Optional override budget; defaults to settings bridge if available."}},"required":["year","month"],"additionalProperties":false}"""),

        new(
            "summary.year",
            "summary",
            "Calculate yearly total plus monthly (1-12) and category breakdowns using decimal precision.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"year":{"type":"integer","minimum":1,"maximum":9999}},"required":["year"],"additionalProperties":false}"""),

        new(
            "summary.compare_periods",
            "summary",
            "Compare total and per-category spending between two inclusive date ranges.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"periodAStart":{"type":"string","format":"date"},"periodAEnd":{"type":"string","format":"date"},"periodBStart":{"type":"string","format":"date"},"periodBEnd":{"type":"string","format":"date"}},"required":["periodAStart","periodAEnd","periodBStart","periodBEnd"],"additionalProperties":false}"""),

        new(
            "summary.available_years",
            "summary",
            "List years containing expense records (always includes current year).",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        // 4. Backup & Database Integrity
        new(
            "database.status",
            "database",
            "Check database availability, schema version, table counts, and SQLite integrity without exposing internal paths.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "backup.create",
            "backup",
            "Create a verified SQLite backup inside the dedicated backup directory.",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "backup.restore",
            "backup",
            "Restore a validated backup while preserving an automatic safety backup. Requires Destructive scope and confirm: true.",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"backupFileName":{"type":"string","minLength":1,"description":"Backup file name inside the dedicated backup directory."},"confirm":{"type":"boolean","const":true,"description":"Must be true to confirm restore."}},"required":["backupFileName","confirm"],"additionalProperties":false}"""),

        // 5. App Status & Settings (ReadOnly)
        new(
            "app.status",
            "app",
            "Return app version, database availability, active permission scope, and settings bridge status.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "app.settings",
            "app",
            "Read non-sensitive display settings (monthly budget, currency, culture, language, theme mode, name) from the local JSON bridge if available.",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}""")
    ];
}
