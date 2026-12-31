using System.Text.Json;
using ExpenseApp.Classes;

namespace ExpenseApp.Automation;

/// <summary>
/// Non-sensitive display settings read from the optional local JSON bridge file.
/// Does NOT replace or modify Microsoft.Maui.Storage.Preferences.
/// </summary>
public sealed record AppDisplaySettings(
    bool Available,
    decimal? MonthlyBudget,
    string? Currency,
    string? Culture,
    string? Language,
    string? ThemeMode,
    string? AppName);

public sealed class SettingsBridgeReader
{
    private readonly AutomationOptions _options;

    public SettingsBridgeReader(AutomationOptions options)
    {
        _options = options;
    }

    public AppDisplaySettings Read()
    {
        string path = _options.ResolveSettingsBridgePath();
        if (!File.Exists(path))
        {
            return new AppDisplaySettings(false, null, null, null, null, null, null);
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new AppDisplaySettings(false, null, null, null, null, null, null);

            var root = doc.RootElement;
            string? budgetRaw = TryGetStringOrNumber(root, "monthlyBudget")
                                ?? TryGetStringOrNumber(root, "amount")
                                ?? TryGetStringOrNumber(root, "Amount");

            decimal? budget = budgetRaw != null ? AmountHelper.ParseBudget(budgetRaw) : null;

            string? currency = TryGetSafeString(root, "currency", 20)
                               ?? TryGetSafeString(root, "caruncy", 20)
                               ?? TryGetSafeString(root, "Caruncy", 20);

            string? culture = TryGetSafeString(root, "culture", 32)
                              ?? TryGetSafeString(root, "myCultureInfo", 32)
                              ?? TryGetSafeString(root, "MyCultureInfo", 32);

            string? language = TryGetSafeString(root, "language", 16)
                               ?? TryGetSafeString(root, "long", 16)
                               ?? TryGetSafeString(root, "Long", 16);

            string? mode = TryGetSafeString(root, "mode", 20)
                           ?? TryGetSafeString(root, "themeMode", 20)
                           ?? TryGetSafeString(root, "Mode", 20);

            string? name = TryGetSafeString(root, "name", 50)
                           ?? TryGetSafeString(root, "appName", 50)
                           ?? TryGetSafeString(root, "Name", 50);

            return new AppDisplaySettings(
                Available: true,
                MonthlyBudget: budget,
                Currency: currency,
                Culture: culture,
                Language: language,
                ThemeMode: mode,
                AppName: name);
        }
        catch
        {
            return new AppDisplaySettings(false, null, null, null, null, null, null);
        }
    }

    private static string? TryGetStringOrNumber(JsonElement obj, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(obj, propertyName, out var el))
            return null;

        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.GetRawText(),
            _ => null
        };
    }

    private static string? TryGetSafeString(JsonElement obj, string propertyName, int maxLength)
    {
        if (!TryGetPropertyCaseInsensitive(obj, propertyName, out var el) || el.ValueKind != JsonValueKind.String)
            return null;

        string? val = el.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(val))
            return null;

        return val.Length > maxLength ? val[..maxLength] : val;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
