using System.Globalization;
using FinanceApp.Services;

namespace FinanceApp.Views;

/// <summary>
/// Gráfico de línea del saldo proyectado: línea de cero, línea del mínimo (si hay) y el punto más bajo marcado.
/// Se dibuja con Microsoft.Maui.Graphics, sin librerías externas.
/// </summary>
public class CashFlowChart : IDrawable
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public IReadOnlyList<CashFlowPoint> Points { get; set; } = [];
    public decimal Minimum { get; set; }
    /// <summary>Proyección de comparación (p. ej. sin la simulación): se dibuja punteada, detrás de <see cref="Points"/>.</summary>
    public IReadOnlyList<CashFlowPoint> BaselinePoints { get; set; } = [];

    private static Color Res(string key, Color fallback) =>
        Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;

    private static bool Dark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (Points.Count < 2) return;

        var line = Dark ? Res("PrimaryDark", Colors.Teal) : Res("Primary", Colors.Teal);
        var negative = Dark ? Res("NegativeDark", Colors.Red) : Res("Negative", Colors.Red);
        var warning = Res("Warning", Colors.Orange);
        var muted = Dark ? Color.FromArgb("#9CA3AF") : Color.FromArgb("#6B7280");
        var grid = Dark ? Color.FromArgb("#374151") : Color.FromArgb("#E5E7EB");

        const float left = 64, right = 12, top = 12, bottom = 24;
        var w = rect.Width - left - right;
        var h = rect.Height - top - bottom;
        if (w <= 0 || h <= 0) return;

        var values = Points.Select(p => (double)p.Balance).ToList();
        var baseline = BaselinePoints.Count == Points.Count ? BaselinePoints.Select(p => (double)p.Balance).ToList() : [];
        var all = values.Concat(baseline).ToList();
        var lo = Math.Min(all.Min(), 0);
        var hi = Math.Max(all.Max(), (double)Minimum);
        if (Minimum > 0) lo = Math.Min(lo, (double)Minimum);
        if (hi - lo < 1) hi = lo + 1;
        var pad = (hi - lo) * 0.08;
        hi += pad;
        if (lo < 0) lo -= pad;

        float X(int i) => left + w * i / (Points.Count - 1);
        float Y(double v) => top + (float)((hi - v) / (hi - lo)) * h;

        canvas.FontSize = 10;

        // Rejilla y etiquetas del eje Y (4 tramos).
        for (var k = 0; k <= 4; k++)
        {
            var v = lo + (hi - lo) * k / 4;
            var y = Y(v);
            canvas.StrokeColor = grid;
            canvas.StrokeSize = 1;
            canvas.StrokeDashPattern = null;
            canvas.DrawLine(left, y, left + w, y);
            canvas.FontColor = muted;
            canvas.DrawString(Short(v), 0, y - 7, left - 6, 14, HorizontalAlignment.Right, VerticalAlignment.Center);
        }

        // Fechas: inicio, mitad y fin.
        canvas.FontColor = muted;
        foreach (var i in new[] { 0, (Points.Count - 1) / 2, Points.Count - 1 })
        {
            var text = Points[i].Date.ToString("dd MMM", Culture);
            var align = i == 0 ? HorizontalAlignment.Left : i == Points.Count - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            var x = align switch { HorizontalAlignment.Left => X(i), HorizontalAlignment.Right => X(i) - 80, _ => X(i) - 40 };
            canvas.DrawString(text, x, top + h + 6, 80, 14, align, VerticalAlignment.Top);
        }

        // Línea de cero.
        canvas.StrokeColor = negative;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = [4, 3];
        canvas.DrawLine(left, Y(0), left + w, Y(0));

        // Mínimo configurado.
        if (Minimum > 0)
        {
            canvas.StrokeColor = warning;
            canvas.DrawLine(left, Y((double)Minimum), left + w, Y((double)Minimum));
        }

        // Saldo proyectado (escalonado: el saldo cambia de un día a otro).
        PathF Steps(List<double> v)
        {
            var p = new PathF();
            p.MoveTo(X(0), Y(v[0]));
            for (var i = 1; i < v.Count; i++)
            {
                p.LineTo(X(i), Y(v[i - 1]));
                p.LineTo(X(i), Y(v[i]));
            }
            return p;
        }
        if (baseline.Count > 0)
        {
            canvas.StrokeDashPattern = [5, 4];
            canvas.StrokeColor = muted;
            canvas.StrokeSize = 1.5f;
            canvas.DrawPath(Steps(baseline));
        }
        canvas.StrokeDashPattern = null;
        canvas.StrokeColor = line;
        canvas.StrokeSize = 2;
        canvas.DrawPath(Steps(values));

        // Punto más bajo.
        var low = values.IndexOf(values.Min());
        var color = values[low] < 0 ? negative : Minimum > 0 && values[low] < (double)Minimum ? warning : line;
        canvas.FillColor = color;
        canvas.FillCircle(X(low), Y(values[low]), 4);
        canvas.FontColor = color;
        var label = $"Mínimo {Short(values[low])} · {Points[low].Date.ToString("dd/MM", Culture)}";
        var lx = Math.Clamp(X(low) - 70, left, left + w - 140);
        var ly = Y(values[low]) + 8 > top + h - 14 ? Y(values[low]) - 20 : Y(values[low]) + 6;
        canvas.DrawString(label, lx, ly, 140, 14, HorizontalAlignment.Center, VerticalAlignment.Top);
    }

    /// <summary>Monto abreviado para el eje: 1.2M, 35k, −8k.</summary>
    private string Short(double v)
    {
        var a = Math.Abs(v);
        var sign = v < 0 ? "−" : "";
        var text = a >= 1_000_000 ? (a / 1_000_000).ToString("0.#", Culture) + "M"
            : a >= 1_000 ? (a / 1_000).ToString("0.#", Culture) + "k"
            : a.ToString("0", Culture);
        return $"{sign}{text}";
    }
}
