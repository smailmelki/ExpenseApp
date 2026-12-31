using ExpenseApp.Classes;
using ExpenseApp.Pages;
using System.Globalization;

namespace ExpenseApp
{
    public partial class App : Application
    {
        public App()
        {
            InitializeComponent();

            // تعيين اللغة الافتراضية
            CultureInfo.CurrentUICulture =
                CultureManeger.GetCultureInfo(Tools.Long);
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            Page startPage = StartupState.DatabaseError is { } startupError
                ? new StartupErrorPage(startupError)
                : new AppShell();

            return new Window(startPage);
        }

        protected override void OnStart()
        {
            base.OnStart();
            if (StartupState.DatabaseError == null)
            {
                _ = ReminderScheduler.SyncReminderAsync();
                LocalAutomationBridge.ExportSettingsSnapshot();
                LocalAutomationBridge.StartIfEnabled();
            }
        }

        protected override void OnResume()
        {
            base.OnResume();
            if (StartupState.DatabaseError == null)
            {
                _ = ReminderScheduler.SyncReminderAsync();
                LocalAutomationBridge.ExportSettingsSnapshot();
                LocalAutomationBridge.StartIfEnabled();
            }
        }

        protected override void OnSleep()
        {
            base.OnSleep();
            _ = LocalAutomationBridge.StopAsync();
        }
    }
}
