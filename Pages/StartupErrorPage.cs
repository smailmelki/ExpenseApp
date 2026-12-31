using ExpenseApp.Classes;
using ExpenseApp.Models;

namespace ExpenseApp.Pages;

/// <summary>
/// صفحة طوارئ بسيطة (بدون XAML ولا موارد) تظهر إذا فشلت تهيئة قاعدة البيانات عند الإقلاع.
/// الترحيل الفاشل يُرجع القاعدة تلقائياً إلى نسخة ما قبل الترحيل، فلا تُحذف بيانات المستخدم.
/// </summary>
public sealed class StartupErrorPage : ContentPage
{
    private readonly Label _detailsLabel;
    private readonly Label _statusLabel;
    private string _fullDetails;

    public StartupErrorPage(Exception error)
    {
        bool ar = string.Equals(Tools.Long, "ar", StringComparison.OrdinalIgnoreCase);
        FlowDirection = ar ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _fullDetails = error.ToString();

        var title = new Label
        {
            Text = ar ? "تعذر فتح قاعدة البيانات" : "Could not open the database",
            FontSize = 22,
            FontAttributes = FontAttributes.Bold
        };

        var explanation = new Label
        {
            Text = ar
                ? "حدث خطأ أثناء تجهيز بياناتك. التطبيق لم يحذف شيئاً ويحاول إرجاع القاعدة إلى حالتها قبل الترقية. جرّب إعادة المحاولة، وإن تكرر الخطأ فانسخ التفاصيل وأرسلها للمطوّر."
                : "Something went wrong while preparing your data. The app did not delete anything and tries to roll the database back to its state before the upgrade. Try again, and if it keeps failing copy the details and send them to the developer."
        };

        _detailsLabel = new Label { Text = error.Message, FontSize = 12, Opacity = 0.7 };
        _statusLabel = new Label { FontSize = 12 };

        var retryButton = new Button { Text = ar ? "إعادة المحاولة" : "Try again" };
        retryButton.Clicked += OnRetryClicked;

        var copyButton = new Button { Text = ar ? "نسخ التفاصيل" : "Copy details" };
        copyButton.Clicked += OnCopyClicked;

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(24, 48),
                Spacing = 16,
                Children = { title, explanation, _detailsLabel, retryButton, copyButton, _statusLabel }
            }
        };
    }

    private async void OnRetryClicked(object? sender, EventArgs e)
    {
        try
        {
            await Task.Run(() => DatabaseInitializer.Initialize());
            StartupState.DatabaseError = null;

            var window = this.Window;

            if (window != null)
            {
                window.Page = new AppShell();
            }
        }
        catch (Exception ex)
        {
            _fullDetails = ex.ToString();
            _detailsLabel.Text = ex.Message;
            _statusLabel.Text = string.Empty;
        }
    }

    private async void OnCopyClicked(object? sender, EventArgs e)
    {
        try
        {
            await Clipboard.Default.SetTextAsync(_fullDetails);
            _statusLabel.Text = "✓";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = ex.Message;
        }
    }
}
