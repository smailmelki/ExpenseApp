using System.Globalization;

namespace ExpenseApp.Classes;

public enum ReminderScheduleAction
{
    None,
    Cancel,
    Schedule
}

/// <summary>
/// منطق تحديد إجراءات جدولة تذكير تسجيل المصروفات ومنع التكرار أو الجدولة دون إذن.
/// </summary>
public static class ReminderScheduleLogic
{
    public const int ReminderNotificationId = 1001;

    public static bool TryParseIntervalHours(string? notifyTime, out double hours)
    {
        hours = 0;
        if (string.IsNullOrWhiteSpace(notifyTime))
            return false;

        if (!double.TryParse(
                notifyTime.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double parsed))
            return false;

        if (double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed <= 0)
            return false;

        hours = parsed;
        return true;
    }

    public static ReminderScheduleAction Evaluate(
        bool isEnabled,
        string? notifyTime,
        bool hasPermission,
        IReadOnlyCollection<int>? pendingNotificationIds,
        bool forceReschedule,
        out double intervalHours)
    {
        intervalHours = 0;
        bool hasPendingReminder = pendingNotificationIds?.Contains(ReminderNotificationId) == true;

        if (!isEnabled || !TryParseIntervalHours(notifyTime, out double parsedHours))
            return hasPendingReminder ? ReminderScheduleAction.Cancel : ReminderScheduleAction.None;

        if (!hasPermission)
            return ReminderScheduleAction.None;

        intervalHours = parsedHours;

        if (forceReschedule || !hasPendingReminder)
            return ReminderScheduleAction.Schedule;

        return ReminderScheduleAction.None;
    }
}
