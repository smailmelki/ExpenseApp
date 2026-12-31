using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ExpenseApp.Automation;
using ExpenseApp.Mcp;
using Xunit;

namespace ExpenseApp.Automation.Tests;

public class McpServerIntegrationTests
{
    private static readonly string[] ExpectedCoreTools =
    [
        "get_financial_summary",
        "get_day_expenses",
        "search_expenses",
        "get_yearly_breakdown",
        "compare_periods",
        "list_categories",
        "add_expense",
        "update_expense",
        "delete_expense",
        "create_category",
        "create_backup",
        "get_database_status"
    ];

    [Fact]
    public async Task InProcess_ProtocolHandshakeAndToolDiscovery()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadOnly, source: "mcp-test");
        var server = new McpServer(engine, TextReader.Null, TextWriter.Null, TextWriter.Null);

        string initResp = (await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""))!;
        using (var initDoc = JsonDocument.Parse(initResp))
        {
            Assert.Equal("2025-03-26", initDoc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        }

        // Notification must return null.
        string? notifResp = await server.HandleMessageAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Null(notifResp);

        string listResp = (await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""))!;
        using (var listDoc = JsonDocument.Parse(listResp))
        {
            var toolNames = listDoc.RootElement
                .GetProperty("result")
                .GetProperty("tools")
                .EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (string expected in ExpectedCoreTools)
            {
                Assert.Contains(expected, toolNames);
            }
        }

        string unknownMethod = (await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":3,"method":"unknown/op"}"""))!;
        using (var errDoc = JsonDocument.Parse(unknownMethod))
        {
            Assert.Equal(-32601, errDoc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }

        string badJson = (await server.HandleMessageAsync("{not-json"))!;
        using (var badDoc = JsonDocument.Parse(badJson))
        {
            Assert.Equal(-32700, badDoc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public async Task Subprocess_StdioJsonRpc_EnforcesScopeIdempotencyAndNoPathLeaks()
    {
        using var ws = new TempWorkspace();
        string mcpDll = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "ExpenseApp.Mcp.dll"));
        Assert.True(File.Exists(mcpDll), $"Expected MCP binary at {mcpDll}");

        // 1. Default scope (ReadOnly)
        var readOnlyLines = await RunMcpSessionAsync(
            mcpDll,
            ws,
            scope: null,
            requests:
            [
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"xunit","version":"1.0"}}}""",
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
                """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
                """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_categories","arguments":{}}}""",
                """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_database_status","arguments":{}}}""",
                """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"add_expense","arguments":{"parentId":1,"amount":"25.50"}}}"""
            ]);

        Assert.Equal(5, readOnlyLines.Count);
        foreach (string line in readOnlyLines)
        {
            Assert.DoesNotContain(ws.RootDir, line, StringComparison.OrdinalIgnoreCase);
        }

        var addDenied = ParseToolPayload(readOnlyLines[4]);
        Assert.True(addDenied.IsError);
        Assert.Equal(ErrorCodes.PermissionDenied, addDenied.Payload.GetProperty("errorCode").GetString());

        // 2. ReadWrite scope via MASROFI_MCP_SCOPE
        var rwLines = await RunMcpSessionAsync(
            mcpDll,
            ws,
            scope: "ReadWrite",
            requests:
            [
                """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"add_expense","arguments":{"parentId":1,"amount":"55.25","note":"تجربة MCP","date":"2026-07-01","idempotencyKey":"mcp-k1"}}}""",
                """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"add_expense","arguments":{"parentId":1,"amount":"55.25","note":"تجربة MCP","date":"2026-07-01","idempotencyKey":"mcp-k1"}}}""",
                """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_financial_summary","arguments":{"period":"month","year":2026,"month":7}}}""",
                """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"create_backup","arguments":{}}}"""
            ]);

        var added = ParseToolPayload(rwLines[0]);
        Assert.False(added.IsError);
        int expenseId = added.Payload.GetProperty("data").GetProperty("id").GetInt32();

        var replayed = ParseToolPayload(rwLines[1]);
        Assert.False(replayed.IsError);
        Assert.True(replayed.Payload.GetProperty("replayed").GetBoolean());
        Assert.Equal(expenseId, replayed.Payload.GetProperty("data").GetProperty("id").GetInt32());

        var summary = ParseToolPayload(rwLines[2]);
        Assert.False(summary.IsError);
        Assert.Equal(55.25m, summary.Payload.GetProperty("data").GetProperty("total").GetDecimal());

        var backup = ParseToolPayload(rwLines[3]);
        Assert.False(backup.IsError);
        Assert.DoesNotContain(ws.RootDir, rwLines[3], StringComparison.OrdinalIgnoreCase);

        // 3. Destructive scope requires confirm: true
        var destLines = await RunMcpSessionAsync(
            mcpDll,
            ws,
            scope: "Destructive",
            requests:
            [
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "tools/call",
                    @params = new { name = "delete_expense", arguments = new { id = expenseId } }
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id = 2,
                    method = "tools/call",
                    @params = new { name = "delete_expense", arguments = new { id = expenseId, confirm = true } }
                })
            ]);

        var delNoConfirm = ParseToolPayload(destLines[0]);
        Assert.True(delNoConfirm.IsError);
        Assert.Equal(ErrorCodes.ConfirmationRequired, delNoConfirm.Payload.GetProperty("errorCode").GetString());

        var delConfirmed = ParseToolPayload(destLines[1]);
        Assert.False(delConfirmed.IsError);
    }

    private static (bool IsError, JsonElement Payload) ParseToolPayload(string rpcLine)
    {
        using var doc = JsonDocument.Parse(rpcLine);
        var result = doc.RootElement.GetProperty("result");
        bool isError = result.GetProperty("isError").GetBoolean();
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var payloadDoc = JsonDocument.Parse(text);
        return (isError, payloadDoc.RootElement.Clone());
    }

    private static async Task<List<string>> RunMcpSessionAsync(
        string mcpDll,
        TempWorkspace ws,
        string? scope,
        IEnumerable<string> requests)
    {
        var psi = new ProcessStartInfo("dotnet", $"\"{mcpDll}\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        psi.Environment["MASROFI_DB_PATH"] = ws.DbPath;
        psi.Environment["MASROFI_AUTOMATION_DB_PATH"] = ws.AutomationDbPath;
        psi.Environment["MASROFI_BACKUP_DIR"] = ws.BackupDir;
        psi.Environment["MASROFI_SETTINGS_PATH"] = ws.SettingsPath;
        if (scope != null)
            psi.Environment["MASROFI_MCP_SCOPE"] = scope;
        else
            psi.Environment.Remove("MASROFI_MCP_SCOPE");

        using var proc = Process.Start(psi)!;
        foreach (string req in requests)
        {
            await proc.StandardInput.WriteLineAsync(req);
        }
        proc.StandardInput.Close();

        var lines = new List<string>();
        while (await proc.StandardOutput.ReadLineAsync() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                lines.Add(line);
        }

        string stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        Assert.True(proc.ExitCode == 0, $"MCP process exited with {proc.ExitCode}. stderr: {stderr}");
        return lines;
    }
}
