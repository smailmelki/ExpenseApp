using ExpenseApp.Classes;
using Xunit;

namespace ExpenseApp.Tests;

public class ReminderScheduleTests
{
    [Theory]
    [InlineData("3", 3)]
    [InlineData("6", 6)]
    [InlineData("12", 12)]
    [InlineData(" 6 ", 6)]
    [InlineData("1.5", 1.5)]
    public void TryParseIntervalHours_AcceptsValidPositiveIntervals(string input, double expected)
    {
        Assert.True(ReminderScheduleLogic.TryParseIntervalHours(input, out double hours));
        Assert.Equal(expected, hours);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void TryParseIntervalHours_RejectsInvalidIntervals(string? input)
    {
        Assert.False(ReminderScheduleLogic.TryParseIntervalHours(input, out double hours));
        Assert.Equal(0, hours);
    }

    [Fact]
    public void Evaluate_ReturnsSchedule_OnStartupWhenEnabledWithPermissionAndMissing()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "6",
            hasPermission: true,
            pendingNotificationIds: [200, 300],
            forceReschedule: false,
            out double hours);

        Assert.Equal(ReminderScheduleAction.Schedule, action);
        Assert.Equal(6, hours);
    }

    [Fact]
    public void Evaluate_ReturnsNone_WhenAlreadyScheduledAndNotForced_PreventingDuplicates()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            hasPermission: true,
            pendingNotificationIds: [ReminderScheduleLogic.ReminderNotificationId],
            forceReschedule: false,
            out double hours);

        Assert.Equal(ReminderScheduleAction.None, action);
        Assert.Equal(3, hours);
    }

    [Fact]
    public void Evaluate_ReturnsSchedule_WhenForcedOnSettingsSave_EvenIfAlreadyScheduled()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "12",
            hasPermission: true,
            pendingNotificationIds: [ReminderScheduleLogic.ReminderNotificationId],
            forceReschedule: true,
            out double hours);

        Assert.Equal(ReminderScheduleAction.Schedule, action);
        Assert.Equal(12, hours);
    }

    [Fact]
    public void Evaluate_ReturnsNone_WhenPermissionDenied()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            hasPermission: false,
            pendingNotificationIds: [],
            forceReschedule: false,
            out _);

        Assert.Equal(ReminderScheduleAction.None, action);
    }

    [Fact]
    public void Evaluate_ReturnsCancelOnlyWhenDisabledAndReminderExists()
    {
        var cancelAction = ReminderScheduleLogic.Evaluate(
            isEnabled: false,
            notifyTime: "3",
            hasPermission: true,
            pendingNotificationIds: [ReminderScheduleLogic.ReminderNotificationId],
            forceReschedule: false,
            out _);

        var noneAction = ReminderScheduleLogic.Evaluate(
            isEnabled: false,
            notifyTime: "3",
            hasPermission: true,
            pendingNotificationIds: [999],
            forceReschedule: false,
            out _);

        Assert.Equal(ReminderScheduleAction.Cancel, cancelAction);
        Assert.Equal(ReminderScheduleAction.None, noneAction);
    }

    [Fact]
    public void Evaluate_CancelsOrSkips_WhenIntervalIsInvalid()
    {
        var cancelAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "0",
            hasPermission: true,
            pendingNotificationIds: [ReminderScheduleLogic.ReminderNotificationId],
            forceReschedule: false,
            out _);

        var noneAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "",
            hasPermission: true,
            pendingNotificationIds: [],
            forceReschedule: true,
            out _);

        Assert.Equal(ReminderScheduleAction.Cancel, cancelAction);
        Assert.Equal(ReminderScheduleAction.None, noneAction);
    }

    [Theory]
    [InlineData("08:00", 8, 0)]
    [InlineData("8:05", 8, 5)]
    [InlineData("22:30", 22, 30)]
    [InlineData("00:00", 0, 0)]
    [InlineData("23:59", 23, 59)]
    public void TryParseTimeOfDay_AcceptsValidTimes(string input, int expectedHour, int expectedMinute)
    {
        Assert.True(ReminderScheduleLogic.TryParseTimeOfDay(input, out TimeSpan result));
        Assert.Equal(new TimeSpan(expectedHour, expectedMinute, 0), result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("24:00")]
    [InlineData("25:00")]
    [InlineData("08:60")]
    [InlineData("1.08:00")]
    [InlineData("abc")]
    public void TryParseTimeOfDay_RejectsInvalidTimes(string? input)
    {
        Assert.False(ReminderScheduleLogic.TryParseTimeOfDay(input, out _));
    }

    [Fact]
    public void BuildDailySlots_DaytimeWindowEvery3Hours_ReturnsExpectedSlots()
    {
        var slots = ReminderScheduleLogic.BuildDailySlots(
            3,
            new TimeSpan(8, 0, 0),
            new TimeSpan(22, 0, 0));

        Assert.Equal(
            [
                new ReminderSlot(1001, new TimeSpan(8, 0, 0)),
                new ReminderSlot(1002, new TimeSpan(11, 0, 0)),
                new ReminderSlot(1003, new TimeSpan(14, 0, 0)),
                new ReminderSlot(1004, new TimeSpan(17, 0, 0)),
                new ReminderSlot(1005, new TimeSpan(20, 0, 0))
            ],
            slots);
    }

    [Fact]
    public void BuildDailySlots_IncludesExactEndBoundary()
    {
        var slots = ReminderScheduleLogic.BuildDailySlots(
            6,
            new TimeSpan(8, 0, 0),
            new TimeSpan(20, 0, 0));

        Assert.Equal(
            [
                new TimeSpan(8, 0, 0),
                new TimeSpan(14, 0, 0),
                new TimeSpan(20, 0, 0)
            ],
            slots.Select(s => s.TimeOfDay).ToList());
    }

    [Fact]
    public void BuildDailySlots_OvernightWindow_WrapsPastMidnight()
    {
        var slots = ReminderScheduleLogic.BuildDailySlots(
            3,
            new TimeSpan(22, 0, 0),
            new TimeSpan(6, 0, 0));

        Assert.Equal(
            [
                new TimeSpan(22, 0, 0),
                new TimeSpan(1, 0, 0),
                new TimeSpan(4, 0, 0)
            ],
            slots.Select(s => s.TimeOfDay).ToList());
    }

    [Fact]
    public void BuildDailySlots_WhenStartEqualsEnd_ReturnsEmpty()
    {
        var slots = ReminderScheduleLogic.BuildDailySlots(
            3,
            new TimeSpan(8, 0, 0),
            new TimeSpan(8, 0, 0));

        Assert.Empty(slots);
    }

    [Fact]
    public void BuildDailySlots_WhenIntervalLargerThanWindow_ReturnsOnlyStartSlot()
    {
        var slots = ReminderScheduleLogic.BuildDailySlots(
            12,
            new TimeSpan(8, 0, 0),
            new TimeSpan(18, 0, 0));

        Assert.Single(slots);
        Assert.Equal(new TimeSpan(8, 0, 0), slots[0].TimeOfDay);
    }

    [Fact]
    public void GetNextOccurrence_ReturnsTodayIfFuture_AndTomorrowIfPassedOrEqual()
    {
        var now = new DateTime(2026, 12, 31, 14, 0, 0);

        Assert.Equal(
            new DateTime(2026, 12, 31, 17, 0, 0),
            ReminderScheduleLogic.GetNextOccurrence(now, new TimeSpan(17, 0, 0)));

        Assert.Equal(
            new DateTime(2027, 1, 1, 14, 0, 0),
            ReminderScheduleLogic.GetNextOccurrence(now, new TimeSpan(14, 0, 0)));

        Assert.Equal(
            new DateTime(2027, 1, 1, 8, 0, 0),
            ReminderScheduleLogic.GetNextOccurrence(now, new TimeSpan(8, 0, 0)));
    }

    [Fact]
    public void EvaluateWindow_ReturnsSchedule_WhenUpgradingFromLegacySingleNotification()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [ReminderScheduleLogic.ReminderNotificationId],
            currentSignature: string.Empty,
            forceReschedule: false,
            out double hours,
            out var slots,
            out string expectedSignature);

        Assert.Equal(ReminderScheduleAction.Schedule, action);
        Assert.Equal(3, hours);
        Assert.Equal(5, slots.Count);
        Assert.Equal("window:3:08:00-22:00", expectedSignature);
    }

    [Fact]
    public void EvaluateWindow_ReturnsNone_WhenAllSlotIdsAndSignatureMatch()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001, 1002, 1003, 1004, 1005],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.None, action);
    }

    [Fact]
    public void EvaluateWindow_ReturnsSchedule_WhenSlotMissingOrExtraSlotExistsOrSignatureDiffers()
    {
        var missingAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001, 1002, 1004, 1005],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        var extraAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001, 1002, 1003, 1004, 1005, 1006],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        var shiftedAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "09:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001, 1002, 1003, 1004, 1005],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.Schedule, missingAction);
        Assert.Equal(ReminderScheduleAction.Schedule, extraAction);
        Assert.Equal(ReminderScheduleAction.Schedule, shiftedAction);
    }

    [Fact]
    public void EvaluateWindow_ReturnsCancel_WhenWindowIsInvalidAndReminderExists()
    {
        var cancelAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "08:00",
            hasPermission: true,
            pendingNotificationIds: [1002],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.Cancel, cancelAction);
    }

    [Fact]
    public void EvaluateWindow_ReturnsCancel_WhenDisabledAndAnySlotExists()
    {
        var cancelAction = ReminderScheduleLogic.Evaluate(
            isEnabled: false,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1003],
            currentSignature: "window:3:08:00-22:00",
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.Cancel, cancelAction);
    }

    [Fact]
    public void EvaluateWindow_ReturnsNone_WhenPermissionDenied()
    {
        var action = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "3",
            windowEnabled: true,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: false,
            pendingNotificationIds: [],
            currentSignature: string.Empty,
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.None, action);
    }

    [Fact]
    public void EvaluateWindow_SupportsAllDayModeWhenWindowDisabled()
    {
        var scheduleAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "6",
            windowEnabled: false,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001, 1002],
            currentSignature: "window:6:08:00-22:00",
            forceReschedule: false,
            out _,
            out var slots,
            out string expectedSignature);

        var noneAction = ReminderScheduleLogic.Evaluate(
            isEnabled: true,
            notifyTime: "6",
            windowEnabled: false,
            startTimeText: "08:00",
            endTimeText: "22:00",
            hasPermission: true,
            pendingNotificationIds: [1001],
            currentSignature: "interval:6",
            forceReschedule: false,
            out _,
            out _,
            out _);

        Assert.Equal(ReminderScheduleAction.Schedule, scheduleAction);
        Assert.Empty(slots);
        Assert.Equal("interval:6", expectedSignature);
        Assert.Equal(ReminderScheduleAction.None, noneAction);
    }
}
