using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExpenseApp.Automation.Http;
using Xunit;

namespace ExpenseApp.Automation.Tests;

public class HttpServerIntegrationTests
{
    private const string RoKey = "msk_test_readonly_00000000000000000001";
    private const string RwKey = "msk_test_readwrite_0000000000000000002";
    private const string DestKey = "msk_test_destructive_00000000000000003";

    private static EmbeddedAutomationServer StartTestServer(TempWorkspace ws, int rateLimit = 120)
    {
        var server = new EmbeddedAutomationServer(new AutomationHttpOptions
        {
            BindHost = "127.0.0.1",
            Port = 0, // Ephemeral port for parallel-safe testing.
            AllowLan = false,
            RateLimitPerMinute = rateLimit,
            ApiKeys =
            [
                new ApiKeyEntry(RoKey, PermissionScope.ReadOnly),
                new ApiKeyEntry(RwKey, PermissionScope.ReadWrite),
                new ApiKeyEntry(DestKey, PermissionScope.Destructive)
            ],
            BaseAutomationOptions = ws.CreateOptions(PermissionScope.ReadOnly, "http-test")
        });
        server.Start();
        return server;
    }

    [Fact]
    public void NonLoopbackBind_WithoutAllowLan_IsRejected()
    {
        using var ws = new TempWorkspace();
        var server = new EmbeddedAutomationServer(new AutomationHttpOptions
        {
            BindHost = "0.0.0.0",
            Port = 0,
            AllowLan = false,
            ApiKeys = [new ApiKeyEntry(RoKey, PermissionScope.ReadOnly)],
            BaseAutomationOptions = ws.CreateOptions()
        });

        Assert.Throws<InvalidOperationException>(() => server.Start());
    }

    [Fact]
    public async Task RestAndMcpHttp_EnforceAuthScopesIdempotencyConfirmAndNoPathLeaks()
    {
        using var ws = new TempWorkspace();
        await File.WriteAllTextAsync(ws.SettingsPath, """{"monthlyBudget":"1000","currency":"د.ج","language":"ar"}""");

        await using var server = StartTestServer(ws);
        var mutatedCommands = new List<string>();
        server.DataChanged += cmd => mutatedCommands.Add(cmd);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.ListeningPort}") };

        // 1. Public health & OpenAPI
        var health = await http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var openApi = await http.GetStringAsync("/openapi.json");
        Assert.Contains("\"openapi\":\"3.0.3\"", openApi);
        Assert.DoesNotContain(ws.RootDir, openApi, StringComparison.OrdinalIgnoreCase);

        // 2. Auth required
        var unauth = await http.GetAsync("/api/v1/categories");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 3. ReadOnly key reads OK, cannot write
        var roList = await SendAsync(http, HttpMethod.Get, "/api/v1/categories", RoKey);
        Assert.Equal(HttpStatusCode.OK, roList.StatusCode);

        var roCreate = await SendJsonAsync(http, HttpMethod.Post, "/api/v1/expenses", RoKey, """{"parentId":1,"amount":"25.50"}""");
        Assert.Equal(HttpStatusCode.Forbidden, roCreate.StatusCode);

        // 4. ReadWrite key creates (201) with Idempotency-Key header, replays (200 replayed:true), updates preserving date
        using (var req1 = BuildJsonRequest(HttpMethod.Post, "/api/v1/expenses", RwKey, """{"parentId":1,"amount":"25.50","note":"غداء HTTP","date":"2026-10-10"}"""))
        {
            req1.Headers.Add("Idempotency-Key", "http-idem-1");
            var res1 = await http.SendAsync(req1);
            Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
            string json1 = await res1.Content.ReadAsStringAsync();
            Assert.DoesNotContain(ws.RootDir, json1, StringComparison.OrdinalIgnoreCase);
            using var doc1 = JsonDocument.Parse(json1);
            int id = doc1.RootElement.GetProperty("data").GetProperty("id").GetInt32();

            using var req2 = BuildJsonRequest(HttpMethod.Post, "/api/v1/expenses", RwKey, """{"parentId":1,"amount":"25.50","note":"غداء HTTP","date":"2026-10-10"}""");
            req2.Headers.Add("Idempotency-Key", "http-idem-1");
            var res2 = await http.SendAsync(req2);
            Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
            using var doc2 = JsonDocument.Parse(await res2.Content.ReadAsStringAsync());
            Assert.True(doc2.RootElement.GetProperty("replayed").GetBoolean());
            Assert.Equal(id, doc2.RootElement.GetProperty("data").GetProperty("id").GetInt32());

            var updateRes = await SendJsonAsync(http, HttpMethod.Put, $"/api/v1/expenses/{id}", RwKey, """{"parentId":1,"amount":"30.00","note":"معدل"}""");
            Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);
            using var updDoc = JsonDocument.Parse(await updateRes.Content.ReadAsStringAsync());
            Assert.Equal("2026-10-10T00:00:00", updDoc.RootElement.GetProperty("data").GetProperty("date").GetString());

