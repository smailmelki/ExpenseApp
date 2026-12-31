using System.Diagnostics;
using ExpenseApp.Resources.languag;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;

namespace ExpenseApp.Classes;

/// <summary>
/// ينسّق جدولة وإلغاء إشعار التذكير الخاص بالتطبيق فقط دون التأثير على بقية الإشعارات أو تعطيل التطبيق عند رفض الإذن.
/// </summary>
public static class ReminderScheduler
{
    private static readonly SemaphoreSlim SyncLock = new(1, 1);

    /// <summary>
    /// يتحقق عند تشغيل التطبيق أو استئنافه من أن جدولة التذكير متوافقة مع الإعدادات المحفوظة وحالة الإذن دون إظهار نافذة طلب إذن تلقائياً.
    /// </summary>
    public static async Task SyncReminderAsync(INotificationService? notificationService = null)
    {
#if ANDROID
        if (!await SyncLock.WaitAsync(0))
            return;

        try
        {
            var service = notificationService ?? LocalNotificationCenter.Current;
            if (service == null || !service.IsSupported)
                return;

            var pending = await service.GetPendingNotificationList();
            var pendingIds = pending?
                .Select(n => n.NotificationId)
                .ToList() ?? [];

            bool hasPermission = Tools.Notify && await service.AreNotificationsEnabled();

            var action = ReminderScheduleLogic.Evaluate(
                isEnabled: Tools.Notify,
                notifyTime: Tools.NotifyTime,
                windowEnabled: Tools.NotifyWindowEnabled,
                startTimeText: Tools.NotifyStartTime,
                endTimeText: Tools.NotifyEndTime,
                hasPermission: hasPermission,
                pendingNotificationIds: pendingIds,
                currentSignature: Tools.NotifyScheduleSignature,
                forceReschedule: false,
                out double hours,
                out var slots,
                out string expectedSignature);

            if (action == ReminderScheduleAction.Cancel)
            {
                await CancelReminderNotificationsAsync(service, pendingIds);
                Tools.SaveNotifyScheduleSignature(string.Empty);
            }
            else if (action == ReminderScheduleAction.Schedule)
            {
                await ScheduleInternalAsync(
                    service,
                    windowEnabled: Tools.NotifyWindowEnabled,
                    hours: hours,
                    slots: slots,
                    expectedSignature: expectedSignature,
                    pendingIds: pendingIds,
                    initialIntervalDelay: TimeSpan.FromHours(hours));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"SyncReminderAsync failed: {ex}");
        }
        finally
        {
            SyncLock.Release();
        }
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>
    /// يطبّق إعدادات التذكير التي حفظها المستخدم. يلغي إشعارات التذكير السابقة فقط عند التعطيل أو قبل إعادة الجدولة لمنع التكرار.
    /// </summary>
    public static async Task<bool> ApplyUserSettingsAsync(
        INotificationService service,
        bool isEnabled,
        string? notifyTime,
        bool windowEnabled,
        string? startTimeText,
        string? endTimeText,
        Action<string, string>? onAlert = null)
    {
#if ANDROID
        await SyncLock.WaitAsync();
        try
        {
            if (!service.IsSupported)
                return false;

            // إلغاء إشعارات التذكير الخاصة بالتطبيق فقط وليس جميع الإشعارات
            await CancelReminderNotificationsAsync(service);
            Tools.SaveNotifyScheduleSignature(string.Empty);

            if (!isEnabled || !ReminderScheduleLogic.TryParseIntervalHours(notifyTime, out double hours))
                return true;

            IReadOnlyList<ReminderSlot> slots = [];
            TimeSpan startTime = TimeSpan.Zero;
            TimeSpan endTime = TimeSpan.Zero;

            if (windowEnabled)
            {
                if (!ReminderScheduleLogic.TryParseTimeOfDay(startTimeText, out startTime) ||
                    !ReminderScheduleLogic.TryParseTimeOfDay(endTimeText, out endTime) ||
                    !ReminderScheduleLogic.IsValidWindow(startTime, endTime))
                {
                    onAlert?.Invoke(AppResource.msg_ErrorTitle, AppResource.msg_InvalidNotifyWindow);
                    return false;
                }

                slots = ReminderScheduleLogic.BuildDailySlots(hours, startTime, endTime);
                if (slots.Count == 0)
                {
                    onAlert?.Invoke(AppResource.msg_ErrorTitle, AppResource.msg_InvalidNotifyWindow);
                    return false;
                }
            }

            if (!await service.AreNotificationsEnabled())
            {
                bool granted = await service.RequestNotificationPermission();
                if (!granted)
                {
                    onAlert?.Invoke(AppResource.msg_NotifyPermissionTitle, AppResource.msg_NotifyPermissionDenied);
                    return false;
                }
            }

            string expectedSignature = ReminderScheduleLogic.BuildScheduleSignature(windowEnabled, hours, startTime, endTime);

            await ScheduleInternalAsync(
                service,
                windowEnabled: windowEnabled,
                hours: hours,
                slots: slots,
                expectedSignature: expectedSignature,
                pendingIds: null,
                initialIntervalDelay: TimeSpan.FromSeconds(3));
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ApplyUserSettingsAsync failed: {ex}");
            try
            {
                await CancelReminderNotificationsAsync(service);
                Tools.SaveNotifyScheduleSignature(string.Empty);
            }
            catch
            {
                // تجاهل أخطاء التنظيف الثانوية
            }

            onAlert?.Invoke(AppResource.msg_ErrorTitle, AppResource.msg_NotifyError);
            return false;
        }
        finally
        {
            SyncLock.Release();
        }
#else
        await Task.CompletedTask;
        return true;
#endif
    }

    private static async Task CancelReminderNotificationsAsync(
        INotificationService service,
        IReadOnlyCollection<int>? knownPendingIds = null)
    {
        var idsToCancel = new HashSet<int> { ReminderScheduleLogic.ReminderNotificationId };

        if (knownPendingIds != null)
        {
            foreach (int id in knownPendingIds.Where(ReminderScheduleLogic.IsReminderNotificationId))
                idsToCancel.Add(id);
        }
        else
        {
            var pending = await service.GetPendingNotificationList();
            if (pending != null)
            {
                foreach (var item in pending)
                {
                    if (ReminderScheduleLogic.IsReminderNotificationId(item.NotificationId))
                        idsToCancel.Add(item.NotificationId);
                }
            }
        }

        foreach (int id in idsToCancel)
        {
            service.Cancel(id);
        }
    }

    private static async Task ScheduleInternalAsync(
        INotificationService service,
        bool windowEnabled,
        double hours,
        IReadOnlyList<ReminderSlot> slots,
        string expectedSignature,
        IReadOnlyCollection<int>? pendingIds,
        TimeSpan initialIntervalDelay)
    {
        await CancelReminderNotificationsAsync(service, pendingIds);

        DateTime now = DateTime.Now;

        if (windowEnabled)
        {
            foreach (var slot in slots)
            {
                var dailyNotification = new NotificationRequest
                {
                    NotificationId = slot.NotificationId,
                    CategoryType = NotificationCategoryType.Alarm,
                    Title = AppResource.lblreminder,
                    Description = AppResource.msgreminder,
                    Schedule = new NotificationRequestSchedule
                    {
                        NotifyTime = ReminderScheduleLogic.GetNextOccurrence(now, slot.TimeOfDay),
                        RepeatType = NotificationRepeat.Daily
                    }
                };

                await service.Show(dailyNotification);
            }
        }
        else
        {
            var notification = new NotificationRequest
            {
                NotificationId = ReminderScheduleLogic.ReminderNotificationId,
                CategoryType = NotificationCategoryType.Alarm,
                Title = AppResource.lblreminder,
                Description = AppResource.msgreminder,
                Schedule = new NotificationRequestSchedule
                {
                    NotifyTime = now.Add(initialIntervalDelay),
                    RepeatType = NotificationRepeat.TimeInterval,
                    NotifyRepeatInterval = TimeSpan.FromHours(hours)
                }
            };

            await service.Show(notification);
        }

        Tools.SaveNotifyScheduleSignature(expectedSignature);
    }
}
