using System.Text.Json;
using ExpenseApp.Automation;
using ExpenseApp.Classes;
using ExpenseApp.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExpenseApp.Automation.Tests;

public sealed class TempWorkspace : IDisposable
{
    public string RootDir { get; }
    public string DbPath { get; }
    public string AutomationDbPath { get; }
    public string BackupDir { get; }
    public string SettingsPath { get; }

    public TempWorkspace()
    {
        RootDir = Path.Combine(Path.GetTempPath(), $"masrofi_auto_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootDir);
        DbPath = Path.Combine(RootDir, "ExpenseDB.db");
        AutomationDbPath = Path.Combine(RootDir, "ExpenseAutomation.db");
        BackupDir = Path.Combine(RootDir, "backups");
        SettingsPath = Path.Combine(RootDir, "automation-settings.json");

        // Initialize isolated test DB using the app's real migrations.
        DatabaseInitializer.Initialize(DbPath);
    }

    public AutomationOptions CreateOptions(PermissionScope scope = PermissionScope.ReadOnly, string source = "test") => new()
    {
        DatabasePath = DbPath,
        AutomationDatabasePath = AutomationDbPath,
        BackupDirectory = BackupDir,
        SettingsBridgePath = SettingsPath,
        Scope = scope,
        AllowExternalBackupPaths = false,
        ClientSource = source
    };

    public AutomationEngine CreateEngine(PermissionScope scope = PermissionScope.ReadOnly, string source = "test") =>
        new(CreateOptions(scope, source));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(RootDir))
                Directory.Delete(RootDir, recursive: true);
        }
        catch
        {
            // Ignore transient cleanup lock on Windows test runners.
        }
    }
}

public class AutomationCommandTests
{
    private static JsonElement Json(object obj) => JsonSerializer.SerializeToElement(obj);
    private static JsonElement Empty() => JsonDocument.Parse("{}").RootElement;
    private static JsonElement ToElement(object? data) => JsonSerializer.SerializeToElement(data, ExecutionResult.JsonOptions);

