using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using ExpenseApp.Automation;
using ExpenseApp.Classes;
using ExpenseApp.ItemsView;
using ExpenseApp.Models;
using ExpenseApp.ParsonalTools;
using ExpenseApp.Resources.languag;
using Microsoft.EntityFrameworkCore;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;

namespace ExpenseApp.Pages;

public partial class SettingPage : ContentPage
{
    CultureManeger cultureManeger = new CultureManeger();
    string NotifyTime = "3";
    int _tapCount;
    bool _isBusy;
    bool _isInitializing;
    private readonly INotificationService _notificationService;
    public SettingPage(INotificationService notificationService)
	{
		InitializeComponent();
        _notificationService = notificationService;
        CurrencyPicker.ItemsSource = cultureManeger.currencies;
        GetDefault();
        if (CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
            FlowDirection = FlowDirection.RightToLeft;
        else
            FlowDirection = FlowDirection.LeftToRight;
    }
    private void GetDefault()
    {
        _isInitializing = true;
        try
        {
            btnAr.BackgroundColor = Tools.Long == "ar" ? Colors.Orange : Colors.Transparent;
            btnEn.BackgroundColor = Tools.Long == "en" ? Colors.Orange : Colors.Transparent;
            SwMode.IsToggled = Tools.Mode == "Dark";
            txtName.Text = Tools.Name;
            txtAmount.Text = Tools.Amount;
            CurrencyPicker.SelectedIndex = CurrencyPicker.ItemsSource.Cast<Currency>().ToList().FindIndex(c => c.Culture == Tools.MyCultureInfo);
            SwNotify.IsToggled = Tools.Notify;
            lblCaruncy2.Text = Tools.currency;
            NotifyTime = string.IsNullOrWhiteSpace(Tools.NotifyTime) ? "3" : Tools.NotifyTime;
            SwNotifyWindow.IsToggled = Tools.NotifyWindowEnabled;
            tpNotifyStart.Time = ReminderScheduleLogic.TryParseTimeOfDay(Tools.NotifyStartTime, out TimeSpan start)
                ? start
                : new TimeSpan(8, 0, 0);
            tpNotifyEnd.Time = ReminderScheduleLogic.TryParseTimeOfDay(Tools.NotifyEndTime, out TimeSpan end)
                ? end
                : new TimeSpan(22, 0, 0);
            lblVersion.Text = $"v{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";

            btn3.TextColor = NotifyTime == btn3.tag ? Colors.Black : Colors.White;
            btn6.TextColor = NotifyTime == btn6.tag ? Colors.Black : Colors.White;
            btn12.TextColor = NotifyTime == btn12.tag ? Colors.Black : Colors.White;

            btn3.BackgroundColor = NotifyTime == btn3.tag ? Colors.White : Colors.Gray;
            btn6.BackgroundColor = NotifyTime == btn6.tag ? Colors.White : Colors.Gray;
            btn12.BackgroundColor = NotifyTime == btn12.tag ? Colors.White : Colors.Gray;

            UpdateNotifyControlsState();
            SetupAiBridgeSection();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    // معالج حدث اختيار العملة
    private void OnCurrencySelected(object sender, EventArgs e)
    {
        var selectedCurrency = (Currency)CurrencyPicker.SelectedItem;
        if (selectedCurrency != null)
            lblCaruncy.Text = selectedCurrency.Symbol;
    }

    private async void btnItems_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            await Navigation.PushAsync(new CatigoryPage());
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async void btnUpdate_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            await Navigation.PushAsync(new UpdatePage());
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void SwitchMode_Toggled(object sender, ToggledEventArgs e)
    {
        if (e.Value)
        {
            Tools.Mode = "Dark";
            if (Application.Current != null)
                Application.Current.UserAppTheme = AppTheme.Dark;
        }
        else
        {
            Tools.Mode = "Light";
            if (Application.Current != null)
                Application.Current.UserAppTheme = AppTheme.Light;
        }
        Tools.SaveMode();
        LocalAutomationBridge.ExportSettingsSnapshot();
    }
    /// <summary>
    /// حفظ اسم المستخدم
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void btnName_Clicked(object sender, EventArgs e)
    {
        Tools.Name = txtName.Text;
        Tools.SaveName();
        LocalAutomationBridge.ExportSettingsSnapshot();
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }
    /// <summary>
    /// حفظ العملة ورصيد المحفظة
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void btnAmount_ClickedAsync(object sender, EventArgs e)
    {
        if (!AmountHelper.TryParseAmount(txtAmount.Text, out decimal parsedBudget, allowZero: true))
        {
            await Toast.Make(AppResource.msg_error3, ToastDuration.Short, 14).Show();
            return;
        }

        Tools.Amount = AmountHelper.FormatInputAmount(parsedBudget);
        if (CurrencyPicker.SelectedItem is Currency currency)
        {
            Tools.currency = currency.Symbol ?? "د.ج";
            Tools.MyCultureInfo = currency.Culture ?? "ar-DZ";
            lblCaruncy2.Text = Tools.currency;
        }
        Tools.SaveAmount();
        LocalAutomationBridge.ExportSettingsSnapshot();
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    /// <summary>
    /// إنشاء نسخة احتياطية من قاعدة البيانات
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void btnBackUp_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            string databasePath = DatabasePathHelper.GetDatabasePath();
            string schemaVersion;
            using (var context = new DBContext())
            {
                schemaVersion = DatabaseInitializer.GetCurrentSchemaVersion(context);
            }

            // تُنشأ النسخة وتُفحص في مجلد مؤقت ثم تُحفظ عبر نافذة "حفظ باسم" في النظام
            var result = await SqliteBackupManager.CreateAndSaveBackupAsync(
                databasePath,
                AppInfo.Current.VersionString,
                schemaVersion);

            if (result.Success)
            {
                string savedName = SqliteBackupManager.GetDisplayFileName(result.FilePath);
                await DisplayAlertAsync(
                    AppResource.msg_BackUp2,
                    savedName.Length > 0 ? savedName : AppResource.msg_BackUp2,
                    AppResource.msg_Ok);
            }
            else if (result.SaveStepFailed)
            {
                // أُغلقت نافذة الحفظ دون اختيار مكان (أو تعذّر الحفظ): النسخة المؤقتة حُذفت ولا شيء ضاع
                await Toast.Make(AppResource.msg_BackUp1).Show();
            }
            else
            {
                await DisplayAlertAsync(AppResource.Msg_BackUp3, result.Message, AppResource.msg_Ok);
            }
        }
        finally
        {
            _isBusy = false;
        }
    }

    /// <summary>
    /// استعادة قاعدة بيانات من نسخة احتياطية
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void btnRestor_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            var backupPath = await SqliteBackupManager.PickBackupFileAsync();
            if (string.IsNullOrEmpty(backupPath))
            {
                await Toast.Make(AppResource.msg_Restor1).Show();
                return;
            }

            bool confirm = await DisplayAlertAsync(
                AppResource.msg_RestoreConfirmTitle,
                AppResource.msg_RestoreConfirmBody,
                AppResource.lblYes,
                AppResource.lblNo);

            if (!confirm)
                return;

            string databasePath = DatabasePathHelper.GetDatabasePath();
            var result = await SqliteBackupManager.RestoreBackupAsync(backupPath, databasePath);
            if (result.Success)
            {
                await Toast.Make(AppResource.msg_Restor2).Show();
                var window = Application.Current?.Windows.FirstOrDefault();
                if (window != null)
                {
                    window.Page = new AppShell();
                }
            }
            else
            {
                await DisplayAlertAsync(AppResource.msg_Restore3, result.Message, AppResource.msg_Ok);
            }
        }
        catch
        {
            await Toast.Make(AppResource.msg_Restor5).Show();
        }
        finally
        {
            _isBusy = false;
        }
    }

