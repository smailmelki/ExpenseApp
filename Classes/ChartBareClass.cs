using ExpenseApp.Pages;

namespace ExpenseApp.Classes
{
    public class ChartBareClass : IDrawable
    {
        readonly List<catTree> data;
        readonly bool _isRightToLeft;

        public ChartBareClass(List<catTree> Data, bool isRightToLeft = false)
        {
            this.data = Data;
            _isRightToLeft = isRightToLeft;
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (data == null || data.Count == 0)
                return;

            float width = dirtyRect.Width;
            float height = dirtyRect.Height;
            const float topPadding = 12f;
            const float labelAreaHeight = 30f;
            float baseY = height - labelAreaHeight;
            float usableHeight = baseY - topPadding;

            float slotWidth = ChartLayoutHelper.CalculateSlotWidth(width, data.Count);
            if (slotWidth <= 0f || usableHeight <= 0f)
                return;

            decimal max = data.Max(d => d.Cost);
            if (max <= 0m)
                return;

            float barWidth = Math.Clamp(slotWidth - 18f, 6f, 34f);
            float cornerRadius = Math.Min(6f, barWidth / 2f);

            bool isDark = ResolveIsDarkTheme();
            Color labelColor = isDark ? Colors.White : Colors.Black;
            Color baselineColor = isDark ? Color.FromArgb("#4B5563") : Color.FromArgb("#D1D5DB");

            float margin = (width - slotWidth * data.Count) / 2f;
            canvas.StrokeColor = baselineColor;
            canvas.StrokeSize = 1f;
            canvas.DrawLine(margin, baseY, width - margin, baseY);

            canvas.FontColor = labelColor;
            canvas.FontSize = 11f;

            for (int i = 0; i < data.Count; i++)
            {
                var item = data[i];
                float centerX = ChartLayoutHelper.CalculateBarCenterX(width, data.Count, i, _isRightToLeft);

                if (item.Cost > 0m)
                {
                    float ratio = (float)(item.Cost / max);
                    float barHeight = Math.Max(4f, ratio * usableHeight);
                    float barX = centerX - barWidth / 2f;
                    float barY = baseY - barHeight;

                    canvas.FillColor = ParseColorSafe(item.color);
                    canvas.FillRoundedRectangle(barX, barY, barWidth, barHeight, cornerRadius);
                }

                canvas.DrawString(
                    ChartLayoutHelper.PrepareLabel(item.Title),
                    centerX - slotWidth / 2f,
                    baseY + 4f,
                    slotWidth,
                    labelAreaHeight - 4f,
                    HorizontalAlignment.Center,
                    VerticalAlignment.Center);
            }
        }

        private static bool ResolveIsDarkTheme()
        {
            if (Application.Current?.UserAppTheme is AppTheme.Dark)
                return true;
            if (Application.Current?.UserAppTheme is AppTheme.Light)
                return false;
            return Application.Current?.RequestedTheme == AppTheme.Dark;
        }

        private static Color ParseColorSafe(string? colorHex)
        {
            if (string.IsNullOrWhiteSpace(colorHex))
                return Color.FromArgb("#808080");

            try
            {
                return Color.FromArgb(colorHex);
            }
            catch
            {
                return Color.FromArgb("#808080");
            }
        }
    }
}