    [Fact]
    public async Task ReadOnly_BlocksWriteAndDestructiveCommands()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadOnly);

        var createExp = await engine.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "15.50" }));
        Assert.False(createExp.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, createExp.ErrorCode);

        var updateExp = await engine.ExecuteAsync("expense.update", Json(new { id = 1, parentId = 1, amount = "20" }));
        Assert.False(updateExp.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, updateExp.ErrorCode);

        var deleteExp = await engine.ExecuteAsync("expense.delete", Json(new { id = 1, confirm = true }));
        Assert.False(deleteExp.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, deleteExp.ErrorCode);

        var createCat = await engine.ExecuteAsync("category.create", Json(new { title = "اختبار" }));
        Assert.False(createCat.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, createCat.ErrorCode);

        var backup = await engine.ExecuteAsync("backup.create", Empty());
        Assert.False(backup.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, backup.ErrorCode);
    }

    [Fact]
    public async Task ReadWrite_AllowsCreateAndUpdate_BlocksDestructive()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadWrite);

        var created = await engine.ExecuteAsync("expense.create", Json(new
        {
            parentId = 1,
            amount = "١٢٣٫٤٥", // Arabic digits and Arabic decimal separator
            note = "غداء عمل",
            date = "2026-05-10T12:30:00"
        }));

        Assert.True(created.Success);
        var createdJson = ToElement(created.Data);
        int createdId = createdJson.GetProperty("id").GetInt32();
        Assert.Equal(123.45m, createdJson.GetProperty("amount").GetDecimal());

        var deleteAttempt = await engine.ExecuteAsync("expense.delete", Json(new { id = createdId, confirm = true }));
        Assert.False(deleteAttempt.Success);
        Assert.Equal(ErrorCodes.PermissionDenied, deleteAttempt.ErrorCode);
    }

    [Fact]
    public async Task Destructive_RequiresExplicitConfirmFlag()
    {
        using var ws = new TempWorkspace();
        var rw = ws.CreateEngine(PermissionScope.ReadWrite);
        var dest = ws.CreateEngine(PermissionScope.Destructive);

        var created = await rw.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "42.00" }));
        int id = ToElement(created.Data).GetProperty("id").GetInt32();

        var noConfirm = await dest.ExecuteAsync("expense.delete", Json(new { id }));
        Assert.False(noConfirm.Success);
        Assert.Equal(ErrorCodes.ConfirmationRequired, noConfirm.ErrorCode);

        var falseConfirm = await dest.ExecuteAsync("expense.delete", Json(new { id, confirm = false }));
        Assert.False(falseConfirm.Success);
        Assert.Equal(ErrorCodes.ConfirmationRequired, falseConfirm.ErrorCode);

        var deleted = await dest.ExecuteAsync("expense.delete", Json(new { id, confirm = true }));
        Assert.True(deleted.Success);

        var getAfter = await dest.ExecuteAsync("expense.get", Json(new { id }));
        Assert.False(getAfter.Success);
        Assert.Equal(ErrorCodes.NotFound, getAfter.ErrorCode);
    }

    [Fact]
    public async Task ExpenseUpdate_PreservesOriginalDate()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadWrite);

        var created = await engine.ExecuteAsync("expense.create", Json(new
        {
            parentId = 1,
            amount = "10.25",
            note = "قديمة",
            date = "2024-03-15T09:15:00"
        }));
        var createdEl = ToElement(created.Data);
        int id = createdEl.GetProperty("id").GetInt32();
        DateTime originalDate = createdEl.GetProperty("date").GetDateTime();

        var updated = await engine.ExecuteAsync("expense.update", Json(new
        {
            id,
            parentId = 2,
            amount = "19.75",
            note = "معدلة"
        }));

        Assert.True(updated.Success);
        var updatedEl = ToElement(updated.Data);
        Assert.Equal(originalDate, updatedEl.GetProperty("date").GetDateTime());
        Assert.Equal(2, updatedEl.GetProperty("parentId").GetInt32());
        Assert.Equal(19.75m, updatedEl.GetProperty("amount").GetDecimal());
        Assert.Equal("معدلة", updatedEl.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Validation_EnforcesAppConstraints()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadWrite);

        var zeroAmt = await engine.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "0" }));
        Assert.False(zeroAmt.Success);
        Assert.Equal(ErrorCodes.ValidationError, zeroAmt.ErrorCode);

        var negAmt = await engine.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "-5" }));
        Assert.False(negAmt.Success);
        Assert.Equal(ErrorCodes.ValidationError, negAmt.ErrorCode);

        var longNote = await engine.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "5", note = new string('a', 101) }));
        Assert.False(longNote.Success);
        Assert.Equal(ErrorCodes.ValidationError, longNote.ErrorCode);

        var missingParent = await engine.ExecuteAsync("expense.create", Json(new { parentId = 9999, amount = "5" }));
        Assert.False(missingParent.Success);
        Assert.Equal(ErrorCodes.ValidationError, missingParent.ErrorCode);

        var badRange = await engine.ExecuteAsync("expense.search", Json(new { startDate = "2026-05-10", endDate = "2026-05-01" }));
        Assert.False(badRange.Success);
        Assert.Equal(ErrorCodes.ValidationError, badRange.ErrorCode);

        var longTitle = await engine.ExecuteAsync("category.create", Json(new { title = new string('س', 21) }));
        Assert.False(longTitle.Success);
        Assert.Equal(ErrorCodes.ValidationError, longTitle.ErrorCode);

        var dupCat = await engine.ExecuteAsync("category.create", Json(new { title = "طعام" }));
        Assert.False(dupCat.Success);
        Assert.Equal(ErrorCodes.DuplicateCategory, dupCat.ErrorCode);
    }

    [Fact]
    public async Task CategoryLifecycle_ProtectsLinkedExpenses()
    {
        using var ws = new TempWorkspace();
        var dest = ws.CreateEngine(PermissionScope.Destructive);

        var createdCat = await dest.ExecuteAsync("category.create", Json(new { title = "سفر", color = "#112233" }));
        Assert.True(createdCat.Success);
        int catId = ToElement(createdCat.Data).GetProperty("id").GetInt32();

        var updatedCat = await dest.ExecuteAsync("category.update", Json(new { id = catId, title = "سفر وسياحة", color = "#445566" }));
        Assert.True(updatedCat.Success);
        Assert.Equal("سفر وسياحة", ToElement(updatedCat.Data).GetProperty("title").GetString());

        var expense = await dest.ExecuteAsync("expense.create", Json(new { parentId = catId, amount = "250" }));
        int expId = ToElement(expense.Data).GetProperty("id").GetInt32();

        var blockedDelete = await dest.ExecuteAsync("category.delete", Json(new { id = catId, confirm = true }));
        Assert.False(blockedDelete.Success);
        Assert.Equal(ErrorCodes.CategoryHasExpenses, blockedDelete.ErrorCode);

        Assert.True((await dest.ExecuteAsync("expense.delete", Json(new { id = expId, confirm = true }))).Success);
        Assert.True((await dest.ExecuteAsync("category.delete", Json(new { id = catId, confirm = true }))).Success);
    }

    [Fact]
    public async Task IdempotencyStore_PreventsDuplicateExpensesAndDetectsConflict()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadWrite);

        var first = await engine.ExecuteAsync("expense.create", Json(new
        {
            parentId = 1,
            amount = "77.125",
            note = "فاتورة ماء",
            date = "2026-06-01",
            idempotencyKey = "key-abc-123"
        }));
        Assert.True(first.Success);
        Assert.False(first.Replayed);
        int firstId = ToElement(first.Data).GetProperty("id").GetInt32();

        var second = await engine.ExecuteAsync("expense.create", Json(new
        {
            parentId = 1,
            amount = "77.125",
            note = "فاتورة ماء",
            date = "2026-06-01",
            idempotencyKey = "key-abc-123"
        }));
        Assert.True(second.Success);
        Assert.True(second.Replayed);
        Assert.Equal(firstId, ToElement(second.Data).GetProperty("id").GetInt32());

        var conflict = await engine.ExecuteAsync("expense.create", Json(new
        {
            parentId = 1,
            amount = "99.00",
            note = "مبلغ مختلف",
            date = "2026-06-01",
            idempotencyKey = "key-abc-123"
        }));
        Assert.False(conflict.Success);
        Assert.Equal(ErrorCodes.IdempotencyConflict, conflict.ErrorCode);

        var list = await engine.ExecuteAsync("expense.list_by_day", Json(new { date = "2026-06-01" }));
        Assert.Equal(1, ToElement(list.Data).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task FinancialSummaries_MatchExpenseSummaryLogicExactly()
    {
        using var ws = new TempWorkspace();
        await File.WriteAllTextAsync(ws.SettingsPath, """
            {
              "monthlyBudget": "1000.00",
              "currency": "د.ج",
              "culture": "ar-DZ",
              "language": "ar",
              "mode": "Dark",
              "name": "Masrofi"
            }
            """);

        var rw = ws.CreateEngine(PermissionScope.ReadWrite);
        await rw.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "10.1005", date = "2026-01-05" }));
        await rw.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "20.2005", date = "2026-01-20" }));
        await rw.ExecuteAsync("expense.create", Json(new { parentId = 2, amount = "50.50", date = "2026-02-10" }));
        await rw.ExecuteAsync("expense.create", Json(new { parentId = 3, amount = "100.00", date = "2025-12-31" }));

        using var db = new DBContext(ws.DbPath);
        decimal expectedJan = ExpenseSummaryLogic.GetMonthTotal(db, 2026, 1);
        decimal expectedYear = ExpenseSummaryLogic.GetYearTotal(db, 2026);
        decimal expectedDay = ExpenseSummaryLogic.GetDayTotal(db, new DateTime(2026, 1, 5));
        decimal expectedRemaining = AmountHelper.CalculateRemaining(1000.00m, expectedJan);

        var ro = ws.CreateEngine(PermissionScope.ReadOnly);

        var day = await ro.ExecuteAsync("summary.day", Json(new { date = "2026-01-05" }));
        Assert.Equal(expectedDay, ToElement(day.Data).GetProperty("total").GetDecimal());

        var month = await ro.ExecuteAsync("summary.month", Json(new { year = 2026, month = 1 }));
        var monthEl = ToElement(month.Data);
        Assert.Equal(expectedJan, monthEl.GetProperty("total").GetDecimal());
        Assert.Equal(expectedRemaining, monthEl.GetProperty("remaining").GetDecimal());
        Assert.Equal("د.ج", monthEl.GetProperty("currency").GetString());

        var year = await ro.ExecuteAsync("summary.year", Json(new { year = 2026 }));
        var yearEl = ToElement(year.Data);
        Assert.Equal(expectedYear, yearEl.GetProperty("total").GetDecimal());
        Assert.Equal(12, yearEl.GetProperty("months").GetArrayLength());

        var cmp = await ro.ExecuteAsync("summary.compare_periods", Json(new
        {
            periodAStart = "2026-01-01",
            periodAEnd = "2026-01-31",
            periodBStart = "2026-02-01",
            periodBEnd = "2026-02-28"
        }));
        Assert.True(cmp.Success);
        Assert.Equal(50.50m - expectedJan, ToElement(cmp.Data).GetProperty("difference").GetDecimal());

        var years = await ro.ExecuteAsync("summary.available_years", Empty());
        var yearList = ToElement(years.Data).GetProperty("years").EnumerateArray().Select(x => x.GetInt32()).ToList();
        Assert.Contains(2025, yearList);
        Assert.Contains(2026, yearList);

        var settings = await ro.ExecuteAsync("app.settings", Empty());
        Assert.True(settings.Success);
        Assert.Equal("ar", ToElement(settings.Data).GetProperty("language").GetString());
    }

    [Fact]
    public async Task DatabaseSchema_RemainsUntouched_AndAuditStoredSeparately()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadWrite, source: "schema-test");

        await engine.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "12.34", idempotencyKey = "idem-1" }));
        var status = await engine.ExecuteAsync("database.status", Empty());
        Assert.True(status.Success);
        string statusJson = JsonSerializer.Serialize(status, ExecutionResult.JsonOptions);
        Assert.DoesNotContain(ws.RootDir, statusJson, StringComparison.OrdinalIgnoreCase);

        // Verify ExpenseDB.db contains ONLY original app tables (no AutomationAuditLog / AutomationIdempotency).
        using (var conn = new SqliteConnection($"Data Source={ws.DbPath};Mode=ReadOnly;Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            var tables = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));

            var appTables = tables
                .Where(t => !t.StartsWith("__EFMigrations", StringComparison.OrdinalIgnoreCase))
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Assert.Equal(["DetailItem", "TreeItem"], appTables);
            Assert.DoesNotContain(tables, t => t.Contains("Automation", StringComparison.OrdinalIgnoreCase));
        }

        // Audit + idempotency live in the separate ExpenseAutomation.db.
        Assert.True(File.Exists(ws.AutomationDbPath));
        var auditEntries = engine.GetRecentAuditEntries(10);
        Assert.True(auditEntries.Count >= 2);
        Assert.All(auditEntries, e => Assert.DoesNotContain(ws.RootDir, e.Summary ?? string.Empty, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BackupAndRestore_CreatesVerifiedBackup_RetainsSafetyBackup_BlocksTraversal()
    {
        using var ws = new TempWorkspace();
        var dest = ws.CreateEngine(PermissionScope.Destructive);

        await dest.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "111.00", date = "2026-04-01" }));
        var backup = await dest.ExecuteAsync("backup.create", Empty());
        Assert.True(backup.Success);
        string backupFile = ToElement(backup.Data).GetProperty("backupFileName").GetString()!;
        Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), backupFile);
        Assert.True(File.Exists(Path.Combine(ws.BackupDir, backupFile)));

        // Add another expense after backup.
        await dest.ExecuteAsync("expense.create", Json(new { parentId = 1, amount = "222.00", date = "2026-04-01" }));

        // Path traversal must be rejected when AllowExternalBackupPaths is false.
        var traversal = await dest.ExecuteAsync("backup.restore", Json(new { backupFileName = "..\\ExpenseDB.db", confirm = true }));
        Assert.False(traversal.Success);
        Assert.Equal(ErrorCodes.InvalidBackupFile, traversal.ErrorCode);

        // Restore without confirm must be rejected.
        var noConfirm = await dest.ExecuteAsync("backup.restore", Json(new { backupFileName = backupFile }));
        Assert.False(noConfirm.Success);
        Assert.Equal(ErrorCodes.ConfirmationRequired, noConfirm.ErrorCode);

        // Restore with confirm succeeds and keeps safety backup.
        var restored = await dest.ExecuteAsync("backup.restore", Json(new { backupFileName = backupFile, confirm = true }));
        Assert.True(restored.Success);
        var restoredEl = ToElement(restored.Data);
        Assert.True(restoredEl.GetProperty("safetyBackupCreated").GetBoolean());
        string safetyName = restoredEl.GetProperty("safetyBackupFileName").GetString()!;
        Assert.True(File.Exists(Path.Combine(ws.RootDir, safetyName)));

        // Data reverted to backup state (111.00 only).
        var day = await dest.ExecuteAsync("summary.day", Json(new { date = "2026-04-01" }));
        Assert.Equal(111.00m, ToElement(day.Data).GetProperty("total").GetDecimal());
    }

    [Fact]
    public void ErrorSanitizer_RedactsPathsAndSecrets()
    {
        string raw = "Failed opening C:\\Users\\Secret\\ExpenseDB.db; Data Source=C:\\secret.db; SQLite Error 5: database is locked\n   at Stack.Trace()";
        string clean = ErrorSanitizer.SanitizeMessage(raw, "C:\\Users\\Secret\\ExpenseDB.db");

        Assert.DoesNotContain("C:\\Users", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SQLite Error", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Stack.Trace", clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("database is locked", clean, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SettingsBridge_MissingFile_ReturnsSettingsUnavailable()
    {
        using var ws = new TempWorkspace();
        var engine = ws.CreateEngine(PermissionScope.ReadOnly);
        var res = await engine.ExecuteAsync("app.settings", Empty());
        Assert.False(res.Success);
        Assert.Equal(ErrorCodes.SettingsUnavailable, res.ErrorCode);
    }
}
