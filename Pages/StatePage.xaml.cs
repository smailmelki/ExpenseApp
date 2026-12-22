using CommunityToolkit.Maui.Core;
using ExpenseApp.Classes;
using ExpenseApp.ItemsView;
using ExpenseApp.Models;
using ExpenseApp.Resources.languag;
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.Globalization;

namespace ExpenseApp.Pages;

public partial class StatePage : ContentPage
{
    public ObservableCollection<TreeItem> Items { get; set; } = new ObservableCollection<TreeItem>();
    private CultureInfo _culture = CultureManeger.GetCultureInfo(Tools.MyCultureInfo);
    private CultureInfo _dateCulture = CultureManeger.GetDateCulture();
    private bool _isBusy;
    private bool _isInitializingPicker;
    private bool _isSearchActive;

    public StatePage()
    {
        InitializeComponent();
        FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
        ResetDatePickers();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _culture = CultureManeger.GetCultureInfo(Tools.MyCultureInfo);
        _dateCulture = CultureManeger.GetDateCulture();
        FillPicker();
        if (pkrYear.SelectedItem != null && int.TryParse(pkrYear.SelectedItem.ToString(), out int selectedYear))
        {
            FillData(selectedYear);
        }

        if (_isSearchActive)
        {
            RunDateRangeSearch(showValidationAlert: false);
        }
    }

    private void ResetDatePickers()
    {
        var today = DateTime.Today;
        dpFromDate.Date = new DateTime(today.Year, today.Month, 1);
        dpToDate.Date = today;
    }

    private void FillPicker()
    {
        _isInitializingPicker = true;
        try
        {
            string? previousSelection = pkrYear.SelectedItem?.ToString();
            using var db = new DBContext();
            var years = ExpenseSummaryLogic.GetAvailableYears(db).Select(y => y.ToString()).ToList();
            pkrYear.ItemsSource = years;

            string targetYear = previousSelection != null && years.Contains(previousSelection)
                ? previousSelection
                : DateTime.Now.Year.ToString();

            int index = years.IndexOf(targetYear);
            pkrYear.SelectedIndex = index >= 0 ? index : 0;
        }
        finally
        {
            _isInitializingPicker = false;
        }
    }

    private void FillData(int year)
    {
        using var db = new DBContext();
        var yearStart = new DateTime(year, 1, 1);
        var nextYearStart = yearStart.AddYears(1);

        var detailItems = db.DetailItems
            .AsNoTracking()
            .Where(d => d.Date >= yearStart && d.Date < nextYearStart)
            .ToList();
        var treeItems = db.TreeItems.AsNoTracking().ToList();
        var categoryDict = treeItems.ToDictionary(t => t.ID, t => t);

        decimal yearTotal = detailItems.Sum(d => d.Amount);
        lblYear.Text = yearTotal.ToString("C", _culture);

        var data = detailItems
            .GroupBy(d => new { d.Date.Year, d.Date.Month })
            .OrderByDescending(g => g.Key.Month)
            .Select(g => new MonthlySummary
            {
                MonthName = new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMMM", _dateCulture),
                YearName = g.Key.Year.ToString(),
                TotalAmount = g.Sum(d => d.Amount).ToString("C", _culture),
                IsExpanded = false,
                SupDetails = g.OrderByDescending(d => d.Date).Select(d =>
                {
                    categoryDict.TryGetValue(d.ParentID, out var cat);
                    return new catTree
                    {
                        Title = string.IsNullOrWhiteSpace(cat?.Title) ? AppResource.lblUnknownCategory : cat.Title,
                        Cost = d.Amount,
                        Note = d.Note,
                        date = d.Date
                    };
                }).ToList(),
                Details = g.GroupBy(d => d.ParentID).Select(g2 =>
                {
                    categoryDict.TryGetValue(g2.Key, out var cat);
                    decimal catSum = g2.Sum(item => item.Amount);
                    return new catTree
                    {
                        Title = string.IsNullOrWhiteSpace(cat?.Title) ? AppResource.lblUnknownCategory : cat.Title,
                        color = cat?.color ?? "#808080",
                        Cost = catSum,
                        Amount = catSum.ToString("C", _culture)
                    };
                }).OrderByDescending(c => c.Cost).ToList()
            }).ToList();

        CollectionItemView.ItemsSource = data;
    }