    /// <summary>
    /// يولد اسم ملف نسخة احتياطية جديدة بناءً على التاريخ والوقت الحاليين.
    /// </summary>
    /// <returns>اسم ملف النسخة الاحتياطية</returns>
    private static string GenerateBackupFileName()
    {
        return $"backup_Exp_{DateTime.Now:yyyyMMdd_HHmmss}.db";
    }

    /// <summary>
    /// التحويل الى اللغة العربية
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void btnAr_Clicked(object sender, EventArgs e)
    {
        btnAr.BackgroundColor = Colors.Orange;
        btnEn.BackgroundColor = Colors.Transparent;
        Tools.Long = "ar";
        Tools.SaveLong();
        LocalAutomationBridge.ExportSettingsSnapshot();
        CultureManeger.ChangeLanguage(Tools.Long);
    }

    /// <summary>
    /// التحويل الى اللغة الانجليزية
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void btnEn_Clicked(object sender, EventArgs e)
    {
        btnEn.BackgroundColor = Colors.Orange;
        btnAr.BackgroundColor = Colors.Transparent;
        Tools.Long = "en";
        Tools.SaveLong();
        LocalAutomationBridge.ExportSettingsSnapshot();
        CultureManeger.ChangeLanguage(Tools.Long);
    }   

    /// <summary>
    /// تفعيل الاشعارات
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void SwNotify_Toggled(object sender, ToggledEventArgs e)
    {
        if (_isInitializing) return;
        UpdateNotifyControlsState();
    }

