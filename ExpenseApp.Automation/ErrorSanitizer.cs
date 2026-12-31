using System.Text.RegularExpressions;

namespace ExpenseApp.Automation;

/// <summary>
/// Removes internal file paths, connection strings, and raw SQL/exception details before returning messages to AI clients.
/// </summary>
public static partial class ErrorSanitizer
{
    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\s""'<>|:*?\\]+\\?)+", RegexOptions.Compiled)]
    private static partial Regex WindowsPathRegex();

    [GeneratedRegex(@"(?<!\w)/(?:[A-Za-z0-9._-]+/)+[A-Za-z0-9._-]+", RegexOptions.Compiled)]
    private static partial Regex UnixPathRegex();

    [GeneratedRegex(@"(?i)(data source|password|pwd|api[_-]?key|token|secret)\s*=\s*[^;\s""']+", RegexOptions.Compiled)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"(?i)sqlite error\s+\d+\s*:?", RegexOptions.Compiled)]
    private static partial Regex SqliteErrorPrefixRegex();

    public static string SanitizeMessage(string? message, params string?[] sensitivePaths)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Operation failed.";

        string cleaned = message;

        foreach (string? path in sensitivePaths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            cleaned = cleaned.Replace(path, "[redacted-path]", StringComparison.OrdinalIgnoreCase);

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && dir.Length > 3)
            {
                cleaned = cleaned.Replace(dir, "[redacted-path]", StringComparison.OrdinalIgnoreCase);
            }
        }

        cleaned = ConnectionSecretRegex().Replace(cleaned, "$1=[redacted]");
        cleaned = WindowsPathRegex().Replace(cleaned, "[redacted-path]");
        cleaned = UnixPathRegex().Replace(cleaned, "[redacted-path]");
        cleaned = SqliteErrorPrefixRegex().Replace(cleaned, string.Empty);

        // Trim whitespace and avoid leaking multiline stack traces.
        int newlineIdx = cleaned.IndexOfAny(['\r', '\n']);
        if (newlineIdx >= 0)
        {
            cleaned = cleaned[..newlineIdx];
        }

        cleaned = cleaned.Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Operation failed." : cleaned;
    }

    public static string SanitizeAuditDetail(string? detail, params string?[] sensitivePaths)
    {
        string sanitized = SanitizeMessage(detail, sensitivePaths);
        return sanitized.Length > 300 ? sanitized[..300] : sanitized;
    }
}
