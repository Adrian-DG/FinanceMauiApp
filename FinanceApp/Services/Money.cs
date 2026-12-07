using System.Globalization;
using FinanceApp.Models;

namespace FinanceApp.Services;

public static class Money
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public static string Symbol(Currency c) => c == Currency.USD ? "US$" : "RD$";

    public static string Format(decimal amount, Currency c) =>
        $"{Symbol(c)} {amount.ToString("N2", Culture)}";

    public static string Date(DateTime d) => d.ToString("ddd dd/MM/yyyy", Culture);

    public static string ShortDate(DateTime d) => d.ToString("dd/MM/yyyy", Culture);

    /// <summary>Tasa USD → DOP guardada en preferencias.</summary>
    public static decimal UsdRate
    {
        get => decimal.TryParse(Preferences.Default.Get("UsdRate", "60"), NumberStyles.Number, CultureInfo.InvariantCulture, out var r) && r > 0 ? r : 60m;
        set => Preferences.Default.Set("UsdRate", value.ToString(CultureInfo.InvariantCulture));
    }

    public static decimal ToDop(decimal amount, Currency c) => c == Currency.USD ? amount * UsdRate : amount;
}
