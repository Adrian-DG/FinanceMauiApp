namespace FinanceApp.Services;

/// <summary>
/// Sustituto de Money (que depende de MAUI) con lo mínimo que usan los archivos enlazados.
/// En las pruebas no hay conversión de moneda.
/// </summary>
public static class Money
{
    public static decimal ToDop(decimal amount, FinanceApp.Models.Currency currency) => amount;
}
