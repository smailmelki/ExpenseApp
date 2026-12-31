using System.Text.Json;
using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Automation;

/// <summary>
/// Central automation command engine.
/// Reuses existing ExpenseApp pure classes for all financial logic, never alters ExpenseDB.db schema,
/// enforces PermissionManager + IdempotencyStore + AuditLogger, and sanitizes all errors.
/// </summary>
public sealed class AutomationEngine
{
    private readonly AutomationOptions _options;
    private readonly DatabaseAccessCoordinator _coordinator;
    private readonly SettingsBridgeReader _settingsReader;
    private readonly Lazy<IdempotencyStore> _idempotencyStore;
    private readonly Lazy<AuditLogger> _auditLogger;

    public CommandRegistry Registry { get; }
    public PermissionManager Permissions { get; }

    public AutomationEngine(AutomationOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Registry = new CommandRegistry();
        Permissions = new PermissionManager(options.Scope);
        _coordinator = new DatabaseAccessCoordinator(options);
        _settingsReader = new SettingsBridgeReader(options);
        _idempotencyStore = new Lazy<IdempotencyStore>(() =>
            new IdempotencyStore(_options.ResolveAutomationDatabasePath(), _options.SqliteBusyTimeoutMs));
        _auditLogger = new Lazy<AuditLogger>(() =>
            new AuditLogger(_options.ResolveAutomationDatabasePath(), _options.SqliteBusyTimeoutMs));
    }

    public List<AuditEntry> GetRecentAuditEntries(int limit = 50) =>
        _auditLogger.Value.GetRecent(limit);

    public async Task<ExecutionResult> ExecuteAsync(
        string commandName,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(commandName) || !Registry.TryGet(commandName.Trim(), out var def))
        {
            var unknown = ExecutionResult.Fail(
                ErrorCodes.UnknownCommand,
                $"Unknown command '{commandName}'.",
                commandName ?? string.Empty);
            TryAudit(commandName ?? string.Empty, unknown);
            return unknown;
        }

