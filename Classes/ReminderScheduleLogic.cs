using System.Globalization;

namespace ExpenseApp.Classes;

public enum ReminderScheduleAction
{
    None,
    Cancel,
    Schedule
}

public readonly record struct ReminderSlot(int NotificationId, TimeSpan TimeOfDay);

/// <summary>
/// منطق تحديد إجراءات جدولة تذكير تسجيل المصروفات ومنع التكرار أو الجدولة دون إذن.
/// </summary>
public static class ReminderScheduleLogic
{
    public const int ReminderNotificationId = 1001;
    public const int MaxReminderSlots = 48;
    public const string DefaultStartTime = "08:00";
    public const string DefaultEndTime = "22:00";

    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    public static int ReminderNotificationIdEnd => ReminderNotificationId + MaxReminderSlots - 1;

    public static bool IsReminderNotificationId(int notificationId)
        => notificationId >= ReminderNotificationId && notificationId <= ReminderNotificationIdEnd;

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

    public static bool TryParseTimeOfDay(string? value, out TimeSpan timeOfDay)
    {
        timeOfDay = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (!TimeSpan.TryParseExact(
                value.Trim(),
                [@"hh\:mm", @"h\:mm"],
                CultureInfo.InvariantCulture,
                out TimeSpan parsed))
            return false;

        if (parsed < TimeSpan.Zero || parsed >= OneDay)
            return false;

        timeOfDay = new TimeSpan(parsed.Hours, parsed.Minutes, 0);
        return true;
    }

    public static string FormatTimeOfDay(TimeSpan timeOfDay)
        => $"{timeOfDay.Hours:D2}:{timeOfDay.Minutes:D2}";

    public static TimeSpan NormalizeToMinutes(TimeSpan timeOfDay)
    {
        int totalMinutes = (int)Math.Floor(timeOfDay.TotalMinutes) % (24 * 60);
        if (totalMinutes < 0)
            totalMinutes += 24 * 60;
        return TimeSpan.FromMinutes(totalMinutes);
    }

    public static bool IsValidWindow(TimeSpan startTime, TimeSpan endTime)
        => NormalizeToMinutes(startTime) != NormalizeToMinutes(endTime);

    public static IReadOnlyList<ReminderSlot> BuildDailySlots(
        double intervalHours,
        TimeSpan startTime,
        TimeSpan endTime)
    {
        if (double.IsNaN(intervalHours) || double.IsInfinity(intervalHours) || intervalHours <= 0)
            return [];

        TimeSpan start = NormalizeToMinutes(startTime);
        TimeSpan end = NormalizeToMinutes(endTime);
        if (start == end)
            return [];

        TimeSpan duration = end > start
            ? end - start
            : OneDay - start + end;

        double intervalMinutes = intervalHours * 60.0;
        if (intervalMinutes < 1)
            return [];

        var slots = new List<ReminderSlot>();
        var seenTimes = new HashSet<TimeSpan>();

        for (int i = 0; i < MaxReminderSlots; i++)
        {
            double offsetMinutes = Math.Round(intervalMinutes * i);
            TimeSpan offset = TimeSpan.FromMinutes(offsetMinutes);

            if (offset > duration || offset >= OneDay)
                break;

            TimeSpan slotTime = start + offset;
            if (slotTime >= OneDay)
                slotTime -= OneDay;

            if (seenTimes.Add(slotTime))
            {
                slots.Add(new ReminderSlot(ReminderNotificationId + slots.Count, slotTime));
            }
        }

        return slots;
    }

    public static DateTime GetNextOccurrence(DateTime now, TimeSpan timeOfDay)
    {
        TimeSpan normalized = NormalizeToMinutes(timeOfDay);
        DateTime candidate = now.Date.Add(normalized);
        if (candidate <= now)
            candidate = candidate.AddDays(1);
        return candidate;
    }

    public static string BuildScheduleSignature(
        bool windowEnabled,
        double intervalHours,
        TimeSpan startTime,
        TimeSpan endTime)
    {
        string intervalPart = intervalHours.ToString("G", CultureInfo.InvariantCulture);
        if (!windowEnabled)
            return $"interval:{intervalPart}";

        string startPart = FormatTimeOfDay(NormalizeToMinutes(startTime));
        string endPart = FormatTimeOfDay(NormalizeToMinutes(endTime));
        return $"window:{intervalPart}:{startPart}-{endPart}";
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

    public static ReminderScheduleAction Evaluate(
        bool isEnabled,
        string? notifyTime,
        bool windowEnabled,
        string? startTimeText,
        string? endTimeText,
        bool hasPermission,
        IReadOnlyCollection<int>? pendingNotificationIds,
        string? currentSignature,
        bool forceReschedule,
        out double intervalHours,
        out IReadOnlyList<ReminderSlot> slots,
        out string expectedSignature)
    {
        intervalHours = 0;
        slots = [];
        expectedSignature = string.Empty;

        bool hasAnyPendingReminder = pendingNotificationIds?.Any(IsReminderNotificationId) == true;

        if (!isEnabled || !TryParseIntervalHours(notifyTime, out double parsedHours))
            return hasAnyPendingReminder ? ReminderScheduleAction.Cancel : ReminderScheduleAction.None;

        TimeSpan start = TimeSpan.Zero;
        TimeSpan end = TimeSpan.Zero;

        if (windowEnabled)
        {
            if (!TryParseTimeOfDay(startTimeText, out start) ||
                !TryParseTimeOfDay(endTimeText, out end) ||
                !IsValidWindow(start, end))
            {
                return hasAnyPendingReminder ? ReminderScheduleAction.Cancel : ReminderScheduleAction.None;
            }

            slots = BuildDailySlots(parsedHours, start, end);
            if (slots.Count == 0)
                return hasAnyPendingReminder ? ReminderScheduleAction.Cancel : ReminderScheduleAction.None;
        }

        expectedSignature = BuildScheduleSignature(windowEnabled, parsedHours, start, end);

        if (!hasPermission)
            return ReminderScheduleAction.None;

        intervalHours = parsedHours;

        var pendingReminderIds = pendingNotificationIds?
            .Where(IsReminderNotificationId)
            .ToHashSet() ?? [];

        var expectedIds = windowEnabled
            ? slots.Select(s => s.NotificationId).ToHashSet()
            : [ReminderNotificationId];

        bool idsMatch = pendingReminderIds.SetEquals(expectedIds);
        bool signatureMatches = string.Equals(currentSignature, expectedSignature, StringComparison.Ordinal);

        if (forceReschedule || !idsMatch || !signatureMatches)
            return ReminderScheduleAction.Schedule;

        return ReminderScheduleAction.None;
    }
}