    private void SwNotifyWindow_Toggled(object sender, ToggledEventArgs e)
    {
        if (_isInitializing) return;
        UpdateNotifyControlsState();
    }

    private void NotifyWindowTime_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (e.PropertyName == nameof(TimePicker.Time))
            UpdateNotifyPreview();
    }

    private void UpdateNotifyControlsState()
    {
        bool notifyEnabled = SwNotify.IsToggled;
        bool windowEnabled = notifyEnabled && SwNotifyWindow.IsToggled;

        btn3.IsEnabled = btn6.IsEnabled = btn12.IsEnabled = notifyEnabled;
        SwNotifyWindow.IsEnabled = notifyEnabled;
        tpNotifyStart.IsEnabled = windowEnabled;
        tpNotifyEnd.IsEnabled = windowEnabled;
        UpdateNotifyPreview();
    }

    private void UpdateNotifyPreview()
    {
        if (!SwNotify.IsToggled)
        {
            lblNotifyPreview.IsVisible = false;
            lblNotifyPreview.Text = string.Empty;
            return;
        }

        lblNotifyPreview.IsVisible = true;

        if (!SwNotifyWindow.IsToggled)
        {
            lblNotifyPreview.Text = AppResource.lblNotifyAllDay;
            return;
        }

        if (!ReminderScheduleLogic.TryParseIntervalHours(NotifyTime, out double hours))
        {
            lblNotifyPreview.Text = string.Empty;
            return;
        }

        TimeSpan start = tpNotifyStart.Time ?? new TimeSpan(8, 0, 0);
        TimeSpan end = tpNotifyEnd.Time ?? new TimeSpan(22, 0, 0);

        if (!ReminderScheduleLogic.IsValidWindow(start, end))
        {
            lblNotifyPreview.Text = AppResource.msg_InvalidNotifyWindow;
            return;
        }

        var slots = ReminderScheduleLogic.BuildDailySlots(hours, start, end);
        string separator = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "، " : ", ";
        string formatted = string.Join(separator, slots.Select(s => ReminderScheduleLogic.FormatTimeOfDay(s.TimeOfDay)));
        lblNotifyPreview.Text = string.Format(AppResource.lblNotifyTimesPreview, formatted);
    }

    /// <summary>
    /// تحديد وقت الاشعارات
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Clicked(object sender, EventArgs e)
    {
        btn3.BackgroundColor =
        btn6.BackgroundColor =
        btn12.BackgroundColor =
        Colors.Gray;

        btn3.TextColor =
        btn6.TextColor =
        btn12.TextColor =
        Colors.White;

        var btn = sender as MyButton;
        if (btn != null)
        {
            btn.BackgroundColor = Color.FromArgb("#FFFFFF");
            btn.TextColor = Colors.Black;
            NotifyTime = btn.tag;
            UpdateNotifyPreview();
        }
    }
    /// <summary>
    /// حغظ اعدادات الاشعار
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void btnNotify_ClickedAsync(object sender, EventArgs e)
    {
        // التحقق من اختيار وقت التنبيه إذا كان التبديل مفعلاً
        if (SwNotify.IsToggled && string.IsNullOrWhiteSpace(NotifyTime))
        {
            await Toast.Make(AppResource.msg_NotifyTime, ToastDuration.Short, 14).Show();
            return;
        }

        bool windowEnabled = SwNotifyWindow.IsToggled;
        TimeSpan startTime = tpNotifyStart.Time ?? new TimeSpan(8, 0, 0);
        TimeSpan endTime = tpNotifyEnd.Time ?? new TimeSpan(22, 0, 0);

        if (SwNotify.IsToggled && windowEnabled && !ReminderScheduleLogic.IsValidWindow(startTime, endTime))
        {
            await DisplayAlertAsync(AppResource.msg_ErrorTitle, AppResource.msg_InvalidNotifyWindow, AppResource.msg_Ok);
            return;
        }

        string startText = ReminderScheduleLogic.FormatTimeOfDay(startTime);
        string endText = ReminderScheduleLogic.FormatTimeOfDay(endTime);

        // حفظ الإعدادات
        Tools.Notify = SwNotify.IsToggled;
        Tools.NotifyTime = NotifyTime;
        Tools.NotifyWindowEnabled = windowEnabled;
        Tools.NotifyStartTime = startText;
        Tools.NotifyEndTime = endText;
        Tools.SaveNotify();

#if ANDROID
        string? alertTitle = null;
        string? alertMessage = null;

        bool applied = await ReminderScheduler.ApplyUserSettingsAsync(
            _notificationService,
            SwNotify.IsToggled,
            NotifyTime,
            windowEnabled,
            startText,
            endText,
            onAlert: (title, msg) =>
            {
                alertTitle = title;
                alertMessage = msg;
            });

        if (!applied && !string.IsNullOrEmpty(alertMessage))
        {
            await DisplayAlertAsync(alertTitle ?? AppResource.msg_ErrorTitle, alertMessage, AppResource.msg_Ok);
            return;
        }
#endif

        // عرض رسالة تأكيد الحفظ
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    #region Notify
    private async Task<byte[]> GetImageBytesAsync(string fileName)
    {
        var imageStream = await FileSystem.OpenAppPackageFileAsync(fileName);
        if (imageStream == null) return Array.Empty<byte>();

        using var ms = new MemoryStream();
        await imageStream.CopyToAsync(ms);
        return ms.ToArray();
    }

    public async Task ShowNotify()
    {
        var imageBytes = await GetImageBytesAsync("notifyicon.png");
        _tapCount++;

        var request = new NotificationRequest
        {
            NotificationId = 100 + _tapCount,
            Title = AppResource.lblreminder,
            Subtitle = $"Tap Count: {_tapCount}",
            Description = $"Tap Count: {_tapCount}",
            BadgeNumber = _tapCount,
            Image = { Binary = imageBytes },
            CategoryType = NotificationCategoryType.Status
        };

        try
        {
            if (!await _notificationService.AreNotificationsEnabled())
            {
                bool granted = await _notificationService.RequestNotificationPermission();
                if (!granted)
                {
                    await DisplayAlertAsync(AppResource.msg_NotifyPermissionTitle, AppResource.msg_NotifyPermissionDenied, AppResource.msg_Ok);
                    return;
                }
            }

            await _notificationService.Show(request);
        }
        catch (Exception)
        {
            await DisplayAlertAsync(AppResource.msg_ErrorTitle, AppResource.msg_NotifyError, AppResource.msg_Ok);
        }
    }

    #endregion

    #region AI Automation Bridge

    private void SetupAiBridgeSection()
    {
        bool ar = string.Equals(Tools.Long, "ar", StringComparison.OrdinalIgnoreCase);

        lblAiTitle.Text = ar ? "الأتمتة والذكاء الاصطناعي (MCP / API)" : "AI Automation (MCP / API)";
        lblAiSubtitle.Text = ar
            ? "يتيح لأي عميل ذكاء اصطناعي الاتصال بالتطبيق أثناء فتحه عبر HTTP/MCP محمي بمفتاح API."
            : "Allows any AI client to connect while the app is open via API-key protected HTTP/MCP.";
        lblAiEnable.Text = ar ? "تفعيل الخادم المحلي" : "Enable local server";
        lblAiLan.Text = ar ? "السماح عبر شبكة Wi-Fi (LAN)" : "Allow LAN (Wi-Fi) access";
        lblAiScope.Text = ar ? "مستوى الصلاحية" : "Permission scope";
        lblAiPort.Text = ar ? "المنفذ (Port)" : "Port";
        btnAiCopyUrl.Text = ar ? "نسخ الرابط" : "Copy URL";
        btnAiCopyKey.Text = ar ? "نسخ المفتاح" : "Copy Key";
        btnAiRegenKey.Text = ar ? "مفتاح جديد" : "New Key";
        btnAiApply.Text = ar ? "حفظ وتطبيق" : "Save & Apply";

        AiScopePicker.ItemsSource = new List<string> { "ReadOnly", "ReadWrite", "Destructive" };
        AiScopePicker.SelectedItem = LocalAutomationBridge.Scope.ToString();
        SwAiBridge.IsToggled = LocalAutomationBridge.IsEnabled;
        SwAiAllowLan.IsToggled = LocalAutomationBridge.AllowLan;
        txtAiPort.Text = LocalAutomationBridge.Port.ToString();

        RefreshAiBridgeStatus();
    }

    private void RefreshAiBridgeStatus()
    {
        bool ar = string.Equals(Tools.Long, "ar", StringComparison.OrdinalIgnoreCase);
        bool running = LocalAutomationBridge.IsRunning;

        if (running)
        {
            lblAiStatus.Text = ar ? $"الحالة: يعمل ({LocalAutomationBridge.Scope})" : $"Status: Running ({LocalAutomationBridge.Scope})";
            lblAiStatus.TextColor = Colors.SeaGreen;
        }
        else if (!string.IsNullOrWhiteSpace(LocalAutomationBridge.LastError))
        {
            lblAiStatus.Text = ar ? $"الحالة: خطأ — {LocalAutomationBridge.LastError}" : $"Status: Error — {LocalAutomationBridge.LastError}";
            lblAiStatus.TextColor = Colors.OrangeRed;
        }
        else
        {
            lblAiStatus.Text = ar ? "الحالة: متوقف" : "Status: Stopped";
            lblAiStatus.TextColor = Colors.Gray;
        }

        string baseUrl = LocalAutomationBridge.GetEndpointBaseUrl();
        lblAiEndpoint.Text = $"{baseUrl}/mcp  |  {baseUrl}/openapi.json";
        lblAiApiKey.Text = (ar ? "مفتاح API: " : "API Key: ") + LocalAutomationBridge.GetMaskedApiKey();
    }

    private async void btnAiApply_Clicked(object sender, EventArgs e)
    {
        bool ar = string.Equals(Tools.Long, "ar", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(txtAiPort.Text?.Trim(), out int port) || port < 1024 || port > 65535)
        {
            await DisplayAlertAsync(
                AppResource.msg_ErrorTitle,
                ar ? "يرجى إدخال منفذ صحيح بين 1024 و65535." : "Please enter a valid port between 1024 and 65535.",
                AppResource.msg_Ok);
            return;
        }

        if (AiScopePicker.SelectedItem is string scopeRaw &&
            PermissionManager.TryParseScope(scopeRaw, out var parsedScope))
        {
            LocalAutomationBridge.Scope = parsedScope;
        }

        LocalAutomationBridge.Port = port;
        LocalAutomationBridge.AllowLan = SwAiAllowLan.IsToggled;
        LocalAutomationBridge.IsEnabled = SwAiBridge.IsToggled;
        LocalAutomationBridge.ExportSettingsSnapshot();

        await LocalAutomationBridge.RestartAsync();
        RefreshAiBridgeStatus();

        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    private async void btnAiCopyUrl_Clicked(object sender, EventArgs e)
    {
        string url = $"{LocalAutomationBridge.GetEndpointBaseUrl()}/mcp";
        await Clipboard.Default.SetTextAsync(url);
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    private async void btnAiCopyKey_Clicked(object sender, EventArgs e)
    {
        await Clipboard.Default.SetTextAsync(LocalAutomationBridge.GetOrCreateApiKey());
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    private async void btnAiRegenKey_Clicked(object sender, EventArgs e)
    {
        LocalAutomationBridge.RegenerateApiKey();
        if (LocalAutomationBridge.IsEnabled)
            await LocalAutomationBridge.RestartAsync();
        RefreshAiBridgeStatus();
        await Toast.Make(AppResource.msg_Saved, ToastDuration.Short, 14).Show();
    }

    #endregion
}
