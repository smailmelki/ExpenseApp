using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExpenseApp.Mcp;

namespace ExpenseApp.Automation.Http;

public sealed class AutomationHttpOptions
{
    public string BindHost { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 5177;
    public bool AllowLan { get; init; } = false;
    public int RateLimitPerMinute { get; init; } = 120;
    public int MaxRequestBodyBytes { get; init; } = 1024 * 1024; // 1 MB
    public int MaxHeaderBytes { get; init; } = 16 * 1024; // 16 KB
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public IReadOnlyList<ApiKeyEntry> ApiKeys { get; init; } = [];
    public required AutomationOptions BaseAutomationOptions { get; init; }
}

/// <summary>
/// Self-contained HTTP/1.1 server exposing REST API + OpenAPI 3.0 + MCP Streamable HTTP (/mcp).
/// Runs identically on net10.0, Windows (MAUI), and Android (MAUI) using TcpListener — zero ASP.NET dependency.
/// </summary>
public sealed class EmbeddedAutomationServer : IAsyncDisposable
{
    private static readonly HashSet<string> MutatingCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "expense.create",
        "expense.update",
        "expense.delete",
        "category.create",
        "category.update",
        "category.delete",
        "backup.restore"
    };

    private readonly AutomationHttpOptions _options;
    private readonly ApiKeyAuthenticator _auth;
    private readonly SlidingWindowRateLimiter _rateLimiter;
    private readonly CommandRegistry _registry = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public int ListeningPort { get; private set; }
    public bool IsRunning => _listener != null && _cts is { IsCancellationRequested: false };
    public string BindAddress { get; private set; } = "127.0.0.1";

    /// <summary>
    /// Fired when an AI/HTTP client successfully modifies expenses, categories, or restores a backup.
    /// </summary>
    public event Action<string>? DataChanged;

    public EmbeddedAutomationServer(AutomationHttpOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _auth = new ApiKeyAuthenticator(options.ApiKeys);
        _rateLimiter = new SlidingWindowRateLimiter(options.RateLimitPerMinute);
    }

