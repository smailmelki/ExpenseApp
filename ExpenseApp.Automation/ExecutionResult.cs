using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace ExpenseApp.Automation;

public static class ErrorCodes
{
    public const string UnknownCommand = "unknown_command";
    public const string ValidationError = "validation_error";
    public const string PermissionDenied = "permission_denied";
    public const string ConfirmationRequired = "confirmation_required";
    public const string NotFound = "not_found";
    public const string DatabaseNotFound = "database_not_found";
    public const string DatabaseUnavailable = "database_unavailable";
    public const string DatabaseIntegrityFailed = "database_integrity_failed";
    public const string CategoryHasExpenses = "category_has_expenses";
    public const string DuplicateCategory = "duplicate_category";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string BackupFailed = "backup_failed";
    public const string RestoreFailed = "restore_failed";
    public const string InvalidBackupFile = "invalid_backup_file";
    public const string SettingsUnavailable = "settings_unavailable";
    public const string ConcurrencyBusy = "concurrency_busy";
    public const string InternalError = "internal_error";
}

/// <summary>
/// Unified result contract returned by every automation command.
/// </summary>
public sealed record ExecutionResult
{
    public bool Success { get; init; }
    public string Command { get; init; } = string.Empty;
    public object? Data { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Replayed { get; init; }

    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;

    public static ExecutionResult Ok(object? data, string? message = null, string command = "", bool replayed = false) =>
        new()
        {
            Success = true,
            Command = command,
            Data = data,
            Message = message,
            Replayed = replayed,
            TimestampUtc = DateTime.UtcNow
        };

    public static ExecutionResult Fail(string errorCode, string message, string command = "") =>
        new()
        {
            Success = false,
            Command = command,
            ErrorCode = errorCode,
            Message = message,
            TimestampUtc = DateTime.UtcNow
        };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Arabic, UnicodeRanges.Latin1Supplement),
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
