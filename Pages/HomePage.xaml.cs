using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Core.Extensions;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using ExpenseApp.Classes;
using ExpenseApp.ItemsView;
using ExpenseApp.Models;
using ExpenseApp.Resources.languag;
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.Globalization;

namespace ExpenseApp.Pages;

public partial class HomePage : ContentPage
{
    private CultureInfo _culture = CultureManeger.GetCultureInfo(Tools.MyCultureInfo);
    private CultureInfo _dateCulture = CultureManeger.GetDateCulture();
    private decimal _sumMonth;
    private decimal _sumDay;
    private bool _isBusy;

    public string CurrentDate => DateTime.Now.ToString("MMMM yyyy", _dateCulture);

    ObservableCollection<ExpensView> items = new ObservableCollection<ExpensView>();

    public HomePage()
    {
        InitializeComponent();
        BindingContext = this;
        FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _culture = CultureManeger.GetCultureInfo(Tools.MyCultureInfo);
        _dateCulture = CultureManeger.GetDateCulture();
        lblname.Text = Tools.Name;
        OnPropertyChanged(nameof(CurrentDate));
        GetData();
    }

    void GetData()
    {
        using var db = new DBContext();
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);

        var todayRows = (from d in db.DetailItems.AsNoTracking()
                         where d.Date >= today && d.Date < tomorrow
                         join t in db.TreeItems.AsNoTracking() on d.ParentID equals t.ID
                         orderby d.Date descending
                         select new
                         {
                             d.ID,
                             d.ParentID,
                             CategoryTitle = t.Title,
                             d.Note,
                             d.Date,
                             d.Amount
                         }).ToList();

        items = todayRows.Select(r => new ExpensView
        {
            ID = r.ID,
            ParentID = r.ParentID,
            Title = string.IsNullOrWhiteSpace(r.Note) ? r.CategoryTitle : $"{r.CategoryTitle} ({r.Note})",
            Date = r.Date.ToString("dd MMMM, HH:mm", _dateCulture),
            Amount = r.Amount.ToString("C", _culture),
        }).ToObservableCollection();

        itemCollection.ItemsSource = items;

        _sumDay = todayRows.Sum(r => r.Amount);
        AmountDay.Text = _sumDay.ToString("C", _culture);

        _sumMonth = ExpenseSummaryLogic.GetMonthTotal(db, today.Year, today.Month);
        AmountMonth.Text = _sumMonth.ToString("C", _culture);

        decimal budget = AmountHelper.ParseBudget(Tools.Amount);
        brdrMonth.Stroke = (budget > 0m && _sumMonth > budget) ? Colors.OrangeRed : Colors.Gray;
    }

    private async void btnAddItem_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            var popup = new AddItemPopup();
            var result = await this.ShowPopupAsync<DetailItem?>(popup);
            if (result.Result is DetailItem detail)
            {
                using var db = new DBContext();
                db.DetailItems.Add(detail);
                db.SaveChanges();
                GetData();
            }
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Error", ex.Message, "OK");
        }
        finally
        {
            _isBusy = false;
        }
    }

    private static bool TryExtractCommandId(object sender, out int id)
    {
        id = 0;
        object? param = (sender as ImageButton)?.CommandParameter;

        return param != null && int.TryParse(param.ToString(), out id);
    }

    private async void Menu_Delete_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        if (!TryExtractCommandId(sender, out int id))
            return;

        DetailItem? deleted = null;
        _isBusy = true;
        try
        {
            var selectedItem = items.FirstOrDefault(i => i.ID == id);
            if (selectedItem == null)
            {
                await DisplayAlertAsync("Error", "Item not found", "OK");
                return;
            }

            bool confirmDelete = await DisplayAlertAsync(
                AppResource.lblDelete,
                $"{AppResource.lblDeleteMsg} {selectedItem.Title}?",
                AppResource.lblYes,
                AppResource.lblNo
            );

            if (!confirmDelete)
                return;

            // الحذف فوري من القاعدة، ثم تُعاد قراءة الأرقام منها (لا حسابات يدوية على الواجهة).
            using (var db = new DBContext())
            {
                deleted = ExpenseDeletionLogic.Delete(db, selectedItem.ID);
            }

            GetData();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Error", ex.Message, "OK");
            GetData();
        }
        finally
        {
            // تُحرَّر الصفحة هنا حتى لا تبقى معطّلة أثناء ظهور شريط التراجع.
            _isBusy = false;
        }

        if (deleted != null)
            await ShowUndoSnackbarAsync(deleted);
    }

    private async Task ShowUndoSnackbarAsync(DetailItem deleted)
    {
        try
        {
            var snackbarOptions = new SnackbarOptions
            {
                BackgroundColor = Colors.DarkGray,
                TextColor = Colors.White,
                ActionButtonTextColor = Colors.Yellow,
                CornerRadius = new CornerRadius(10)
            };

            var snackbar = Snackbar.Make(
                AppResource.lblDeleteSecces,
                action: () => Dispatcher.Dispatch(() => UndoDelete(deleted)),
                actionButtonText: AppResource.btnBack,
                duration: TimeSpan.FromSeconds(5),
                visualOptions: snackbarOptions
            );

            await snackbar.Show();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Undo snackbar failed: {ex}");
        }
    }

    private async void UndoDelete(DetailItem deleted)
    {
        try
        {
            using (var db = new DBContext())
            {
                ExpenseDeletionLogic.Restore(db, deleted);
            }

            GetData();
            await Toast.Make(
                AppResource.lblDeleteBack,
                duration: ToastDuration.Short,
                textSize: 14
            ).Show();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Error", ex.Message, "OK");
            GetData();
        }
    }

    private async void Menu_Edit_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        if (!TryExtractCommandId(sender, out int id))
            return;

        _isBusy = true;
        try
        {
            var selectedItem = items.FirstOrDefault(i => i.ID == id);
            if (selectedItem == null)
            {
                await DisplayAlertAsync("Error", "Item not found", "OK");
                return;
            }

            DetailItem? itemToEdit;
            using (var db = new DBContext())
            {
                itemToEdit = db.DetailItems.Find(selectedItem.ID);
            }

            if (itemToEdit != null)
            {
                var popup = new AddItemPopup(itemToEdit);
                var result = await this.ShowPopupAsync<DetailItem?>(popup);
                if (result.Result is DetailItem updatedItem)
                {
                    using var db = new DBContext();
                    db.DetailItems.Update(updatedItem);
                    db.SaveChanges();
                    GetData();
                }
            }
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Error", ex.Message, "OK");
        }
        finally
        {
            _isBusy = false;
        }
    }
}

public class ExpensView
{
    public int ID { get; set; }
    public int ParentID { get; set; }
    public string Title { get; set; } = "";
    public string? Date { get; set; }
    public string Amount { get; set; } = "0";
}
