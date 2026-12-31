namespace ExpenseApp.Automation;

/// <summary>
/// Permission scopes for automation clients. ReadOnly is the safe default for AI agents.
/// </summary>
public enum PermissionScope
{
    ReadOnly = 0,
    ReadWrite = 1,
    Destructive = 2
}

/// <summary>
/// Checks whether the active scope authorizes a command and enforces explicit confirmation for destructive actions.
/// </summary>
public sealed class PermissionManager
{
    public PermissionScope ActiveScope { get; }

    public PermissionManager(PermissionScope activeScope = PermissionScope.ReadOnly)
    {
        ActiveScope = activeScope;
    }

    public static bool TryParseScope(string? value, out PermissionScope scope)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            scope = PermissionScope.ReadOnly;
            return true;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "readonly":
            case "read_only":
            case "read-only":
            case "ro":
                scope = PermissionScope.ReadOnly;
                return true;
            case "readwrite":
            case "read_write":
            case "read-write":
            case "rw":
                scope = PermissionScope.ReadWrite;
                return true;
            case "destructive":
            case "full":
                scope = PermissionScope.Destructive;
                return true;
            default:
                scope = PermissionScope.ReadOnly;
                return false;
        }
    }

    public bool IsAllowed(PermissionScope requiredScope)
    {
        return ActiveScope >= requiredScope;
    }

    public ExecutionResult? Authorize(CommandDefinition command, bool confirmed)
    {
        if (!IsAllowed(command.RequiredScope))
        {
            return ExecutionResult.Fail(
                ErrorCodes.PermissionDenied,
                $"Command '{command.Name}' requires '{command.RequiredScope}' scope, but active scope is '{ActiveScope}'.");
        }

        if (command.RequiresConfirmation && !confirmed)
        {
            return ExecutionResult.Fail(
                ErrorCodes.ConfirmationRequired,
                $"Command '{command.Name}' is destructive and requires explicit confirmation (confirm: true).");
        }

        return null;
    }
}
