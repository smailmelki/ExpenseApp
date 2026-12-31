using System.Text.Json;
using System.Text.Json.Nodes;
using ExpenseApp.Automation;

namespace ExpenseApp.Mcp;

/// <summary>
/// Lightweight Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio.
/// Never writes diagnostics to stdout and never exposes internal paths or raw SQL errors.
/// </summary>
public sealed class McpServer
{
    private const string ServerName = "masrofi-mcp";
    private const string DefaultProtocolVersion = "2024-11-05";
    private static readonly string[] SupportedProtocolVersions = ["2025-03-26", "2024-11-05"];

    private readonly AutomationEngine _engine;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;

    public McpServer(AutomationEngine engine, TextReader input, TextWriter output, TextWriter error)
    {
        _engine = engine;
        _input = input;
        _output = output;
        _error = error;
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line = await _input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            string? response = await HandleMessageAsync(line, cancellationToken).ConfigureAwait(false);
            if (response != null)
            {
                await _output.WriteLineAsync(response).ConfigureAwait(false);
                await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string rawJson, CancellationToken cancellationToken = default)
    {
        // Strip leading UTF-8 BOM (common when piping from Windows PowerShell 5.1).
        rawJson = rawJson.TrimStart('\uFEFF');

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch
        {
            return BuildErrorResponse(null, -32700, "Parse error.");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return BuildErrorResponse(null, -32600, "Invalid JSON-RPC request.");

            var root = doc.RootElement;
            bool hasId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind != JsonValueKind.Undefined;
            JsonNode? idNode = hasId ? JsonNode.Parse(idEl.GetRawText()) : null;

            if (!root.TryGetProperty("method", out var methodEl) || methodEl.ValueKind != JsonValueKind.String)
                return BuildErrorResponse(idNode, -32600, "Missing or invalid method.");

            string method = methodEl.GetString()!;
            JsonElement paramsEl = root.TryGetProperty("params", out var p)
                ? p
                : JsonDocument.Parse("{}").RootElement;

            // Notifications do not expect a response.
            if (!hasId || method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                return null;
            }

            try
            {
                return method switch
                {
                    "initialize" => HandleInitialize(idNode, paramsEl),
                    "ping" => BuildResultResponse(idNode, new JsonObject()),
                    "tools/list" => HandleToolsList(idNode),
                    "tools/call" => await HandleToolsCallAsync(idNode, paramsEl, cancellationToken).ConfigureAwait(false),
                    _ => BuildErrorResponse(idNode, -32601, $"Method '{method}' not found.")
                };
            }
            catch (Exception ex)
            {
                await _error.WriteLineAsync($"[{ServerName}] Error handling '{method}': {ex.GetType().Name}").ConfigureAwait(false);
                return BuildErrorResponse(idNode, -32603, "Internal server error.");
            }
        }
    }

    private string HandleInitialize(JsonNode? id, JsonElement paramsEl)
    {
        string requestedVersion = DefaultProtocolVersion;
        if (paramsEl.ValueKind == JsonValueKind.Object &&
            paramsEl.TryGetProperty("protocolVersion", out var verEl) &&
            verEl.ValueKind == JsonValueKind.String)
        {
            string? candidate = verEl.GetString();
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                requestedVersion = SupportedProtocolVersions.Contains(candidate, StringComparer.Ordinal)
                    ? candidate
                    : DefaultProtocolVersion;
            }
        }

        var result = new JsonObject
        {
            ["protocolVersion"] = requestedVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["listChanged"] = false
                }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = ServerName,
                ["version"] = AutomationOptions.AppVersion
            },
            ["instructions"] =
                $"Masrofi ExpenseApp MCP Server (active scope: {_engine.Permissions.ActiveScope}). " +
                "All financial totals are calculated with exact decimal precision inside ExpenseApp domain logic. " +
                "Destructive operations require Destructive scope and confirm: true."
        };

        return BuildResultResponse(id, result);
    }

    private static string HandleToolsList(JsonNode? id)
    {
        var toolsArray = new JsonArray();
        foreach (var tool in McpToolCatalog.All)
        {
            toolsArray.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = JsonNode.Parse(tool.InputSchemaJson),
                ["annotations"] = new JsonObject
                {
                    ["readOnlyHint"] = tool.RequiredScope == PermissionScope.ReadOnly,
                    ["destructiveHint"] = tool.DestructiveHint
                }
            });
        }

        return BuildResultResponse(id, new JsonObject { ["tools"] = toolsArray });
    }

    private async Task<string> HandleToolsCallAsync(JsonNode? id, JsonElement paramsEl, CancellationToken cancellationToken)
    {
        if (paramsEl.ValueKind != JsonValueKind.Object ||
            !paramsEl.TryGetProperty("name", out var nameEl) ||
            nameEl.ValueKind != JsonValueKind.String)
        {
            return BuildErrorResponse(id, -32602, "Tool call requires a string 'name' parameter.");
        }

        string toolName = nameEl.GetString()!;
        if (!McpToolCatalog.TryGet(toolName, out var tool))
        {
            return BuildErrorResponse(id, -32602, $"Unknown tool '{toolName}'.");
        }

        JsonElement args = paramsEl.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind != JsonValueKind.Null
            ? argsEl
            : JsonDocument.Parse("{}").RootElement;

        if (args.ValueKind != JsonValueKind.Object)
        {
            return BuildErrorResponse(id, -32602, "Tool 'arguments' must be a JSON object.");
        }

        var (commandName, mappedArgs) = McpToolCatalog.MapInvocation(tool, args);
        ExecutionResult execResult = await _engine.ExecuteAsync(commandName, mappedArgs, cancellationToken).ConfigureAwait(false);

        string payloadJson = JsonSerializer.Serialize(execResult, ExecutionResult.JsonOptions);
        var resultObj = new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = payloadJson
                }
            },
            ["isError"] = !execResult.Success
        };

        return BuildResultResponse(id, resultObj);
    }

    private static string BuildResultResponse(JsonNode? id, JsonNode result)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result
        };
        return obj.ToJsonString();
    }

    private static string BuildErrorResponse(JsonNode? id, int code, string message)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = ErrorSanitizer.SanitizeMessage(message)
            }
        };
        return obj.ToJsonString();
    }
}
