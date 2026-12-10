using System.Globalization;

namespace FinanceApp.Views;

/// <summary>Patrimonio neto mes a mes: barras (verdes si es positivo, rojas si negativo); la última es el valor de hoy.</summary>
public class NetWorthChart : IDrawable
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public IReadOnlyList<(DateTime Month, decimal Value)> Points { get; set; } = [];

    private static bool Dark => Application.Current?.RequestedTheme == AppTheme.Dark;

    private static Color Res(string key, Color fallback) =>
        Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    public void Draw(ICanvas canvas, RectF rect)
    {
        var muted = Dark ? Color.FromArgb("#9CA3AF") : Color.FromArgb("#6B7280");
        var grid = Dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");
        canvas.FontSize = 11;
        canvas.FontColor = muted;
        if (Points.Count == 0)
        {
            canvas.DrawString("Sin datos todavía.", rect, HorizontalAlignment.Center, VerticalAlignment.Center);
            return;
        }

        const float left = 56, right = 8, top = 10, bottom = 22;
        var w = rect.Width - left - right;
        var h = rect.Height - top - bottom;
        if (w <= 0 || h <= 0) return;

        double lo = Math.Min(0, Points.Min(p => (double)p.Value)), hi = Math.Max(0, Points.Max(p => (double)p.Value));
        if (hi - lo < 1) hi = lo + 1;
        var pad = (hi - lo) * 0.08;
        if (hi > 0) hi += pad;
        if (lo < 0) lo -= pad;
        float Y(double v) => top + (float)((hi - v) / (hi - lo)) * h;

        canvas.FontSize = 10;
        for (var k = 0; k <= 4; k++)
        {
            var v = lo + (hi - lo) * k / 4;
            canvas.StrokeColor = grid;
            canvas.StrokeSize = 1;
            canvas.DrawLine(left, Y(v), left + w, Y(v));
            canvas.FontColor = muted;
            canvas.DrawString(Short(v), 0, Y(v) - 7, left - 6, 14, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
        canvas.StrokeColor = muted;
        canvas.DrawLine(left, Y(0), left + w, Y(0));

        var n = Points.Count;
        var slot = w / n;
        var bar = Math.Max(2, Math.Min(28, slot * 0.7f));
        var positive = Res("Positive", Colors.Green);
        var negative = Res("Negative", Colors.Red);
        for (var i = 0; i < n; i++)
        {
            var (month, value) = Points[i];
            var x = left + slot * i + (slot - bar) / 2;
            var y0 = Y(0);
            var y1 = Y((double)value);
            var color = value >= 0 ? positive : negative;
            canvas.FillColor = i == n - 1 ? color : color.WithAlpha(0.65f);
            canvas.FillRectangle(x, Math.Min(y0, y1), bar, Math.Max(1, Math.Abs(y1 - y0)));

            // Etiquetas: cada cierto número de meses para que no se encimen, y siempre la última.
            var every = Math.Max(1, (int)Math.Ceiling(n / (w / 44)));
            if (i % every == 0 || i == n - 1)
            {
                canvas.FontColor = muted;
                var label = i == n - 1 ? "Hoy" : month.ToString(month.Month == 1 || i == 0 ? "MMM yy" : "MMM", Culture);
                canvas.DrawString(label, x + bar / 2 - 30, top + h + 5, 60, 14, HorizontalAlignment.Center, VerticalAlignment.Top);
            }
        }
    }

    private static string Short(double v)
    {
        var a = Math.Abs(v);
        var text = a >= 1_000_000 ? (a / 1_000_000).ToString("0.#", Culture) + "M"
            : a >= 1_000 ? (a / 1_000).ToString("0.#", Culture) + "k"
            : a.ToString("0", Culture);
        return (v < 0 ? "−" : "") + text;
    }
}
