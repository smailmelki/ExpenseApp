using System.Text.Json;
using ExpenseApp.Automation;

namespace ExpenseApp.Mcp;

public sealed record McpToolDefinition(
    string Name,
    string Description,
    string MappedCommand,
    PermissionScope RequiredScope,
    bool DestructiveHint,
    string InputSchemaJson);

/// <summary>
/// Maps MCP tools to ExpenseApp.Automation commands with strict JSON input schemas.
/// </summary>
public static class McpToolCatalog
{
    public static IReadOnlyList<McpToolDefinition> All { get; } =
    [
        new(
            "get_financial_summary",
            "Get a financial spending summary for a day, month, or year using exact decimal calculations. Defaults to the current month. Includes remaining budget when a monthly budget is provided or available from the settings bridge.",
            "summary.month",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"period":{"type":"string","enum":["day","month","year"],"description":"Summary granularity (default: month)."},"date":{"type":"string","format":"date","description":"Date in YYYY-MM-DD format (required when period is day)."},"year":{"type":"integer","minimum":1,"maximum":9999,"description":"Target year (defaults to current year for month/year)."},"month":{"type":"integer","minimum":1,"maximum":12,"description":"Target month 1-12 (defaults to current month when period is month)."},"monthlyBudget":{"type":["string","number","null"],"description":"Optional monthly budget override for remaining balance calculation."}},"additionalProperties":false}"""),

        new(
            "get_day_expenses",
            "List all recorded expenses for a specific calendar date (YYYY-MM-DD) along with the exact daily total.",
            "expense.list_by_day",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"date":{"type":"string","format":"date","description":"Date in YYYY-MM-DD format."}},"required":["date"],"additionalProperties":false}"""),

        new(
            "search_expenses",
            "Search expenses inclusively between startDate and endDate (YYYY-MM-DD) ordered newest first, with exact decimal total and count.",
            "expense.search",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"startDate":{"type":"string","format":"date","description":"Inclusive start date (YYYY-MM-DD)."},"endDate":{"type":"string","format":"date","description":"Inclusive end date (YYYY-MM-DD)."}},"required":["startDate","endDate"],"additionalProperties":false}"""),

        new(
            "get_expense",
            "Get a single expense record by its ID.",
            "expense.get",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID."}},"required":["id"],"additionalProperties":false}"""),

        new(
            "get_yearly_breakdown",
            "Get the yearly total, all 12 monthly totals, and category totals sorted descending using exact decimal precision.",
            "summary.year",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"year":{"type":"integer","minimum":1,"maximum":9999,"description":"Target year."}},"required":["year"],"additionalProperties":false}"""),

        new(
            "compare_periods",
            "Compare total and per-category spending between two inclusive date ranges (Period A vs Period B).",
            "summary.compare_periods",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{"periodAStart":{"type":"string","format":"date"},"periodAEnd":{"type":"string","format":"date"},"periodBStart":{"type":"string","format":"date"},"periodBEnd":{"type":"string","format":"date"}},"required":["periodAStart","periodAEnd","periodBStart","periodBEnd"],"additionalProperties":false}"""),

        new(
            "get_available_years",
            "List years containing expense records (always includes the current year).",
            "summary.available_years",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "list_categories",
            "List all expense categories with their linked expense counts.",
            "category.list",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "add_expense",
            "Create a new expense under an existing category. Requires ReadWrite scope. Provide idempotencyKey to prevent duplicate records on retries.",
            "expense.create",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"parentId":{"type":"integer","minimum":1,"description":"Existing category ID."},"amount":{"type":["string","number"],"description":"Positive decimal amount (max 4 decimal places; supports Arabic digits)."},"note":{"type":["string","null"],"maxLength":100,"description":"Optional note (max 100 chars)."},"date":{"type":["string","null"],"description":"Optional ISO date/datetime. Defaults to now."},"idempotencyKey":{"type":["string","null"],"maxLength":128,"description":"Recommended idempotency key to avoid duplicate expenses."}},"required":["parentId","amount"],"additionalProperties":false}"""),

        new(
            "update_expense",
            "Update an existing expense's category, amount, or note while preserving its original date. Requires ReadWrite scope.",
            "expense.update",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID to update."},"parentId":{"type":"integer","minimum":1,"description":"Existing category ID."},"amount":{"type":["string","number"],"description":"Positive decimal amount (max 4 decimal places)."},"note":{"type":["string","null"],"maxLength":100,"description":"Optional note (max 100 chars)."}},"required":["id","parentId","amount"],"additionalProperties":false}"""),

        new(
            "delete_expense",
            "Permanently delete an expense record. Requires Destructive scope and confirm: true.",
            "expense.delete",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Expense ID to delete."},"confirm":{"type":"boolean","const":true,"description":"Explicit user confirmation; must be true."}},"required":["id","confirm"],"additionalProperties":false}"""),

        new(
            "create_category",
            "Create a new expense category (unique title, max 20 chars). Requires ReadWrite scope.",
            "category.create",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"title":{"type":"string","minLength":1,"maxLength":20,"description":"Unique category title (max 20 chars)."},"color":{"type":["string","null"],"maxLength":20,"description":"Optional hex color (max 20 chars)."},"iconPath":{"type":["string","null"],"maxLength":100,"description":"Optional icon resource path (max 100 chars)."}},"required":["title"],"additionalProperties":false}"""),

        new(
            "update_category",
            "Update an existing expense category. Requires ReadWrite scope.",
            "category.update",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Category ID to update."},"title":{"type":"string","minLength":1,"maxLength":20,"description":"Unique category title (max 20 chars)."},"color":{"type":["string","null"],"maxLength":20,"description":"Optional hex color (max 20 chars)."},"iconPath":{"type":["string","null"],"maxLength":100,"description":"Optional icon resource path (max 100 chars)."}},"required":["id","title"],"additionalProperties":false}"""),

        new(
            "delete_category",
            "Delete a category that has no linked expenses. Requires Destructive scope and confirm: true.",
            "category.delete",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1,"description":"Category ID to delete."},"confirm":{"type":"boolean","const":true,"description":"Explicit user confirmation; must be true."}},"required":["id","confirm"],"additionalProperties":false}"""),

        new(
            "create_backup",
            "Create a verified SQLite backup inside the dedicated backup directory. Requires ReadWrite scope.",
            "backup.create",
            PermissionScope.ReadWrite,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "restore_backup",
            "Restore a validated backup file from the dedicated backup directory while keeping an automatic safety backup. Requires Destructive scope and confirm: true.",
            "backup.restore",
            PermissionScope.Destructive,
            true,
            """{"type":"object","properties":{"backupFileName":{"type":"string","minLength":1,"description":"Backup .db file name inside the dedicated backup directory."},"confirm":{"type":"boolean","const":true,"description":"Explicit user confirmation; must be true."}},"required":["backupFileName","confirm"],"additionalProperties":false}"""),

        new(
            "get_database_status",
            "Check database availability, schema version, record counts, and SQLite integrity without revealing internal file paths.",
            "database.status",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "get_app_status",
            "Get application version, database availability, active MCP permission scope, and settings bridge status.",
            "app.status",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}"""),

        new(
            "get_app_settings",
            "Read non-sensitive display settings (monthly budget, currency, culture, language, theme mode, name) from the local JSON settings bridge if available.",
            "app.settings",
            PermissionScope.ReadOnly,
            false,
            """{"type":"object","properties":{},"additionalProperties":false}""")
    ];

    private static readonly Dictionary<string, McpToolDefinition> ByName =
        All.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string name, out McpToolDefinition tool) =>
        ByName.TryGetValue(name, out tool!);

    public static (string CommandName, JsonElement Arguments) MapInvocation(McpToolDefinition tool, JsonElement rawArgs)
    {
        if (!string.Equals(tool.Name, "get_financial_summary", StringComparison.OrdinalIgnoreCase))
        {
            return (tool.MappedCommand, rawArgs);
        }

        string period = "month";
        if (rawArgs.ValueKind == JsonValueKind.Object &&
            CommandValidator.TryGetProperty(rawArgs, "period", out var periodEl) &&
            periodEl.ValueKind == JsonValueKind.String)
        {
            period = (periodEl.GetString() ?? "month").Trim().ToLowerInvariant();
        }

        DateTime today = DateTime.Today;
        if (period == "day")
        {
            string? date = GetStringOrNull(rawArgs, "date") ?? today.ToString("yyyy-MM-dd");
            var mapped = JsonSerializer.SerializeToElement(new { date });
            return ("summary.day", mapped);
        }

        if (period == "year")
        {
            int year = GetIntOrDefault(rawArgs, "year", today.Year);
            var mapped = JsonSerializer.SerializeToElement(new { year });
            return ("summary.year", mapped);
        }

        {
            int year = GetIntOrDefault(rawArgs, "year", today.Year);
            int month = GetIntOrDefault(rawArgs, "month", today.Month);
            object? budget = null;
            if (rawArgs.ValueKind == JsonValueKind.Object &&
                CommandValidator.TryGetProperty(rawArgs, "monthlyBudget", out var budgetEl) &&
                budgetEl.ValueKind != JsonValueKind.Null)
            {
                budget = budgetEl.ValueKind == JsonValueKind.String
                    ? budgetEl.GetString()
                    : budgetEl.GetRawText();
            }

            var dict = new Dictionary<string, object?>
            {
                ["year"] = year,
                ["month"] = month
            };
            if (budget != null)
                dict["monthlyBudget"] = budget;

            return ("summary.month", JsonSerializer.SerializeToElement(dict));
        }
    }

    private static string? GetStringOrNull(JsonElement obj, string prop)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            CommandValidator.TryGetProperty(obj, prop, out var el) &&
            el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private static int GetIntOrDefault(JsonElement obj, string prop, int fallback)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            CommandValidator.TryGetProperty(obj, prop, out var el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetInt32(out int val))
        {
            return val;
        }

        return fallback;
    }
}