            // RW cannot delete
            var rwDel = await SendAsync(http, HttpMethod.Delete, $"/api/v1/expenses/{id}?confirm=true", RwKey);
            Assert.Equal(HttpStatusCode.Forbidden, rwDel.StatusCode);

            // Destructive without confirm=true -> 403
            var destNoConfirm = await SendAsync(http, HttpMethod.Delete, $"/api/v1/expenses/{id}", DestKey);
            Assert.Equal(HttpStatusCode.Forbidden, destNoConfirm.StatusCode);

            // Destructive with confirm=true -> 200
            var destOk = await SendAsync(http, HttpMethod.Delete, $"/api/v1/expenses/{id}?confirm=true", DestKey);
            Assert.Equal(HttpStatusCode.OK, destOk.StatusCode);
        }

        // 5. Summary month reflects settings bridge budget
        var summaryRes = await SendAsync(http, HttpMethod.Get, "/api/v1/summaries/month?year=2026&month=10", RoKey);
        Assert.Equal(HttpStatusCode.OK, summaryRes.StatusCode);
        using (var sumDoc = JsonDocument.Parse(await summaryRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1000m, sumDoc.RootElement.GetProperty("data").GetProperty("monthlyBudget").GetDecimal());
        }

        // 6. MCP Streamable HTTP protocol
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await SendAsync(http, HttpMethod.Get, "/mcp", RoKey)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(http, HttpMethod.Delete, "/mcp", RoKey)).StatusCode);

        var notifRes = await SendJsonAsync(http, HttpMethod.Post, "/mcp", RoKey, """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Equal(HttpStatusCode.Accepted, notifRes.StatusCode);

        var mcpInit = await SendJsonAsync(http, HttpMethod.Post, "/mcp", RoKey, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"http-test","version":"1.0"}}}""");
        Assert.Equal(HttpStatusCode.OK, mcpInit.StatusCode);

        var mcpWriteDenied = await SendJsonAsync(http, HttpMethod.Post, "/mcp", RoKey, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"add_expense","arguments":{"parentId":1,"amount":"10"}}}""");
        Assert.Equal(HttpStatusCode.OK, mcpWriteDenied.StatusCode);
        using (var deniedDoc = JsonDocument.Parse(await mcpWriteDenied.Content.ReadAsStringAsync()))
        {
            Assert.True(deniedDoc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
        }

        var mcpWriteOk = await SendJsonAsync(http, HttpMethod.Post, "/mcp", RwKey, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"add_expense","arguments":{"parentId":1,"amount":"10.25","note":"MCP HTTP"}}}""");
        Assert.Equal(HttpStatusCode.OK, mcpWriteOk.StatusCode);
        string mcpWriteBody = await mcpWriteOk.Content.ReadAsStringAsync();
        Assert.DoesNotContain(ws.RootDir, mcpWriteBody, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("expense.create", mutatedCommands);
        Assert.Contains("expense.update", mutatedCommands);
        Assert.Contains("expense.delete", mutatedCommands);
    }

    [Fact]
    public async Task RateLimiter_Returns429WhenExceeded()
    {
        using var ws = new TempWorkspace();
        await using var server = StartTestServer(ws, rateLimit: 2);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.ListeningPort}") };

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(http, HttpMethod.Get, "/api/v1/categories", RoKey)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(http, HttpMethod.Get, "/api/v1/categories", RoKey)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendAsync(http, HttpMethod.Get, "/api/v1/categories", RoKey)).StatusCode);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string path, string key)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return http.SendAsync(req);
    }

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient http, HttpMethod method, string path, string key, string json)
    {
        return http.SendAsync(BuildJsonRequest(method, path, key, json));
    }

    private static HttpRequestMessage BuildJsonRequest(HttpMethod method, string path, string key, string json)
    {
        var req = new HttpRequestMessage(method, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("X-Api-Key", key);
        return req;
    }
}
