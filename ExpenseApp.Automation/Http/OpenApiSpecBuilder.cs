using System.Text.Json.Nodes;

namespace ExpenseApp.Automation.Http;

/// <summary>
/// Builds a compact OpenAPI 3.0.3 document describing the local REST API and MCP Streamable HTTP endpoint.
/// </summary>
public static class OpenApiSpecBuilder
{
    public static string BuildJson(string serverUrl = "http://127.0.0.1:5177")
    {
        var doc = new JsonObject
        {
            ["openapi"] = "3.0.3",
            ["info"] = new JsonObject
            {
                ["title"] = "Masrofi / ExpenseApp Automation API",
                ["version"] = AutomationOptions.AppVersion,
                ["description"] = "Local REST and MCP Streamable HTTP API for Masrofi (ExpenseApp). All financial calculations use exact decimal precision."
            },
            ["servers"] = new JsonArray
            {
                new JsonObject { ["url"] = serverUrl }
            },
            ["security"] = new JsonArray
            {
                new JsonObject { ["bearerAuth"] = new JsonArray() },
                new JsonObject { ["apiKeyAuth"] = new JsonArray() }
            },
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject
                {
                    ["bearerAuth"] = new JsonObject
                    {
                        ["type"] = "http",
                        ["scheme"] = "bearer",
                        ["description"] = "Scoped API key passed as Authorization: Bearer <key>."
                    },
                    ["apiKeyAuth"] = new JsonObject
                    {
                        ["type"] = "apiKey",
                        ["in"] = "header",
                        ["name"] = "X-Api-Key",
                        ["description"] = "Scoped API key passed in the X-Api-Key header."
                    }
                }
            },
            ["paths"] = new JsonObject
            {
                ["/health"] = PathGet("Liveness check (no auth required).", secured: false),
                ["/mcp"] = new JsonObject
                {
                    ["post"] = new JsonObject
                    {
                        ["summary"] = "MCP Streamable HTTP endpoint (JSON-RPC 2.0).",
                        ["requestBody"] = JsonBody("""{"type":"object","required":["jsonrpc","method"]}"""),
                        ["responses"] = StandardResponses()
                    }
                },
                ["/api/v1/commands"] = PathGet("List registered automation commands."),
                ["/api/v1/app/status"] = PathGet("Return app version, database availability, and active scope."),
                ["/api/v1/app/settings"] = PathGet("Read non-sensitive display settings."),
                ["/api/v1/database/status"] = PathGet("Check SQLite integrity and schema version without revealing paths."),
                ["/api/v1/categories"] = new JsonObject
                {
                    ["get"] = OpGet("List all categories with linked expense counts."),
                    ["post"] = OpWrite("Create a new category (ReadWrite).", """{"type":"object","properties":{"title":{"type":"string","maxLength":20},"color":{"type":"string","maxLength":20},"iconPath":{"type":"string","maxLength":100}},"required":["title"]}""")
                },
                ["/api/v1/categories/{id}"] = new JsonObject
                {
                    ["put"] = OpWrite("Update an existing category (ReadWrite).", """{"type":"object","properties":{"title":{"type":"string","maxLength":20},"color":{"type":"string","maxLength":20},"iconPath":{"type":"string","maxLength":100}},"required":["title"]}""", hasId: true),
                    ["delete"] = OpDelete("Delete an unlinked category (Destructive, confirm=true required).")
                },
                ["/api/v1/expenses/day/{date}"] = PathGet("List expenses for a single date (YYYY-MM-DD)."),
                ["/api/v1/expenses/search"] = PathGet("Search expenses between startDate and endDate (inclusive)."),
                ["/api/v1/expenses"] = new JsonObject
                {
                    ["post"] = OpWrite("Create a new expense (ReadWrite). Supports Idempotency-Key header.", """{"type":"object","properties":{"parentId":{"type":"integer"},"amount":{"type":["string","number"]},"note":{"type":"string","maxLength":100},"date":{"type":"string"},"idempotencyKey":{"type":"string"}},"required":["parentId","amount"]}""")
                },
                ["/api/v1/expenses/{id}"] = new JsonObject
                {
                    ["get"] = OpGet("Get a single expense by ID."),
                    ["put"] = OpWrite("Update an expense while preserving its original date (ReadWrite).", """{"type":"object","properties":{"parentId":{"type":"integer"},"amount":{"type":["string","number"]},"note":{"type":"string","maxLength":100}},"required":["parentId","amount"]}""", hasId: true),
                    ["delete"] = OpDelete("Delete an expense (Destructive, confirm=true required).")
                },
                ["/api/v1/summaries/day"] = PathGet("Daily spending total (query: date)."),
                ["/api/v1/summaries/month"] = PathGet("Monthly spending total and remaining budget (query: year, month, optional monthlyBudget)."),
                ["/api/v1/summaries/year"] = PathGet("Yearly breakdown by month and category (query: year)."),
                ["/api/v1/summaries/compare"] = PathGet("Compare two date ranges (query: periodAStart, periodAEnd, periodBStart, periodBEnd)."),
                ["/api/v1/summaries/years"] = PathGet("List available years with recorded expenses."),
                ["/api/v1/backups"] = new JsonObject
                {
                    ["post"] = OpWrite("Create a verified SQLite backup (ReadWrite).", """{"type":"object"}""")
                },
                ["/api/v1/backups/restore"] = new JsonObject
                {
                    ["post"] = OpWrite("Restore a backup file while retaining a safety backup (Destructive, confirm:true required).", """{"type":"object","properties":{"backupFileName":{"type":"string"},"confirm":{"type":"boolean"}},"required":["backupFileName","confirm"]}""")
                },
                ["/api/v1/commands/{commandName}"] = new JsonObject
                {
                    ["post"] = OpWrite("Execute any registered automation command by name.", """{"type":"object"}""")
                }
            }
        };

