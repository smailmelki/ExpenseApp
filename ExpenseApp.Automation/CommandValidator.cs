using System.Globalization;
using System.Text.Json;
using ExpenseApp.Classes;

namespace ExpenseApp.Automation;

/// <summary>
/// Validates automation command inputs using the application's real rules (AmountHelper, column max lengths, safe backup names).
/// </summary>
public static class CommandValidator
{
    public const int MaxNoteLength = 100;
    public const int MaxCategoryTitleLength = CategoryLogic.MaxTitleLength; // 20
    public const int MaxColorLength = 20;
    public const int MaxIconPathLength = 100;
    public const int MaxIdempotencyKeyLength = 128;

    public static bool TryReadRequiredInt(JsonElement root, string name, out int value, out string? error, int min = 1, int max = int.MaxValue)
    {
        value = 0;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out value))
        {
            error = $"Field '{name}' must be an integer.";
            return false;
        }

        if (value < min || value > max)
        {
            error = $"Field '{name}' must be between {min} and {max}.";
            return false;
        }

        return true;
    }

    public static bool TryReadOptionalBool(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!TryGetProperty(root, name, out var el))
            return false;

        if (el.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        return el.ValueKind == JsonValueKind.False;
    }

    public static bool TryReadRequiredDate(JsonElement root, string name, out DateTime date, out string? error)
    {
        date = default;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind != JsonValueKind.String)
        {
            error = $"Field '{name}' must be a date string (YYYY-MM-DD).";
            return false;
        }

        string? raw = el.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(raw) ||
            (!DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) &&
             !DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date)))
        {
            error = $"Field '{name}' must be a valid date in YYYY-MM-DD format.";
            return false;
        }

        return true;
    }

    public static bool TryReadOptionalDateTime(JsonElement root, string name, out DateTime? dateTime, out string? error)
    {
        dateTime = null;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind == JsonValueKind.Null)
            return true;

        if (el.ValueKind != JsonValueKind.String)
        {
            error = $"Field '{name}' must be an ISO date/datetime string.";
            return false;
        }

        string? raw = el.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        if (DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            dateTime = parsedDate;
            return true;
        }

        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsedDateTime))
        {
            dateTime = parsedDateTime;
            return true;
        }

        error = $"Field '{name}' must be a valid date or ISO-8601 datetime string.";
        return false;
    }

    public static bool TryReadRequiredAmount(JsonElement root, string name, out decimal amount, out string? error, bool allowZero = false)
    {
        amount = 0m;
        error = null;
        if (!TryGetProperty(root, name, out var el))
        {
            error = $"Field '{name}' is required.";
            return false;
        }

        string? raw = el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.GetRawText(),
            _ => null
        };

        if (!AmountHelper.TryParseAmount(raw, out amount, allowZero))
        {
            error = allowZero
                ? $"Field '{name}' must be a non-negative decimal amount with up to 4 decimal places."
                : $"Field '{name}' must be a positive decimal amount with up to 4 decimal places.";
            return false;
        }

        return true;
    }

    public static bool TryReadOptionalAmount(JsonElement root, string name, out decimal? amount, out string? error, bool allowZero = true)
    {
        amount = null;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind == JsonValueKind.Null)
            return true;

        if (el.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(el.GetString()))
            return true;

        if (!TryReadRequiredAmount(root, name, out decimal parsed, out error, allowZero))
            return false;

        amount = parsed;
        return true;
    }

    public static bool TryReadOptionalString(JsonElement root, string name, int maxLength, out string? value, out string? error)
    {
        value = null;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind == JsonValueKind.Null)
            return true;

        if (el.ValueKind != JsonValueKind.String)
        {
            error = $"Field '{name}' must be a string.";
            return false;
        }

        string? raw = el.GetString()?.Trim();
        if (string.IsNullOrEmpty(raw))
            return true;

        if (raw.Length > maxLength)
        {
            error = $"Field '{name}' exceeds maximum length of {maxLength} characters.";
            return false;
        }

        value = raw;
        return true;
    }

    public static bool TryReadRequiredString(JsonElement root, string name, int maxLength, out string value, out string? error)
    {
        value = string.Empty;
        error = null;
        if (!TryGetProperty(root, name, out var el) || el.ValueKind != JsonValueKind.String)
        {
            error = $"Field '{name}' must be a non-empty string.";
            return false;
        }

        string raw = (el.GetString() ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = $"Field '{name}' must not be empty.";
            return false;
        }

        if (raw.Length > maxLength)
        {
            error = $"Field '{name}' exceeds maximum length of {maxLength} characters.";
            return false;
        }

        value = raw;
        return true;
    }

    public static bool TryResolveBackupPath(
        JsonElement root,
        AutomationOptions options,
        out string resolvedPath,
        out string safeDisplayName,
        out string? error)
    {
        resolvedPath = string.Empty;
        safeDisplayName = string.Empty;
        error = null;

        if (!TryGetProperty(root, "backupFileName", out var el) || el.ValueKind != JsonValueKind.String)
        {
            error = "Field 'backupFileName' must be a non-empty string.";
            return false;
        }

        string raw = (el.GetString() ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Field 'backupFileName' must not be empty.";
            return false;
        }

        string backupDir = options.ResolveBackupDirectory();

        bool hasPathSeparators = raw.Contains('/') || raw.Contains('\\') || Path.IsPathRooted(raw);
        if (hasPathSeparators)
        {
            if (!options.AllowExternalBackupPaths)
            {
                error = "Only a plain backup file name inside the dedicated backup directory is allowed.";
                return false;
            }

            resolvedPath = Path.GetFullPath(raw);
            safeDisplayName = Path.GetFileName(resolvedPath);
            return true;
        }

        if (raw.Contains("..", StringComparison.Ordinal) || raw.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "Invalid backup file name.";
            return false;
        }

        if (!raw.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
        {
            error = "Backup file name must end with '.db'.";
            return false;
        }

        string combined = Path.GetFullPath(Path.Combine(backupDir, raw));
        string normalizedDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupDir)) + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
        {
            error = "Backup file must reside inside the dedicated backup directory.";
            return false;
        }

        resolvedPath = combined;
        safeDisplayName = Path.GetFileName(combined);
        return true;
    }

    public static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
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
        }

        value = default;
        return false;
    }
}
