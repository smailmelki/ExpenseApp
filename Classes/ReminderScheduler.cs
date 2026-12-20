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
                hasPermission: hasPermission,
                pendingNotificationIds: pendingIds,
                forceReschedule: false,
                out double hours);

            if (action == ReminderScheduleAction.Cancel)
            {
                service.Cancel(ReminderScheduleLogic.ReminderNotificationId);
            }
            else if (action == ReminderScheduleAction.Schedule)
            {
                await ScheduleInternalAsync(service, hours, TimeSpan.FromHours(hours));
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
    /// يطبّق إعدادات التذكير التي حفظها المستخدم. يلغي إشعار التذكير فقط عند التعطيل أو قبل إعادة الجدولة لمنع التكرار.
    /// </summary>
    public static async Task<bool> ApplyUserSettingsAsync(
        INotificationService service,
        bool isEnabled,
        string? notifyTime,
        Action<string, string>? onAlert = null)
    {
#if ANDROID
        await SyncLock.WaitAsync();
        try
        {
            if (!service.IsSupported)
                return false;

            // إلغاء إشعار التذكير الخاص بالتطبيق فقط وليس جميع الإشعارات
            service.Cancel(ReminderScheduleLogic.ReminderNotificationId);

            if (!isEnabled || !ReminderScheduleLogic.TryParseIntervalHours(notifyTime, out double hours))
                return true;

            if (!await service.AreNotificationsEnabled())
            {
                bool granted = await service.RequestNotificationPermission();
                if (!granted)
                {
                    onAlert?.Invoke(AppResource.msg_NotifyPermissionTitle, AppResource.msg_NotifyPermissionDenied);
                    return false;
                }
            }

            await ScheduleInternalAsync(service, hours, TimeSpan.FromSeconds(3));
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ApplyUserSettingsAsync failed: {ex}");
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

    private static async Task ScheduleInternalAsync(INotificationService service, double hours, TimeSpan initialDelay)
    {
        service.Cancel(ReminderScheduleLogic.ReminderNotificationId);

        var notification = new NotificationRequest
        {
            NotificationId = ReminderScheduleLogic.ReminderNotificationId,
            CategoryType = NotificationCategoryType.Alarm,
            Title = AppResource.lblreminder,
            Description = AppResource.msgreminder,
            Schedule = new NotificationRequestSchedule
            {
                NotifyTime = DateTime.Now.Add(initialDelay),
                RepeatType = NotificationRepeat.TimeInterval,
                NotifyRepeatInterval = TimeSpan.FromHours(hours)
            }
        };

        await service.Show(notification);
    }
}
