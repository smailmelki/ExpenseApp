using ExpenseApp.Models;

namespace ExpenseApp.Classes;

/// <summary>
/// حذف المصروف فوراً من القاعدة مع إرجاع نسخة منه تسمح بالتراجع (إعادة الإدراج) لاحقاً.
/// لا توجد حالة "معلّقة" بين الواجهة والقاعدة: ما تراه الواجهة هو ما في القاعدة دائماً.
/// </summary>
public static class ExpenseDeletionLogic
{
    /// <summary>يحذف المصروف ويعيد نسخة منه، أو null إذا لم يكن موجوداً.</summary>
    public static DetailItem? Delete(DBContext db, int expenseId)
    {
        var entity = db.DetailItems.Find(expenseId);
        if (entity == null)
            return null;

        var snapshot = new DetailItem
        {
            ParentID = entity.ParentID,
            Date = entity.Date,
            Amount = entity.Amount,
            Note = entity.Note
        };

        db.DetailItems.Remove(entity);
        db.SaveChanges();
        return snapshot;
    }

    /// <summary>يعيد إدراج مصروف محذوف بنفس التصنيف والتاريخ والمبلغ والملاحظة.</summary>
    public static DetailItem Restore(DBContext db, DetailItem deleted)
    {
        var restored = new DetailItem
        {
            ParentID = deleted.ParentID,
            Date = deleted.Date,
            Amount = deleted.Amount,
            Note = deleted.Note
        };

        db.DetailItems.Add(restored);
        db.SaveChanges();
        return restored;
    }
}
