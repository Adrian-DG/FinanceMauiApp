using System.Globalization;
using FinanceApp.Services;

namespace FinanceApp.Views;

/// <summary>
/// Evolución de una inversión: línea del valor (cada actualización) y escalón del neto aportado.
/// La distancia entre ambas es la ganancia. Eje X proporcional a las fechas.
/// </summary>
public class InvestmentChart : IDrawable
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public IReadOnlyList<InvestmentChartPoint> Points { get; set; } = [];

    private static Color Res(string key, Color fallback) =>
        Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    private static bool Dark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public void Draw(ICanvas canvas, RectF rect)
    {
        var muted = Dark ? Color.FromArgb("#9CA3AF") : Color.FromArgb("#6B7280");
        canvas.FontSize = 11;
        canvas.FontColor = muted;
        if (Points.Count < 2 || Points.All(p => p.Value is null))
        {
            canvas.DrawString("Registre al menos dos fechas (aportes o valores) para ver la evolución.",
                rect.X + 8, rect.Y, rect.Width - 16, rect.Height, HorizontalAlignment.Center, VerticalAlignment.Center);
            return;
        }

        var valueColor = Dark ? Res("PrimaryDark", Colors.Teal) : Res("Primary", Colors.Teal);
        var netColor = Res("Accent", Colors.Goldenrod);
        var grid = Dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");

        const float left = 56, right = 12, top = 12, bottom = 24;
        var w = rect.Width - left - right;
        var h = rect.Height - top - bottom;
        if (w <= 0 || h <= 0) return;

        var t0 = Points[0].Date;
        var span = Math.Max(1, (Points[^1].Date - t0).TotalDays);
        var all = Points.Select(p => (double)p.NetInvested)
            .Concat(Points.Where(p => p.Value is not null).Select(p => (double)p.Value!.Value)).ToList();
        double lo = Math.Min(all.Min(), 0), hi = all.Max();
        if (hi - lo < 1) hi = lo + 1;
        hi += (hi - lo) * 0.08;

        float X(DateTime d) => left + (float)((d - t0).TotalDays / span) * w;
        float Y(double v) => top + (float)((hi - v) / (hi - lo)) * h;

        canvas.FontSize = 10;
        for (var k = 0; k <= 4; k++)
        {
            var v = lo + (hi - lo) * k / 4;
            canvas.StrokeColor = grid;
            canvas.StrokeSize = 1;
            canvas.StrokeDashPattern = null;
            canvas.DrawLine(left, Y(v), left + w, Y(v));
            canvas.FontColor = muted;
            canvas.DrawString(Short(v), 0, Y(v) - 7, left - 6, 14, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
        canvas.DrawString(t0.ToString("MMM yyyy", Culture), left, top + h + 6, 90, 14, HorizontalAlignment.Left, VerticalAlignment.Top);
        canvas.DrawString(Points[^1].Date.ToString("MMM yyyy", Culture), left + w - 90, top + h + 6, 90, 14, HorizontalAlignment.Right, VerticalAlignment.Top);

        // Neto aportado: escalón (cambia en la fecha de cada aporte o retiro).
        var net = new PathF();
        net.MoveTo(X(Points[0].Date), Y((double)Points[0].NetInvested));
        for (var i = 1; i < Points.Count; i++)
        {
            net.LineTo(X(Points[i].Date), Y((double)Points[i - 1].NetInvested));
            net.LineTo(X(Points[i].Date), Y((double)Points[i].NetInvested));
        }
        canvas.StrokeColor = netColor;
        canvas.StrokeSize = 2;
        canvas.StrokeDashPattern = [5, 3];
        canvas.DrawPath(net);

        // Valor: línea entre actualizaciones, con un punto en cada una.
        var values = Points.Where(p => p.Value is not null).ToList();
        canvas.StrokeDashPattern = null;
        canvas.StrokeColor = valueColor;
        canvas.StrokeSize = 2.5f;
        if (values.Count > 1)
        {
            var path = new PathF();
            path.MoveTo(X(values[0].Date), Y((double)values[0].Value!.Value));
            foreach (var p in values.Skip(1)) path.LineTo(X(p.Date), Y((double)p.Value!.Value));
            canvas.DrawPath(path);
        }
        canvas.FillColor = valueColor;
        foreach (var p in values)
            canvas.FillCircle(X(p.Date), Y((double)p.Value!.Value), values.Count > 40 ? 2 : 3.5f);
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