    public void Start()
    {
        if (IsRunning)
            return;

        IPAddress ip = ResolveBindAddress(_options.BindHost, _options.AllowLan);
        BindAddress = ip.ToString();
        _listener = new TcpListener(ip, _options.Port);
        _listener.Start();
        ListeningPort = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, token), token);
    }

    public async Task StopAsync()
    {
        if (_cts == null)
            return;

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }
        catch { }

        try
        {
            _listener?.Stop();
        }
        catch { }

        if (_acceptLoop != null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        _cts.Dispose();
        _cts = null;
        _listener = null;
        _acceptLoop = null;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private static IPAddress ResolveBindAddress(string host, bool allowLan)
    {
        if (string.IsNullOrWhiteSpace(host) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return IPAddress.Loopback;

        if (!IPAddress.TryParse(host, out IPAddress? parsed))
            throw new ArgumentException($"Invalid bind host IP address: '{host}'.", nameof(host));

        if (!IPAddress.IsLoopback(parsed) && !allowLan)
        {
            throw new InvalidOperationException(
                "Binding to a non-loopback address requires explicit AllowLan=true.");
        }

        return parsed;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using (client)
        {
            client.NoDelay = true;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            timeoutCts.CancelAfter(_options.RequestTimeout);
            CancellationToken ct = timeoutCts.Token;

            NetworkStream stream = client.GetStream();
            string clientIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";

            try
            {
                var req = await ReadHttpRequestAsync(stream, _options.MaxHeaderBytes, _options.MaxRequestBodyBytes, ct).ConfigureAwait(false);
                if (req == null)
                    return;

                if (req.ErrorStatus != 0)
                {
                    await WriteJsonAsync(stream, req.ErrorStatus, "Error",
                        JsonSerializer.Serialize(ExecutionResult.Fail(ErrorCodes.ValidationError, req.ErrorMessage ?? "Bad request."), ExecutionResult.JsonOptions),
                        ct).ConfigureAwait(false);
                    return;
                }

                await DispatchRequestAsync(stream, req, clientIp, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ignore client timeout/shutdown.
            }
            catch
            {
                try
                {
                    await WriteJsonAsync(stream, 500, "Internal Server Error",
                        JsonSerializer.Serialize(ExecutionResult.Fail(ErrorCodes.InternalError, "Internal server error."), ExecutionResult.JsonOptions),
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch { }
            }
        }
    }

    private async Task DispatchRequestAsync(NetworkStream stream, ParsedHttpRequest req, string clientIp, CancellationToken ct)
    {
        string path = req.Path;
        string method = req.Method;

        // Public liveness check (no secrets, no paths).
        if (method == "GET" && path == "/health")
        {
            string body = JsonSerializer.Serialize(new
            {
                status = "ok",
                appVersion = AutomationOptions.AppVersion,
                mcpEndpoint = "/mcp",
                openApi = "/openapi.json"
            }, ExecutionResult.JsonOptions);
            await WriteJsonAsync(stream, 200, "OK", body, ct).ConfigureAwait(false);
            return;
        }

        // OpenAPI 3.0.3 schema (no secrets, no paths).
        if (method == "GET" && path == "/openapi.json")
        {
            string hostHeader = req.Headers.TryGetValue("host", out string? h) && !string.IsNullOrWhiteSpace(h)
                ? h
                : $"{BindAddress}:{ListeningPort}";
            string spec = OpenApiSpecBuilder.BuildJson($"http://{hostHeader}");
            await WriteJsonAsync(stream, 200, "OK", spec, ct).ConfigureAwait(false);
            return;
        }

        // Rate limiting for all API and MCP routes.
        if (!_rateLimiter.TryAcquire(clientIp, out int retryAfter))
        {
            await WriteJsonAsync(stream, 429, "Too Many Requests",
                JsonSerializer.Serialize(ExecutionResult.Fail(ErrorCodes.ConcurrencyBusy, "Rate limit exceeded."), ExecutionResult.JsonOptions),
                ct,
                extraHeaders: new Dictionary<string, string> { ["Retry-After"] = retryAfter.ToString() }).ConfigureAwait(false);
            return;
        }

        // Fail-closed authentication.
        if (!_auth.TryAuthenticate(req.Headers, out PermissionScope grantedScope))
        {
            await WriteJsonAsync(stream, 401, "Unauthorized",
                JsonSerializer.Serialize(ExecutionResult.Fail(ErrorCodes.PermissionDenied, "Valid API key required (Authorization: Bearer <key> or X-Api-Key)."), ExecutionResult.JsonOptions),
                ct,
                extraHeaders: new Dictionary<string, string> { ["WWW-Authenticate"] = "Bearer" }).ConfigureAwait(false);
            return;
        }

        // Create a per-request engine strictly capped to the caller key's PermissionScope.
        var engine = CreateScopedEngine(grantedScope, clientSource: path == "/mcp" ? "mcp-http" : "api-http");

        // MCP Streamable HTTP endpoint.
        if (path == "/mcp")
        {
            if (method == "GET")
            {
                await WriteJsonAsync(stream, 405, "Method Not Allowed",
                    """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Use POST /mcp for JSON-RPC requests."}}""",
                    ct).ConfigureAwait(false);
                return;
            }
            if (method == "DELETE")
            {
                await WriteResponseAsync(stream, 204, "No Content", "application/json", [], ct).ConfigureAwait(false);
                return;
            }
            if (method != "POST")
            {
                await WriteJsonAsync(stream, 405, "Method Not Allowed",
                    """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Method not allowed."}}""",
                    ct).ConfigureAwait(false);
                return;
            }

            await HandleMcpPostAsync(stream, engine, req.Body, ct).ConfigureAwait(false);
            return;
        }

        // REST API v1 routes.
        var (status, reason, result) = await RouteRestAsync(engine, method, path, req.Query, req.Headers, req.Body, ct).ConfigureAwait(false);
        string json = JsonSerializer.Serialize(result, ExecutionResult.JsonOptions);
        await WriteJsonAsync(stream, status, reason, json, ct).ConfigureAwait(false);
    }

    private async Task HandleMcpPostAsync(NetworkStream stream, AutomationEngine engine, string body, CancellationToken ct)
    {
        var server = new McpServer(engine, TextReader.Null, TextWriter.Null, TextWriter.Null);
        string? trimmed = body.TrimStart('\uFEFF').Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            await WriteJsonAsync(stream, 400, "Bad Request",
                """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":"Empty request body."}}""",
                ct).ConfigureAwait(false);
            return;
        }

        // Track mutations triggered via tools/call.
        bool isToolCall = trimmed.Contains("\"tools/call\"", StringComparison.Ordinal);
        string? response = await server.HandleMessageAsync(trimmed, ct).ConfigureAwait(false);

        if (isToolCall && response != null && response.Contains("\\u0022success\\u0022:true", StringComparison.Ordinal))
        {
            NotifyIfMutated(trimmed);
        }
        else if (isToolCall && response != null && response.Contains("\"isError\":false", StringComparison.Ordinal))
        {
            NotifyIfMutated(trimmed);
        }

        if (response == null)
        {
            await WriteResponseAsync(stream, 202, "Accepted", "application/json", [], ct).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(stream, 200, "OK", response, ct).ConfigureAwait(false);
    }

    private void NotifyIfMutated(string rpcJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rpcJson);
            if (doc.RootElement.TryGetProperty("params", out var p) &&
                p.TryGetProperty("name", out var n) &&
                n.ValueKind == JsonValueKind.String)
            {
                string toolName = n.GetString()!;
                if (McpToolCatalog.TryGet(toolName, out var tool) && MutatingCommands.Contains(tool.MappedCommand))
                {
                    DataChanged?.Invoke(tool.MappedCommand);
                }
            }
        }
        catch { }
    }

    private async Task<(int Status, string Reason, ExecutionResult Result)> RouteRestAsync(
        AutomationEngine engine,
        string method,
        string path,
        IReadOnlyDictionary<string, string> query,
        IReadOnlyDictionary<string, string> headers,
        string body,
        CancellationToken ct)
    {
        if (method == "GET" && path == "/api/v1/commands")
        {
            var commands = _registry.GetAll().Select(c => new
            {
                name = c.Name,
                category = c.Category,
                requiredScope = c.RequiredScope.ToString(),
                requiresConfirmation = c.RequiresConfirmation,
                description = c.Description
            }).ToList();
            return (200, "OK", ExecutionResult.Ok(commands, command: "list-commands"));
        }

        if (method == "GET" && path == "/api/v1/app/status")
            return await ExecuteAndMapAsync(engine, "app.status", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "GET" && path == "/api/v1/app/settings")
            return await ExecuteAndMapAsync(engine, "app.settings", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "GET" && path == "/api/v1/database/status")
            return await ExecuteAndMapAsync(engine, "database.status", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "GET" && path == "/api/v1/categories")
            return await ExecuteAndMapAsync(engine, "category.list", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "POST" && path == "/api/v1/categories")
            return await ExecuteBodyAsync(engine, "category.create", body, null, headers, ct).ConfigureAwait(false);

        if (TryMatchIntSegment(path, "/api/v1/categories/", out int catId))
        {
            if (method == "PUT")
                return await ExecuteBodyAsync(engine, "category.update", body, o => o["id"] = catId, headers, ct).ConfigureAwait(false);
            if (method == "DELETE")
            {
                bool confirm = IsConfirmTrue(query);
                return await ExecuteAndMapAsync(engine, "category.delete", JsonNode.Parse(JsonSerializer.Serialize(new { id = catId, confirm }))!.AsObject(), ct).ConfigureAwait(false);
            }
        }

        if (method == "GET" && path.StartsWith("/api/v1/expenses/day/", StringComparison.OrdinalIgnoreCase))
        {
            string date = path["/api/v1/expenses/day/".Length..];
            return await ExecuteAndMapAsync(engine, "expense.list_by_day", new JsonObject { ["date"] = date }, ct).ConfigureAwait(false);
        }

        if (method == "GET" && path == "/api/v1/expenses/search")
        {
            var obj = new JsonObject();
            if (query.TryGetValue("startDate", out string? s)) obj["startDate"] = s;
            if (query.TryGetValue("endDate", out string? e)) obj["endDate"] = e;
            return await ExecuteAndMapAsync(engine, "expense.search", obj, ct).ConfigureAwait(false);
        }

        if (method == "POST" && path == "/api/v1/expenses")
        {
            return await ExecuteBodyAsync(engine, "expense.create", body, o =>
            {
                if (!o.ContainsKey("idempotencyKey") && headers.TryGetValue("idempotency-key", out string? idem) && !string.IsNullOrWhiteSpace(idem))
                    o["idempotencyKey"] = idem.Trim();
            }, headers, ct).ConfigureAwait(false);
        }

        if (TryMatchIntSegment(path, "/api/v1/expenses/", out int expId))
        {
            if (method == "GET")
                return await ExecuteAndMapAsync(engine, "expense.get", new JsonObject { ["id"] = expId }, ct).ConfigureAwait(false);
            if (method == "PUT")
                return await ExecuteBodyAsync(engine, "expense.update", body, o => o["id"] = expId, headers, ct).ConfigureAwait(false);
            if (method == "DELETE")
            {
                bool confirm = IsConfirmTrue(query);
                return await ExecuteAndMapAsync(engine, "expense.delete", new JsonObject { ["id"] = expId, ["confirm"] = confirm }, ct).ConfigureAwait(false);
            }
        }

        if (method == "GET" && path == "/api/v1/summaries/day")
        {
            var obj = new JsonObject();
            if (query.TryGetValue("date", out string? d)) obj["date"] = d;
            return await ExecuteAndMapAsync(engine, "summary.day", obj, ct).ConfigureAwait(false);
        }

        if (method == "GET" && path == "/api/v1/summaries/month")
        {
            var obj = new JsonObject();
            if (query.TryGetValue("year", out string? y) && int.TryParse(y, out int yi)) obj["year"] = yi;
            if (query.TryGetValue("month", out string? m) && int.TryParse(m, out int mi)) obj["month"] = mi;
            if (query.TryGetValue("monthlyBudget", out string? b)) obj["monthlyBudget"] = b;
            return await ExecuteAndMapAsync(engine, "summary.month", obj, ct).ConfigureAwait(false);
        }

        if (method == "GET" && path == "/api/v1/summaries/year")
        {
            var obj = new JsonObject();
            if (query.TryGetValue("year", out string? y) && int.TryParse(y, out int yi)) obj["year"] = yi;
            return await ExecuteAndMapAsync(engine, "summary.year", obj, ct).ConfigureAwait(false);
        }

        if (method == "GET" && path == "/api/v1/summaries/compare")
        {
            var obj = new JsonObject();
            foreach (string k in new[] { "periodAStart", "periodAEnd", "periodBStart", "periodBEnd" })
            {
                if (query.TryGetValue(k, out string? v))
                    obj[k] = v;
            }
            return await ExecuteAndMapAsync(engine, "summary.compare_periods", obj, ct).ConfigureAwait(false);
        }

        if (method == "GET" && path == "/api/v1/summaries/years")
            return await ExecuteAndMapAsync(engine, "summary.available_years", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "POST" && path == "/api/v1/backups")
            return await ExecuteAndMapAsync(engine, "backup.create", EmptyObject(), ct).ConfigureAwait(false);

        if (method == "POST" && path == "/api/v1/backups/restore")
            return await ExecuteBodyAsync(engine, "backup.restore", body, null, headers, ct).ConfigureAwait(false);

        if (method == "POST" && path.StartsWith("/api/v1/commands/", StringComparison.OrdinalIgnoreCase))
        {
            string cmdName = path["/api/v1/commands/".Length..];
            return await ExecuteBodyAsync(engine, cmdName, body, null, headers, ct).ConfigureAwait(false);
        }

        return (404, "Not Found", ExecutionResult.Fail(ErrorCodes.NotFound, "Endpoint not found."));
    }

    private async Task<(int Status, string Reason, ExecutionResult Result)> ExecuteBodyAsync(
        AutomationEngine engine,
        string commandName,
        string body,
        Action<JsonObject>? enrich,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken ct)
    {
        JsonObject obj;
        if (string.IsNullOrWhiteSpace(body))
        {
            obj = new JsonObject();
        }
        else
        {
            try
            {
                var node = JsonNode.Parse(body.TrimStart('\uFEFF'));
                if (node is not JsonObject parsed)
                    return (400, "Bad Request", ExecutionResult.Fail(ErrorCodes.ValidationError, "Request body must be a JSON object.", commandName));
                obj = parsed;
            }
            catch
            {
                return (400, "Bad Request", ExecutionResult.Fail(ErrorCodes.ValidationError, "Invalid JSON request body.", commandName));
            }
        }

        enrich?.Invoke(obj);
        return await ExecuteAndMapAsync(engine, commandName, obj, ct).ConfigureAwait(false);
    }

    private async Task<(int Status, string Reason, ExecutionResult Result)> ExecuteAndMapAsync(
        AutomationEngine engine,
        string commandName,
        JsonObject argsObj,
        CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(argsObj.ToJsonString());
        var result = await engine.ExecuteAsync(commandName, doc.RootElement, ct).ConfigureAwait(false);

        if (result.Success && MutatingCommands.Contains(commandName) && !result.Replayed)
        {
            try { DataChanged?.Invoke(commandName); } catch { }
        }

        if (result.Success)
        {
            bool isCreated = commandName is "expense.create" or "category.create" or "backup.create" && !result.Replayed;
            return isCreated ? (201, "Created", result) : (200, "OK", result);
        }

        return MapErrorStatus(result);
    }

    private static (int Status, string Reason, ExecutionResult Result) MapErrorStatus(ExecutionResult result) =>
        result.ErrorCode switch
        {
            ErrorCodes.ValidationError or ErrorCodes.InvalidBackupFile => (400, "Bad Request", result),
            ErrorCodes.PermissionDenied or ErrorCodes.ConfirmationRequired => (403, "Forbidden", result),
            ErrorCodes.NotFound or ErrorCodes.UnknownCommand or ErrorCodes.DatabaseNotFound => (404, "Not Found", result),
            ErrorCodes.DuplicateCategory or ErrorCodes.CategoryHasExpenses or ErrorCodes.IdempotencyConflict => (409, "Conflict", result),
            ErrorCodes.ConcurrencyBusy or ErrorCodes.SettingsUnavailable or ErrorCodes.DatabaseUnavailable => (503, "Service Unavailable", result),
            _ => (500, "Internal Server Error", result)
        };

    private AutomationEngine CreateScopedEngine(PermissionScope grantedScope, string clientSource)
    {
        var b = _options.BaseAutomationOptions;
        var scoped = new AutomationOptions
        {
            DatabasePath = b.DatabasePath,
            AutomationDatabasePath = b.AutomationDatabasePath,
            BackupDirectory = b.BackupDirectory,
            SettingsBridgePath = b.SettingsBridgePath,
            Scope = grantedScope,
            SqliteBusyTimeoutMs = b.SqliteBusyTimeoutMs,
            LockTimeout = b.LockTimeout,
            UnknownCategoryTitle = b.UnknownCategoryTitle,
            AllowExternalBackupPaths = false, // Always confined for HTTP/MCP clients.
            ClientSource = clientSource
        };
        return new AutomationEngine(scoped);
    }

    private static JsonObject EmptyObject() => new();

    private static bool TryMatchIntSegment(string path, string prefix, out int id)
    {
        id = 0;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string rest = path[prefix.Length..];
        if (rest.Contains('/'))
            return false;

        return int.TryParse(rest, out id) && id > 0;
    }

    private static bool IsConfirmTrue(IReadOnlyDictionary<string, string> query) =>
        query.TryGetValue("confirm", out string? c) &&
        string.Equals(c, "true", StringComparison.OrdinalIgnoreCase);

    // ─── Minimal safe HTTP/1.1 parser & writer ──────────────────────────────────

    private sealed record ParsedHttpRequest(
        string Method,
        string Path,
        Dictionary<string, string> Query,
        Dictionary<string, string> Headers,
        string Body,
        int ErrorStatus = 0,
        string? ErrorMessage = null);

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(
        NetworkStream stream,
        int maxHeaderBytes,
        int maxBodyBytes,
        CancellationToken ct)
    {
        var headerBuf = new List<byte>(1024);
        var singleByte = new byte[1];
        int matchState = 0;

        while (true)
        {
            int read = await stream.ReadAsync(singleByte, ct).ConfigureAwait(false);
            if (read == 0)
                return null;

            byte b = singleByte[0];
            headerBuf.Add(b);
            if (headerBuf.Count > maxHeaderBytes)
                return new ParsedHttpRequest("", "", [], [], "", 431, "Request headers too large.");

            // Detect \r\n\r\n
            matchState = (matchState, b) switch
            {
                (0, (byte)'\r') => 1,
                (1, (byte)'\n') => 2,
                (2, (byte)'\r') => 3,
                (3, (byte)'\n') => 4,
                (_, (byte)'\r') => 1,
                _ => 0
            };

            if (matchState == 4)
                break;
        }

        string headerText = Encoding.ASCII.GetString(headerBuf.ToArray());
        string[] lines = headerText.Split(["\r\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return null;

        string[] requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
            return new ParsedHttpRequest("", "", [], [], "", 400, "Malformed HTTP request line.");

        string method = requestLine[0].ToUpperInvariant();
        string rawTarget = requestLine[1];
        string path = rawTarget;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        int qIdx = rawTarget.IndexOf('?');
        if (qIdx >= 0)
        {
            path = rawTarget[..qIdx];
            string rawQuery = rawTarget[(qIdx + 1)..];
            foreach (string pair in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0)
                {
                    string k = Uri.UnescapeDataString(pair[..eq].Replace('+', ' '));
                    string v = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
                    query[k] = v;
                }
            }
        }

        path = Uri.UnescapeDataString(path);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                string name = lines[i][..colon].Trim();
                string value = lines[i][(colon + 1)..].Trim();
                headers[name] = value;
            }
        }

        int contentLength = 0;
        if (headers.TryGetValue("content-length", out string? clRaw))
        {
            if (!int.TryParse(clRaw, out contentLength) || contentLength < 0)
                return new ParsedHttpRequest("", "", [], [], "", 400, "Invalid Content-Length header.");
            if (contentLength > maxBodyBytes)
                return new ParsedHttpRequest("", "", [], [], "", 413, "Request body exceeds limit.");
        }

        string body = string.Empty;
        if (contentLength > 0)
        {
            byte[] bodyBytes = new byte[contentLength];
            int offset = 0;
            while (offset < contentLength)
            {
                int read = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), ct).ConfigureAwait(false);
                if (read == 0)
                    return new ParsedHttpRequest("", "", [], [], "", 400, "Unexpected end of request body.");
                offset += read;
            }

            body = Encoding.UTF8.GetString(bodyBytes);
        }

        return new ParsedHttpRequest(method, path, query, headers, body);
    }

    private static Task WriteJsonAsync(
        NetworkStream stream,
        int statusCode,
        string reasonPhrase,
        string jsonBody,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? extraHeaders = null)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
        return WriteResponseAsync(stream, statusCode, reasonPhrase, "application/json; charset=utf-8", bytes, ct, extraHeaders);
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reasonPhrase,
        string contentType,
        byte[] bodyBytes,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? extraHeaders = null)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {statusCode} {reasonPhrase}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append($"Content-Length: {bodyBytes.Length}\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("Connection: close\r\n");
        if (extraHeaders != null)
        {
            foreach (var kvp in extraHeaders)
                sb.Append($"{kvp.Key}: {kvp.Value}\r\n");
        }
        sb.Append("\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        if (bodyBytes.Length > 0)
            await stream.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
