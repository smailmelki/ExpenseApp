namespace ExpenseApp.Classes;

/// <summary>
/// يحمل خطأ تهيئة قاعدة البيانات عند الإقلاع حتى تعرض الواجهة صفحة خطأ مفهومة بدل أن ينهار التطبيق.
/// </summary>
public static class StartupState
{
    public static Exception? DatabaseError { get; set; }
}