        if (arguments.ValueKind == JsonValueKind.Undefined || arguments.ValueKind == JsonValueKind.Null)
        {
            arguments = JsonDocument.Parse("{}").RootElement;
        }
        else if (arguments.ValueKind != JsonValueKind.Object)
        {
            var invalid = ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                "Command arguments must be a JSON object.",
                def.Name);
            TryAudit(def.Name, invalid);
            return invalid;
        }

        CommandValidator.TryReadOptionalBool(arguments, "confirm", out bool confirmed);
        var authFailure = Permissions.Authorize(def, confirmed);
        if (authFailure != null)
        {
            authFailure = authFailure with { Command = def.Name };
            TryAudit(def.Name, authFailure);
            return authFailure;
        }

        ExecutionResult result;
        try
        {
            result = def.Name switch
            {
                "app.status" => ExecuteAppStatus(def.Name),
                "app.settings" => ExecuteAppSettings(def.Name),
                "database.status" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteDatabaseStatus(def.Name)), cancellationToken).ConfigureAwait(false),
                "expense.list_by_day" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteExpenseListByDay(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "expense.search" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteExpenseSearch(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "expense.get" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteExpenseGet(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "expense.create" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteExpenseCreate(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "expense.update" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteExpenseUpdate(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "expense.delete" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteExpenseDelete(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "category.list" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteCategoryList(def.Name)), cancellationToken).ConfigureAwait(false),
                "category.create" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteCategoryCreate(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "category.update" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteCategoryUpdate(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "category.delete" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => Task.FromResult(ExecuteCategoryDelete(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "summary.day" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteSummaryDay(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "summary.month" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteSummaryMonth(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "summary.year" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteSummaryYear(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "summary.compare_periods" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteSummaryComparePeriods(def.Name, arguments)), cancellationToken).ConfigureAwait(false),
                "summary.available_years" => await ExecuteWithLockAsync(def.Name, exclusive: false, () => Task.FromResult(ExecuteSummaryAvailableYears(def.Name)), cancellationToken).ConfigureAwait(false),
                "backup.create" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => ExecuteBackupCreateAsync(def.Name), cancellationToken).ConfigureAwait(false),
                "backup.restore" => await ExecuteWithLockAsync(def.Name, exclusive: true, () => ExecuteBackupRestoreAsync(def.Name, arguments), cancellationToken).ConfigureAwait(false),
                _ => ExecutionResult.Fail(ErrorCodes.UnknownCommand, $"Unknown command '{def.Name}'.", def.Name)
            };
        }
        catch (OperationCanceledException)
        {
            result = ExecutionResult.Fail(ErrorCodes.ConcurrencyBusy, "Operation was cancelled.", def.Name);
        }
        catch (Exception ex)
        {
            string safeMessage = Sanitize(ex.Message);
            result = ExecutionResult.Fail(ErrorCodes.InternalError, safeMessage, def.Name);
        }

        TryAudit(def.Name, result);
        return result;
    }

    private async Task<ExecutionResult> ExecuteWithLockAsync(
        string commandName,
        bool exclusive,
        Func<Task<ExecutionResult>> action,
        CancellationToken cancellationToken)
    {
        using var lease = await _coordinator.AcquireLockAsync(exclusive, cancellationToken).ConfigureAwait(false);
        if (lease == null)
        {
            return ExecutionResult.Fail(
                ErrorCodes.ConcurrencyBusy,
                "Database is currently busy with another operation. Please retry shortly.",
                commandName);
        }

        return await action().ConfigureAwait(false);
    }

    private ExecutionResult? EnsureDatabaseExists(string commandName)
    {
        if (!_coordinator.DatabaseExists())
        {
            return ExecutionResult.Fail(
                ErrorCodes.DatabaseNotFound,
                "Application database is not available.",
                commandName);
        }

        return null;
    }

    // ─── App & Settings ──────────────────────────────────────────────────────────

    private ExecutionResult ExecuteAppStatus(string commandName)
    {
        bool dbExists = _coordinator.DatabaseExists();
        var settings = _settingsReader.Read();
        string schemaVersion = "unavailable";

        if (dbExists)
        {
            try
            {
                using var db = _coordinator.OpenReadContext();
                schemaVersion = DatabaseInitializer.GetCurrentSchemaVersion(db);
            }
            catch
            {
                schemaVersion = "unknown";
            }
        }

        return ExecutionResult.Ok(new
        {
            appVersion = AutomationOptions.AppVersion,
            databaseAvailable = dbExists,
            schemaVersion,
            activeScope = Permissions.ActiveScope.ToString(),
            settingsBridgeAvailable = settings.Available
        }, command: commandName);
    }

    private ExecutionResult ExecuteAppSettings(string commandName)
    {
        var settings = _settingsReader.Read();
        if (!settings.Available)
        {
            return ExecutionResult.Fail(
                ErrorCodes.SettingsUnavailable,
                "Settings bridge is not available. External processes cannot read MAUI Preferences directly.",
                commandName);
        }

        return ExecutionResult.Ok(settings, command: commandName);
    }

    // ─── Database Status ─────────────────────────────────────────────────────────

    private ExecutionResult ExecuteDatabaseStatus(string commandName)
    {
        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        string dbPath = _coordinator.DatabasePath;
        bool integrityOk = SchemaComparer.CheckDatabaseIntegrity(dbPath, out string? integrityError);
        string schemaVersion = "unknown";
        int categoryCount = 0;
        int expenseCount = 0;

        if (integrityOk)
        {
            using var db = _coordinator.OpenReadContext();
            schemaVersion = DatabaseInitializer.GetCurrentSchemaVersion(db);
            categoryCount = db.TreeItems.AsNoTracking().Count();
            expenseCount = db.DetailItems.AsNoTracking().Count();
        }

        return ExecutionResult.Ok(new
        {
            available = true,
            integrityOk,
            schemaVersion,
            latestSchemaVersion = DatabaseInitializer.LatestSchemaVersion,
            categoryCount,
            expenseCount,
            integrityError = integrityOk ? null : Sanitize(integrityError)
        }, command: commandName);
    }

    // ─── Expenses (DetailItem) ───────────────────────────────────────────────────

    private ExecutionResult ExecuteExpenseListByDay(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredDate(args, "date", out DateTime date, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var items = ExpenseSummaryLogic.GetDayExpenses(db, date, _options.UnknownCategoryTitle);
        decimal total = ExpenseSummaryLogic.GetDayTotal(db, date);

        return ExecutionResult.Ok(new
        {
            date = date.ToString("yyyy-MM-dd"),
            count = items.Count,
            total,
            items = items.Select(MapExpenseRow).ToList()
        }, command: commandName);
    }

    private ExecutionResult ExecuteExpenseSearch(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredDate(args, "startDate", out DateTime startDate, out string? startErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, startErr!, commandName);
        if (!CommandValidator.TryReadRequiredDate(args, "endDate", out DateTime endDate, out string? endErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, endErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var search = ExpenseSummaryLogic.SearchExpensesByDateRange(db, startDate, endDate, _options.UnknownCategoryTitle);
        if (!search.IsValid)
        {
            return ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                "startDate must be on or before endDate.",
                commandName);
        }

        return ExecutionResult.Ok(new
        {
            startDate = startDate.ToString("yyyy-MM-dd"),
            endDate = endDate.ToString("yyyy-MM-dd"),
            count = search.Count,
            total = search.Total,
            items = search.Items.Select(MapExpenseRow).ToList()
        }, command: commandName);
    }

    private ExecutionResult ExecuteExpenseGet(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "id", out int id, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var item = db.DetailItems.AsNoTracking().FirstOrDefault(d => d.ID == id);
        if (item == null)
            return ExecutionResult.Fail(ErrorCodes.NotFound, $"Expense with ID {id} was not found.", commandName);

        var category = db.TreeItems.AsNoTracking().FirstOrDefault(t => t.ID == item.ParentID);
        string categoryTitle = string.IsNullOrWhiteSpace(category?.Title)
            ? _options.UnknownCategoryTitle
            : category.Title;

        return ExecutionResult.Ok(new
        {
            id = item.ID,
            parentId = item.ParentID,
            categoryTitle,
            date = item.Date,
            amount = item.Amount,
            note = item.Note
        }, command: commandName);
    }

    private ExecutionResult ExecuteExpenseCreate(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "parentId", out int parentId, out string? pErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, pErr!, commandName);
        if (!CommandValidator.TryReadRequiredAmount(args, "amount", out decimal amount, out string? aErr, allowZero: false))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, aErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "note", CommandValidator.MaxNoteLength, out string? note, out string? nErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, nErr!, commandName);
        if (!CommandValidator.TryReadOptionalDateTime(args, "date", out DateTime? requestedDate, out string? dErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, dErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "idempotencyKey", CommandValidator.MaxIdempotencyKeyLength, out string? idempotencyKey, out string? kErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, kErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        string? requestHash = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            string canonical = $"{parentId}|{AmountHelper.FormatInputAmount(amount)}|{note ?? string.Empty}|{requestedDate?.ToString("O") ?? string.Empty}";
            requestHash = IdempotencyStore.ComputeRequestHash(commandName, canonical);

            var existing = _idempotencyStore.Value.Lookup(idempotencyKey, commandName, requestHash);
            if (existing.Found)
            {
                if (!existing.RequestMatches || string.IsNullOrWhiteSpace(existing.CachedResultJson))
                {
                    return ExecutionResult.Fail(
                        ErrorCodes.IdempotencyConflict,
                        "IdempotencyKey was already used with different request parameters.",
                        commandName);
                }

                var replayed = JsonSerializer.Deserialize<ExecutionResult>(existing.CachedResultJson, ExecutionResult.JsonOptions);
                if (replayed != null)
                {
                    return replayed with { Replayed = true, TimestampUtc = DateTime.UtcNow };
                }
            }
        }

        using var db = _coordinator.OpenReadWriteContext();
        var category = db.TreeItems.AsNoTracking().FirstOrDefault(t => t.ID == parentId);
        if (category == null)
        {
            return ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                $"Category with ID {parentId} does not exist.",
                commandName);
        }

        var entity = new DetailItem();
        ExpenseEditorLogic.ApplyExpenseChanges(
            entity,
            parentId,
            amount,
            note,
            isEditMode: false,
            nowOverride: requestedDate);

        db.DetailItems.Add(entity);
        db.SaveChanges();

        var result = ExecutionResult.Ok(new
        {
            id = entity.ID,
            parentId = entity.ParentID,
            categoryTitle = category.Title,
            date = entity.Date,
            amount = entity.Amount,
            note = entity.Note
        }, message: "Expense created.", command: commandName);

        if (!string.IsNullOrWhiteSpace(idempotencyKey) && requestHash != null)
        {
            _idempotencyStore.Value.Save(idempotencyKey, commandName, requestHash, result);
        }

        return result;
    }

    private ExecutionResult ExecuteExpenseUpdate(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "id", out int id, out string? idErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, idErr!, commandName);
        if (!CommandValidator.TryReadRequiredInt(args, "parentId", out int parentId, out string? pErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, pErr!, commandName);
        if (!CommandValidator.TryReadRequiredAmount(args, "amount", out decimal amount, out string? aErr, allowZero: false))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, aErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "note", CommandValidator.MaxNoteLength, out string? note, out string? nErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, nErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadWriteContext();
        var entity = db.DetailItems.Find(id);
        if (entity == null)
            return ExecutionResult.Fail(ErrorCodes.NotFound, $"Expense with ID {id} was not found.", commandName);

        var category = db.TreeItems.AsNoTracking().FirstOrDefault(t => t.ID == parentId);
        if (category == null)
        {
            return ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                $"Category with ID {parentId} does not exist.",
                commandName);
        }

        // Preserve original date via ExpenseEditorLogic.ApplyExpenseChanges(..., isEditMode: true).
        ExpenseEditorLogic.ApplyExpenseChanges(
            entity,
            parentId,
            amount,
            note,
            isEditMode: true);

        db.SaveChanges();

        return ExecutionResult.Ok(new
        {
            id = entity.ID,
            parentId = entity.ParentID,
            categoryTitle = category.Title,
            date = entity.Date,
            amount = entity.Amount,
            note = entity.Note
        }, message: "Expense updated.", command: commandName);
    }

    private ExecutionResult ExecuteExpenseDelete(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "id", out int id, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadWriteContext();
        var deleted = ExpenseDeletionLogic.Delete(db, id);
        if (deleted == null)
            return ExecutionResult.Fail(ErrorCodes.NotFound, $"Expense with ID {id} was not found.", commandName);

        return ExecutionResult.Ok(new
        {
            deletedId = id,
            parentId = deleted.ParentID,
            date = deleted.Date,
            amount = deleted.Amount,
            note = deleted.Note
        }, message: "Expense deleted.", command: commandName);
    }

    // ─── Categories (TreeItem) ───────────────────────────────────────────────────

    private ExecutionResult ExecuteCategoryList(string commandName)
    {
        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var linkedCounts = db.DetailItems
            .AsNoTracking()
            .GroupBy(d => d.ParentID)
            .Select(g => new { ParentID = g.Key, Count = g.Count() })
            .ToDictionary(x => x.ParentID, x => x.Count);

        var categories = db.TreeItems
            .AsNoTracking()
            .OrderBy(t => t.ID)
            .Select(t => new
            {
                id = t.ID,
                title = t.Title,
                color = t.color,
                iconPath = t.iconPath,
                linkedExpenseCount = linkedCounts.GetValueOrDefault(t.ID, 0)
            })
            .ToList();

        return ExecutionResult.Ok(new
        {
            count = categories.Count,
            items = categories
        }, command: commandName);
    }

    private ExecutionResult ExecuteCategoryCreate(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredString(args, "title", CommandValidator.MaxCategoryTitleLength, out string title, out string? tErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, tErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "color", CommandValidator.MaxColorLength, out string? color, out string? cErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, cErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "iconPath", CommandValidator.MaxIconPathLength, out string? iconPath, out string? iErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, iErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadWriteContext();
        var validation = CategoryLogic.ValidateTitle(db, title, editingCategoryId: 0);
        if (!validation.IsValid)
        {
            return MapCategoryValidationError(validation, commandName);
        }

        var entity = new TreeItem
        {
            Title = validation.NormalizedTitle,
            color = color,
            iconPath = iconPath
        };

        db.TreeItems.Add(entity);
        db.SaveChanges();

        return ExecutionResult.Ok(new
        {
            id = entity.ID,
            title = entity.Title,
            color = entity.color,
            iconPath = entity.iconPath
        }, message: "Category created.", command: commandName);
    }

    private ExecutionResult ExecuteCategoryUpdate(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "id", out int id, out string? idErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, idErr!, commandName);
        if (!CommandValidator.TryReadRequiredString(args, "title", CommandValidator.MaxCategoryTitleLength, out string title, out string? tErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, tErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "color", CommandValidator.MaxColorLength, out string? color, out string? cErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, cErr!, commandName);
        if (!CommandValidator.TryReadOptionalString(args, "iconPath", CommandValidator.MaxIconPathLength, out string? iconPath, out string? iErr))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, iErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadWriteContext();
        var entity = db.TreeItems.Find(id);
        if (entity == null)
            return ExecutionResult.Fail(ErrorCodes.NotFound, $"Category with ID {id} was not found.", commandName);

        var validation = CategoryLogic.ValidateTitle(db, title, editingCategoryId: id);
        if (!validation.IsValid)
        {
            return MapCategoryValidationError(validation, commandName);
        }

        entity.Title = validation.NormalizedTitle;
        if (CommandValidator.TryGetProperty(args, "color", out _))
            entity.color = color;
        if (CommandValidator.TryGetProperty(args, "iconPath", out _))
            entity.iconPath = iconPath;

        db.SaveChanges();

        return ExecutionResult.Ok(new
        {
            id = entity.ID,
            title = entity.Title,
            color = entity.color,
            iconPath = entity.iconPath
        }, message: "Category updated.", command: commandName);
    }

    private ExecutionResult ExecuteCategoryDelete(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "id", out int id, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadWriteContext();
        var deleteResult = CategoryLogic.TryDeleteCategory(db, id);
        if (!deleteResult.Success)
        {
            if (deleteResult.LinkedExpenseCount > 0)
            {
                return ExecutionResult.Fail(
                    ErrorCodes.CategoryHasExpenses,
                    deleteResult.ErrorMessage ?? $"Category has {deleteResult.LinkedExpenseCount} linked expense(s) and cannot be deleted.",
                    commandName);
            }

            return ExecutionResult.Fail(
                ErrorCodes.NotFound,
                deleteResult.ErrorMessage ?? $"Category with ID {id} was not found.",
                commandName);
        }

        return ExecutionResult.Ok(new { deletedId = id }, message: "Category deleted.", command: commandName);
    }

    // ─── Summaries (ReadOnly, decimal precision) ─────────────────────────────────

    private ExecutionResult ExecuteSummaryDay(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredDate(args, "date", out DateTime date, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        decimal total = ExpenseSummaryLogic.GetDayTotal(db, date);
        int count = ExpenseSummaryLogic.GetDayExpenses(db, date, _options.UnknownCategoryTitle).Count;

        return ExecutionResult.Ok(new
        {
            date = date.ToString("yyyy-MM-dd"),
            total,
            count
        }, command: commandName);
    }

    private ExecutionResult ExecuteSummaryMonth(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "year", out int year, out string? yErr, min: 1, max: 9999))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, yErr!, commandName);
        if (!CommandValidator.TryReadRequiredInt(args, "month", out int month, out string? mErr, min: 1, max: 12))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, mErr!, commandName);
        if (!CommandValidator.TryReadOptionalAmount(args, "monthlyBudget", out decimal? budgetOverride, out string? bErr, allowZero: true))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, bErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        decimal total = ExpenseSummaryLogic.GetMonthTotal(db, year, month);
        var monthStart = new DateTime(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var search = ExpenseSummaryLogic.SearchExpensesByDateRange(db, monthStart, monthEnd, _options.UnknownCategoryTitle);

        var settings = _settingsReader.Read();
        decimal? effectiveBudget = budgetOverride ?? settings.MonthlyBudget;
        decimal? remaining = effectiveBudget.HasValue
            ? AmountHelper.CalculateRemaining(effectiveBudget.Value, total)
            : null;

        return ExecutionResult.Ok(new
        {
            year,
            month,
            total,
            count = search.Count,
            monthlyBudget = effectiveBudget,
            remaining,
            currency = settings.Currency
        }, command: commandName);
    }

    private ExecutionResult ExecuteSummaryYear(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredInt(args, "year", out int year, out string? yErr, min: 1, max: 9999))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, yErr!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var yearStart = new DateTime(year, 1, 1);
        var nextYearStart = yearStart.AddYears(1);

        var yearItems = db.DetailItems
            .AsNoTracking()
            .Where(d => d.Date >= yearStart && d.Date < nextYearStart)
            .ToList();

        var categories = db.TreeItems
            .AsNoTracking()
            .ToDictionary(t => t.ID);

        decimal total = ExpenseSummaryLogic.GetYearTotal(db, year);
        var monthlyTotals = ExpenseSummaryLogic.BuildYearlyMonthTotals(yearItems, year);
        var categoryTotals = ExpenseSummaryLogic.BuildYearlyCategoryTotals(yearItems, categories, _options.UnknownCategoryTitle);

        return ExecutionResult.Ok(new
        {
            year,
            total,
            count = yearItems.Count,
            months = monthlyTotals.Select(m => new { month = m.Month, total = m.Total }).ToList(),
            categories = categoryTotals.Select(c => new
            {
                parentId = c.ParentID,
                title = c.Title,
                color = c.Color,
                total = c.Total
            }).ToList()
        }, command: commandName);
    }

    private ExecutionResult ExecuteSummaryComparePeriods(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryReadRequiredDate(args, "periodAStart", out DateTime aStart, out string? err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);
        if (!CommandValidator.TryReadRequiredDate(args, "periodAEnd", out DateTime aEnd, out err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);
        if (!CommandValidator.TryReadRequiredDate(args, "periodBStart", out DateTime bStart, out err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);
        if (!CommandValidator.TryReadRequiredDate(args, "periodBEnd", out DateTime bEnd, out err))
            return ExecutionResult.Fail(ErrorCodes.ValidationError, err!, commandName);

        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var periodA = ExpenseSummaryLogic.SearchExpensesByDateRange(db, aStart, aEnd, _options.UnknownCategoryTitle);
        if (!periodA.IsValid)
            return ExecutionResult.Fail(ErrorCodes.ValidationError, "periodAStart must be on or before periodAEnd.", commandName);

        var periodB = ExpenseSummaryLogic.SearchExpensesByDateRange(db, bStart, bEnd, _options.UnknownCategoryTitle);
        if (!periodB.IsValid)
            return ExecutionResult.Fail(ErrorCodes.ValidationError, "periodBStart must be on or before periodBEnd.", commandName);

        decimal difference = periodB.Total - periodA.Total;
        decimal? percentChange = periodA.Total > 0m
            ? Math.Round((difference / periodA.Total) * 100m, 2, MidpointRounding.AwayFromZero)
            : null;

        var catA = periodA.Items
            .GroupBy(i => i.ParentID)
            .ToDictionary(g => g.Key, g => (Title: g.First().CategoryTitle, Total: g.Sum(x => x.Amount)));

        var catB = periodB.Items
            .GroupBy(i => i.ParentID)
            .ToDictionary(g => g.Key, g => (Title: g.First().CategoryTitle, Total: g.Sum(x => x.Amount)));

        var allCategoryIds = catA.Keys.Union(catB.Keys).ToList();
        var categoryComparisons = allCategoryIds
            .Select(id =>
            {
                decimal totalA = catA.TryGetValue(id, out var a) ? a.Total : 0m;
                decimal totalB = catB.TryGetValue(id, out var b) ? b.Total : 0m;
                string title = catB.TryGetValue(id, out var tb) ? tb.Title : catA[id].Title;
                return new
                {
                    parentId = id,
                    title,
                    periodATotal = totalA,
                    periodBTotal = totalB,
                    difference = totalB - totalA
                };
            })
            .OrderByDescending(c => Math.Abs(c.difference))
            .ToList();

        return ExecutionResult.Ok(new
        {
            periodA = new
            {
                startDate = aStart.ToString("yyyy-MM-dd"),
                endDate = aEnd.ToString("yyyy-MM-dd"),
                total = periodA.Total,
                count = periodA.Count
            },
            periodB = new
            {
                startDate = bStart.ToString("yyyy-MM-dd"),
                endDate = bEnd.ToString("yyyy-MM-dd"),
                total = periodB.Total,
                count = periodB.Count
            },
            difference,
            percentChange,
            categories = categoryComparisons
        }, command: commandName);
    }

    private ExecutionResult ExecuteSummaryAvailableYears(string commandName)
    {
        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        using var db = _coordinator.OpenReadContext();
        var years = ExpenseSummaryLogic.GetAvailableYears(db);
        return ExecutionResult.Ok(new { years }, command: commandName);
    }

    // ─── Backup & Restore ────────────────────────────────────────────────────────

    private async Task<ExecutionResult> ExecuteBackupCreateAsync(string commandName)
    {
        var missing = EnsureDatabaseExists(commandName);
        if (missing != null)
            return missing;

        string dbPath = _coordinator.DatabasePath;
        string backupDir = _options.ResolveBackupDirectory();
        Directory.CreateDirectory(backupDir);

        string schemaVersion;
        using (var db = _coordinator.OpenReadContext())
        {
            schemaVersion = DatabaseInitializer.GetCurrentSchemaVersion(db);
        }

        string destPath = SqliteBackupManager.GetUniqueBackupFilePath(backupDir);
        var backupResult = await SqliteBackupManager
            .CreateBackupAsync(dbPath, destPath, AutomationOptions.AppVersion, schemaVersion)
            .ConfigureAwait(false);

        if (!backupResult.Success)
        {
            return ExecutionResult.Fail(
                ErrorCodes.BackupFailed,
                Sanitize(backupResult.Message),
                commandName);
        }

        string safeFileName = Path.GetFileName(backupResult.FilePath ?? destPath);
        return ExecutionResult.Ok(new
        {
            backupFileName = safeFileName,
            metadata = backupResult.Metadata
        }, message: "Backup created and verified.", command: commandName);
    }

    private async Task<ExecutionResult> ExecuteBackupRestoreAsync(string commandName, JsonElement args)
    {
        if (!CommandValidator.TryResolveBackupPath(args, _options, out string backupPath, out string safeName, out string? pathErr))
            return ExecutionResult.Fail(ErrorCodes.InvalidBackupFile, pathErr!, commandName);

        if (!File.Exists(backupPath))
        {
            return ExecutionResult.Fail(
                ErrorCodes.InvalidBackupFile,
                $"Backup file '{safeName}' was not found.",
                commandName);
        }

        string dbPath = _coordinator.DatabasePath;
        string dbDir = Path.GetDirectoryName(dbPath) ?? _options.ResolveDataDirectory();
        var existingSafetyFiles = Directory.Exists(dbDir)
            ? Directory.GetFiles(dbDir, "ExpenseDB_auto_before_restore_*.bak").ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var restoreResult = await SqliteBackupManager
            .RestoreBackupAsync(backupPath, dbPath)
            .ConfigureAwait(false);

        if (!restoreResult.Success)
        {
            return ExecutionResult.Fail(
                ErrorCodes.RestoreFailed,
                Sanitize(restoreResult.Message),
                commandName);
        }

        string? safetyBackupFileName = null;
        if (Directory.Exists(dbDir))
        {
            safetyBackupFileName = Directory
                .GetFiles(dbDir, "ExpenseDB_auto_before_restore_*.bak")
                .Where(f => !existingSafetyFiles.Contains(f))
                .OrderByDescending(File.GetCreationTimeUtc)
                .Select(Path.GetFileName)
                .FirstOrDefault();
        }

        return ExecutionResult.Ok(new
        {
            restoredFrom = safeName,
            safetyBackupCreated = safetyBackupFileName != null,
            safetyBackupFileName,
            metadata = restoreResult.Metadata
        }, message: "Backup restored and verified. Safety backup retained.", command: commandName);
    }

    // ─── Helpers ─────────────────────────────────────────────────────────────────

    private static object MapExpenseRow(DayExpenseRow row) => new
    {
        id = row.ID,
        parentId = row.ParentID,
        categoryTitle = row.CategoryTitle,
        note = row.Note,
        date = row.Date,
        amount = row.Amount
    };

    private static ExecutionResult MapCategoryValidationError(CategoryValidationResult validation, string commandName)
    {
        return validation.ErrorMessage switch
        {
            "duplicate" => ExecutionResult.Fail(
                ErrorCodes.DuplicateCategory,
                $"Category '{validation.NormalizedTitle}' already exists.",
                commandName),
            "too_long" => ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                $"Category title exceeds maximum length of {CategoryLogic.MaxTitleLength} characters.",
                commandName),
            _ => ExecutionResult.Fail(
                ErrorCodes.ValidationError,
                "Category title must not be empty.",
                commandName)
        };
    }

    private string Sanitize(string? message)
    {
        return ErrorSanitizer.SanitizeMessage(
            message,
            _options.ResolveDatabasePath(),
            _options.ResolveAutomationDatabasePath(),
            _options.ResolveBackupDirectory(),
            _options.ResolveSettingsBridgePath());
    }

    private void TryAudit(string command, ExecutionResult result)
    {
        _auditLogger.Value.Log(
            command,
            _options.ClientSource,
            Permissions.ActiveScope,
            result,
            result.Message,
            _options.ResolveDatabasePath(),
            _options.ResolveAutomationDatabasePath(),
            _options.ResolveBackupDirectory(),
            _options.ResolveSettingsBridgePath());
    }
}
