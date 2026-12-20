using ExpenseApp.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApp.Classes;

public record DayExpenseRow(int ID, int ParentID, string CategoryTitle, string? Note, DateTime Date, decimal Amount);

/// <summary>
/// استعلامات وحسابات الملخصات المالية اليومية والشهرية والسنوية بدقة decimal.
/// </summary>
public static class ExpenseSummaryLogic
{
    /// <summary>
    /// يعيد مصروفات يوم محدد باستخدام LEFT JOIN حتى لا تختفي المصروفات عند غياب التصنيف.
    /// لا يعدّل ParentID أو أي بيانات في قاعدة البيانات.
    /// </summary>
    public static List<DayExpenseRow> GetDayExpenses(DBContext db, DateTime date, string unknownCategoryTitle)
    {
        var dayStart = date.Date;
        var nextDay = dayStart.AddDays(1);

        var rows = (from d in db.DetailItems.AsNoTracking()
                    where d.Date >= dayStart && d.Date < nextDay
                    join t in db.TreeItems.AsNoTracking() on d.ParentID equals t.ID into tg
                    from t in tg.DefaultIfEmpty()
                    orderby d.Date descending
                    select new
                    {
                        d.ID,
                        d.ParentID,
                        CategoryTitle = t == null ? null : t.Title,
                        d.Note,
                        d.Date,
                        d.Amount
                    }).ToList();

        return rows.Select(r => new DayExpenseRow(
            r.ID,
            r.ParentID,
            string.IsNullOrWhiteSpace(r.CategoryTitle) ? unknownCategoryTitle : r.CategoryTitle,
            r.Note,
            r.Date,
            r.Amount)).ToList();
    }

    public static List<int> GetAvailableYears(DBContext db, DateTime? now = null)
    {
        int currentYear = (now ?? DateTime.Today).Year;

        var years = db.DetailItems
            .AsNoTracking()
            .Select(d => d.Date.Year)
            .Distinct()
            .ToList();

        if (!years.Contains(currentYear))
            years.Add(currentYear);

        return years.OrderByDescending(y => y).ToList();
    }

    public static decimal GetDayTotal(DBContext db, DateTime date)
    {
        var dayStart = date.Date;
        var nextDay = dayStart.AddDays(1);

        return db.DetailItems
            .AsNoTracking()
            .Where(d => d.Date >= dayStart && d.Date < nextDay)
            .Select(d => d.Amount)
            .AsEnumerable()
            .Sum();
    }

    public static decimal GetMonthTotal(DBContext db, int year, int month)
    {
        var monthStart = new DateTime(year, month, 1);
        var nextMonthStart = monthStart.AddMonths(1);

        return db.DetailItems
            .AsNoTracking()
            .Where(d => d.Date >= monthStart && d.Date < nextMonthStart)
            .Select(d => d.Amount)
            .AsEnumerable()
            .Sum();
    }

    public static decimal GetYearTotal(DBContext db, int year)
    {
        var yearStart = new DateTime(year, 1, 1);
        var nextYearStart = yearStart.AddYears(1);

        return db.DetailItems
            .AsNoTracking()
            .Where(d => d.Date >= yearStart && d.Date < nextYearStart)
            .Select(d => d.Amount)
            .AsEnumerable()
            .Sum();
    }
}
