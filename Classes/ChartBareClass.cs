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
            float baseY = height - 30;

            float p = ChartLayoutHelper.CalculateSlotWidth(width, data.Count);
            decimal max = data.Max(d => d.Cost);
            if (max <= 0m || height <= 50)
                return;

            float d = (float)max / (height - 50);
            if (d <= 0f)
                return;

            canvas.StrokeSize = Math.Max(1f, p - 20);
            for (int i = 0; i < data.Count; i++)
            {
                var item = data[i];
                float centerX = ChartLayoutHelper.CalculateBarCenterX(width, data.Count, i, _isRightToLeft);

                canvas.StrokeColor = Color.FromArgb(string.IsNullOrWhiteSpace(item.color) ? "#808080" : item.color);
                canvas.StrokeLineCap = LineCap.Round;
                canvas.DrawLine(centerX, baseY - (float)item.Cost / d, centerX, baseY);

                canvas.FontColor = Application.Current?.UserAppTheme == AppTheme.Dark ? Colors.White : Colors.Black;
                canvas.DrawString(
                    ChartLayoutHelper.PrepareLabel(item.Title),
                    centerX - p / 2f,
                    baseY + 20,
                    p,
                    10,
                    HorizontalAlignment.Center,
                    VerticalAlignment.Center);
            }
        }
    }
}
