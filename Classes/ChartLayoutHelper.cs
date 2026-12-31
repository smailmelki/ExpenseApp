namespace ExpenseApp.Classes;

/// <summary>
/// يحسب مواضع أعمدة الرسم البياني مع دعم الترتيب من اليمين إلى اليسار دون عكس لوحة الرسم أو تعديل النصوص.
/// </summary>
public static class ChartLayoutHelper
{
    public const float MaxSlotWidth = 50f;
    public const float DefaultMinSlotWidth = 56f;

    public static float CalculateChartWidth(float availableWidth, int count, float minSlotWidth = DefaultMinSlotWidth)
    {
        float safeAvailable = availableWidth > 0f ? availableWidth : 0f;
        if (count <= 0 || minSlotWidth <= 0f)
            return safeAvailable;

        float required = count * minSlotWidth;
        return required > safeAvailable ? required : safeAvailable;
    }

    public static float CalculateSlotWidth(float width, int count)
    {
        if (count <= 0)
            return 0f;

        float slot = width / count;
        return slot > MaxSlotWidth ? MaxSlotWidth : slot;
    }

    public static float CalculateBarCenterX(float width, int count, int index, bool isRightToLeft)
    {
        float slot = CalculateSlotWidth(width, count);
        float margin = (width - slot * count) / 2f;
        float offsetFromEdge = index * slot + slot / 2f;

        return isRightToLeft
            ? width - margin - offsetFromEdge
            : margin + offsetFromEdge;
    }

    /// <summary>
    /// يمرر النص الأصلي كما هو لمحرّك الرسم الأصلي (Android StaticLayout/HarfBuzz) دون عكس يدوي للأحرف أو الأرقام.
    /// </summary>
    public static string PrepareLabel(string? title) => title ?? string.Empty;
}