    private void pkrYear_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_isInitializingPicker || pkrYear.SelectedItem == null)
            return;

        if (int.TryParse(pkrYear.SelectedItem.ToString(), out int year))
        {
            FillData(year);
        }
    }

    private void expDateSearch_ExpandedChanged(object sender, ExpandedChangedEventArgs e)
    {
        lblSearchArrow.Text = e.IsExpanded ? "▴" : "▾";
    }

    private async void btnSearch_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            if (dpFromDate.Date is not DateTime fromDate || dpToDate.Date is not DateTime toDate)
            {
                await DisplayAlertAsync(AppResource.msg_ErrorTitle, AppResource.msg_InvalidDateRange, AppResource.msg_Ok);
                return;
            }

            if (fromDate.Date > toDate.Date)
            {
                await DisplayAlertAsync(AppResource.msg_ErrorTitle, AppResource.msg_InvalidDateRange, AppResource.msg_Ok);
                return;
            }

            RunDateRangeSearch(showValidationAlert: false);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void RunDateRangeSearch(bool showValidationAlert)
    {
        if (dpFromDate.Date is not DateTime fromDate || dpToDate.Date is not DateTime toDate)
            return;

        using var db = new DBContext();
        var result = ExpenseSummaryLogic.SearchExpensesByDateRange(
            db,
            fromDate,
            toDate,
            AppResource.lblUnknownCategory);

        if (!result.IsValid)
        {
            if (showValidationAlert)
            {
                _ = DisplayAlertAsync(AppResource.msg_ErrorTitle, AppResource.msg_InvalidDateRange, AppResource.msg_Ok);
            }
            return;
        }

        var viewItems = result.Items.Select(r => new SearchExpenseItem
        {
            ID = r.ID,
            CategoryTitle = r.CategoryTitle,
            Note = string.IsNullOrWhiteSpace(r.Note) ? string.Empty : r.Note,
            HasNote = !string.IsNullOrWhiteSpace(r.Note),
            Amount = r.Amount.ToString("C", _culture),
            DateText = r.Date.ToString("dd MMMM yyyy", _dateCulture),
            TimeText = r.Date.ToString("HH:mm", _dateCulture)
        }).ToList();

        CollectionSearchResults.ItemsSource = viewItems;
        lblSearchTotal.Text = result.Total.ToString("C", _culture);
        lblSearchCount.Text = string.Format(AppResource.lblSearchResultsCount, result.Count);

        _isSearchActive = true;
        SearchResultsContainer.IsVisible = true;
        CollectionItemView.IsVisible = false;
    }

    private void btnClearSearch_Clicked(object sender, EventArgs e)
    {
        _isSearchActive = false;
        ResetDatePickers();
        CollectionSearchResults.ItemsSource = null;
        lblSearchTotal.Text = 0m.ToString("C", _culture);
        lblSearchCount.Text = string.Empty;
        SearchResultsContainer.IsVisible = false;
        CollectionItemView.IsVisible = true;
    }

    private async void Button_Clicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        if ((sender as Button)?.BindingContext is not MonthlySummary item)
            return;

        _isBusy = true;
        try
        {
            await Navigation.PushAsync(new ItemDetailsPage(item));
        }
        finally
        {
            _isBusy = false;
        }
    }
}

public class MonthlySummary
{
    public string? MonthName { get; set; }
    public string? YearName { get; set; }
    public string? TotalAmount { get; set; }
    public bool IsExpanded { get; set; }
    public List<catTree>? Details { get; set; }
    public List<catTree>? SupDetails { get; set; }
}

public class catTree
{
    public string? Title { get; set; }
    public string? Amount { get; set; }
    public decimal Cost { get; set; }
    public string? color { get; set; }
    public string? Note { get; set; }
    public DateTime date { get; set; }
}

public class SearchExpenseItem
{
    public int ID { get; set; }
    public string CategoryTitle { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public bool HasNote { get; set; }
    public string Amount { get; set; } = string.Empty;
    public string DateText { get; set; } = string.Empty;
    public string TimeText { get; set; } = string.Empty;
}