        return doc.ToJsonString();
    }

    private static JsonObject PathGet(string summary, bool secured = true) => new()
    {
        ["get"] = OpGet(summary, secured)
    };

    private static JsonObject OpGet(string summary, bool secured = true)
    {
        var op = new JsonObject
        {
            ["summary"] = summary,
            ["responses"] = StandardResponses()
        };
        if (!secured)
            op["security"] = new JsonArray();
        return op;
    }

    private static JsonObject OpWrite(string summary, string schemaJson, bool hasId = false)
    {
        var op = new JsonObject
        {
            ["summary"] = summary,
            ["requestBody"] = JsonBody(schemaJson),
            ["responses"] = StandardResponses()
        };
        if (hasId)
            op["parameters"] = IdParam();
        return op;
    }

    private static JsonObject OpDelete(string summary) => new()
    {
        ["summary"] = summary,
        ["parameters"] = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "id",
                ["in"] = "path",
                ["required"] = true,
                ["schema"] = new JsonObject { ["type"] = "integer" }
            },
            new JsonObject
            {
                ["name"] = "confirm",
                ["in"] = "query",
                ["required"] = true,
                ["schema"] = new JsonObject { ["type"] = "boolean" }
            }
        },
        ["responses"] = StandardResponses()
    };

    private static JsonArray IdParam() =>
    [
        new JsonObject
        {
            ["name"] = "id",
            ["in"] = "path",
            ["required"] = true,
            ["schema"] = new JsonObject { ["type"] = "integer" }
        }
    ];

    private static JsonObject JsonBody(string schemaJson) => new()
    {
        ["required"] = true,
        ["content"] = new JsonObject
        {
            ["application/json"] = new JsonObject
            {
                ["schema"] = JsonNode.Parse(schemaJson)
            }
        }
    };

    private static JsonObject StandardResponses() => new()
    {
        ["200"] = new JsonObject { ["description"] = "Success (ExecutionResult or JSON-RPC response)." },
        ["400"] = new JsonObject { ["description"] = "Validation error." },
        ["401"] = new JsonObject { ["description"] = "Missing or invalid API key." },
        ["403"] = new JsonObject { ["description"] = "Permission denied or confirmation required." },
        ["404"] = new JsonObject { ["description"] = "Not found." },
        ["409"] = new JsonObject { ["description"] = "Conflict (duplicate category, linked expenses, or idempotency conflict)." },
        ["429"] = new JsonObject { ["description"] = "Rate limit exceeded." }
    };
}
