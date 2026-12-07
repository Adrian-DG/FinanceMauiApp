using System.Globalization;

namespace FinanceApp.Services;

/// <summary>Conversión tolerante de texto a números (acepta "1,234.56", "1234,56", "1234.56").</summary>
public static class Parse
{
    public static bool TryDecimal(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().Replace(" ", "").Replace("RD$", "").Replace("US$", "").Replace("$", "");

        var lastDot = s.LastIndexOf('.');
        var lastComma = s.LastIndexOf(',');
        if (lastComma > lastDot)
        {
            // La coma es el separador decimal si va seguida de 1-2 dígitos; si no, es de miles.
            var decimals = s.Length - lastComma - 1;
            s = decimals is 1 or 2 && lastDot < 0
                ? s.Replace(',', '.')
                : lastDot >= 0 ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        }
        else
        {
            s = s.Replace(",", "");
        }
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    public static decimal Decimal(string? text) => TryDecimal(text, out var v) ? v : 0;

    public static string Text(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static int Int(string? text, int fallback = 0) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
