using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ExpenseApp.Automation;
using ExpenseApp.Automation.Http;
using ExpenseApp.Models;

namespace ExpenseApp.Classes;

/// <summary>
/// Manages the optional in-app HTTP/MCP server (Windows and Android) and exports non-sensitive
/// display settings to automation-settings.json for external CLI/MCP processes.
/// </summary>
public static class LocalAutomationBridge
{
    private const string PrefEnabled = "AiBridgeEnabled";
    private const string PrefAllowLan = "AiBridgeAllowLan";
    private const string PrefPort = "AiBridgePort";
    private const string PrefScope = "AiBridgeScope";
    private const string PrefApiKey = "AiBridgeApiKey";

    public const int DefaultPort = 5177;

    private static readonly object SyncLock = new();
    private static EmbeddedAutomationServer? _server;

    /// <summary>
    /// Raised on the UI thread when an external AI/API client modifies expenses, categories, or restores a backup.
    /// </summary>
    public static event Action? DataChanged;

    public static bool IsEnabled
    {
        get => Preferences.Default.Get(PrefEnabled, false);
        set => Preferences.Default.Set(PrefEnabled, value);
    }

    public static bool AllowLan
    {
        get => Preferences.Default.Get(PrefAllowLan, false);
        set => Preferences.Default.Set(PrefAllowLan, value);
    }

    public static int Port
    {
        get
        {
            int p = Preferences.Default.Get(PrefPort, DefaultPort);
            return p is >= 1024 and <= 65535 ? p : DefaultPort;
        }
        set
        {
            if (value is >= 1024 and <= 65535)
                Preferences.Default.Set(PrefPort, value);
        }
    }

    public static PermissionScope Scope
    {
        get
        {
            string raw = Preferences.Default.Get(PrefScope, nameof(PermissionScope.ReadOnly));
            return PermissionManager.TryParseScope(raw, out var scope) ? scope : PermissionScope.ReadOnly;
        }
        set => Preferences.Default.Set(PrefScope, value.ToString());
    }

    public static string GetOrCreateApiKey()
    {
        string existing = Preferences.Default.Get(PrefApiKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(existing))
            return existing;

        string generated = ApiKeyAuthenticator.GenerateSecureKey();
        Preferences.Default.Set(PrefApiKey, generated);
        return generated;
    }

    public static string RegenerateApiKey()
    {
        string generated = ApiKeyAuthenticator.GenerateSecureKey();
        Preferences.Default.Set(PrefApiKey, generated);
        return generated;
    }

    public static string GetMaskedApiKey()
    {
        string key = GetOrCreateApiKey();
        if (key.Length <= 10)
            return "••••••";
        return $"{key[..6]}••••••••{key[^4..]}";
    }

    public static bool IsRunning
    {
        get
        {
            lock (SyncLock)
                return _server is { IsRunning: true };
        }
    }

    public static string? LastError { get; private set; }

    public static string GetEndpointBaseUrl()
    {
        int activePort;
        lock (SyncLock)
            activePort = _server is { IsRunning: true } ? _server.ListeningPort : Port;

        string host = AllowLan ? (TryGetLocalIpv4() ?? "127.0.0.1") : "127.0.0.1";
        return $"http://{host}:{activePort}";
    }

    /// <summary>
    /// Exports non-sensitive display settings (never secrets or API keys) to automation-settings.json.
    /// </summary>
    public static void ExportSettingsSnapshot()
    {
        try
        {
            string dir = DatabasePathHelper.GetAppDataDirectory();
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, AutomationOptions.DefaultSettingsFileName);
            string temp = target + ".tmp";

            string json = JsonSerializer.Serialize(new
            {
                monthlyBudget = Tools.Amount,
                currency = Tools.currency,
                culture = Tools.MyCultureInfo,
                language = Tools.Long,
                mode = Tools.Mode,
                name = Tools.Name
            }, ExecutionResult.JsonOptions);

            File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ExportSettingsSnapshot failed: {ex.Message}");
        }
    }

    public static void StartIfEnabled()
    {
        if (!IsEnabled)
            return;

        Start();
    }

    public static bool Start()
    {
        LastError = null;
        ExportSettingsSnapshot();

        lock (SyncLock)
        {
            if (_server is { IsRunning: true })
                return true;

            try
            {
                string key = GetOrCreateApiKey();
                bool allowLan = AllowLan;
                string bindHost = allowLan ? "0.0.0.0" : "127.0.0.1";
                int port = Port;
                PermissionScope scope = Scope;

                var server = new EmbeddedAutomationServer(new AutomationHttpOptions
                {
                    BindHost = bindHost,
                    Port = port,
                    AllowLan = allowLan,
                    ApiKeys = [new ApiKeyEntry(key, scope)],
                    BaseAutomationOptions = new AutomationOptions
                    {
                        DatabasePath = DatabasePathHelper.GetDatabasePath(),
                        Scope = scope,
                        AllowExternalBackupPaths = false,
                        ClientSource = "in-app-http"
                    }
                });

                server.DataChanged += OnServerDataChanged;
                server.Start();
                _server = server;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Debug.WriteLine($"LocalAutomationBridge.Start failed: {ex.Message}");
                return false;
            }
        }
    }

    public static async Task StopAsync()
    {
        EmbeddedAutomationServer? toStop;
        lock (SyncLock)
        {
            toStop = _server;
            _server = null;
        }

        if (toStop != null)
        {
            toStop.DataChanged -= OnServerDataChanged;
            await toStop.StopAsync().ConfigureAwait(false);
        }
    }

    public static async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (IsEnabled)
            Start();
    }

    private static void OnServerDataChanged(string commandName)
    {
        try
        {
            MainThread.BeginInvokeOnMainThread(() => DataChanged?.Invoke());
        }
        catch
        {
            // Ignore if UI dispatcher is unavailable during shutdown.
        }
    }

    private static string? TryGetLocalIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var props = ni.GetIPProperties();
                foreach (var addr in props.UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(addr.Address))
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // Fall back to loopback.
        }

        return null;
    }
}
