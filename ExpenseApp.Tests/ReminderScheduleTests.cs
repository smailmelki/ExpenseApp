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
}
