namespace FinanceApp.Services;

/// <summary>
/// Sustituto de Money (que depende de MAUI) con lo mínimo que usan los archivos enlazados.
/// En las pruebas no hay conversión de moneda.
/// </summary>
public static class Money
{
    public static decimal ToDop(decimal amount, FinanceApp.Models.Currency currency) => amount;

    public static string Format(decimal amount, FinanceApp.Models.Currency c) =>
        $"{(c == FinanceApp.Models.Currency.USD ? "US$" : "RD$")} {amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
}
