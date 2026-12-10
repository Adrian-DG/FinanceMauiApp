using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Saldo proyectado al final de un día.</summary>
public record CashFlowPoint(DateTime Date, decimal Balance);

/// <summary>Un día con movimientos programados y el saldo con que termina.</summary>
public record CashFlowDay(DateTime Date, decimal StartBalance, decimal EndBalance, IReadOnlyList<ScheduledItem> Items)
{
    public decimal Net => EndBalance - StartBalance;
}

/// <summary>Proyección del saldo de una moneda, día a día.</summary>
public record CashFlowSeries(
    Currency Currency,
    decimal StartBalance,
    decimal Minimum,
    IReadOnlyList<CashFlowPoint> Points,
    IReadOnlyList<CashFlowDay> Days)
{
    public CashFlowPoint Lowest => Points.MinBy(p => p.Balance)!;
    public CashFlowPoint End => Points[^1];
    /// <summary>Primer día en que el saldo queda por debajo de cero.</summary>
    public CashFlowPoint? FirstBelowZero => Points.FirstOrDefault(p => p.Balance < 0);
    /// <summary>Primer día en que el saldo queda por debajo del mínimo configurado (si hay uno).</summary>
    public CashFlowPoint? FirstBelowMinimum => Minimum > 0 ? Points.FirstOrDefault(p => p.Balance < Minimum) : null;
}

public static class CashFlowCalculator
{
    /// <summary>
    /// Saldo día a día desde <paramref name="today"/> hasta <paramref name="horizon"/>. Lo vencido sin confirmar
    /// se cuenta hoy (se espera que ocurra en cualquier momento).
    /// </summary>
    public static CashFlowSeries Build(Currency currency, decimal startBalance, decimal minimum,
        IEnumerable<ScheduledItem> items, DateTime today, DateTime horizon)
    {
        today = today.Date;
        var byDay = items
            .Where(i => i.Currency == currency && i.Date.Date <= horizon.Date)
            .GroupBy(i => i.Date.Date < today ? today : i.Date.Date)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ScheduledItem>)g.OrderBy(i => i.Amount).ToList());

        var points = new List<CashFlowPoint>();
        var days = new List<CashFlowDay>();
        var balance = startBalance;
        for (var d = today; d <= horizon.Date; d = d.AddDays(1))
        {
            if (byDay.TryGetValue(d, out var list))
            {
                var start = balance;
                balance += list.Sum(i => i.Amount);
                days.Add(new CashFlowDay(d, start, balance, list));
            }
            points.Add(new CashFlowPoint(d, balance));
        }
        return new CashFlowSeries(currency, startBalance, minimum, points, days);
    }
}

/// <summary>Proyección del flujo de caja de las cuentas a partir de lo programado.</summary>
public class CashFlowService(Database db, PlanningService planning)
{
    public static decimal MinimumFor(Currency c) =>
        Parse.Decimal(Preferences.Default.Get($"CashFlow.Minimum.{c}", "0"));

    public static void SetMinimum(Currency c, decimal value) =>
        Preferences.Default.Set($"CashFlow.Minimum.{c}", Parse.Text(Math.Max(0, value)));

    /// <summary>
    /// Proyecta el saldo de cada moneda con cuentas o movimientos programados. <paramref name="extra"/> agrega
    /// movimientos hipotéticos (simulación) que no se guardan.
    /// </summary>
    public async Task<List<CashFlowSeries>> ProjectAsync(int days, IEnumerable<ScheduledItem>? extra = null)
    {
        var today = DateTime.Today;
        var horizon = today.AddDays(days);
        var accounts = await db.GetAllAsync<SavingsAccount>();
        var balances = await planning.GetBalancesAsync();
        var items = await planning.GetScheduledAsync(PlanningService.PendingSince, horizon);
        if (extra is not null) items.AddRange(extra);
        items = await ShiftCardChargesAsync(items);

        var currencies = accounts.Select(a => a.Currency).Concat(items.Select(i => i.Currency)).Distinct().Order().ToList();
        if (currencies.Count == 0) currencies.Add(Currency.DOP);

        return currencies.Select(c => CashFlowCalculator.Build(c,
                accounts.Where(a => a.Currency == c).Sum(a => balances.GetValueOrDefault(a.Id)),
                MinimumFor(c), items, today, horizon))
            .ToList();
    }

    /// <summary>
    /// Un cargo programado a tarjeta (suscripción, gasto con tarjeta) no sale de la cuenta el día del cargo,
    /// sino cuando se paga la tarjeta: se mueve a la fecha límite de pago del corte en que se factura.
    /// </summary>
    private async Task<List<ScheduledItem>> ShiftCardChargesAsync(List<ScheduledItem> items)
    {
        if (!items.Any(i => i.IsCardCharge)) return items;
        var cards = (await db.GetAllAsync<CreditCard>()).ToDictionary(c => c.Id);
        var cal = await planning.GetCalendarAsync();
        return items.Select(i =>
        {
            if (!i.IsCardCharge || !cards.TryGetValue(i.CreditCardId, out var card)) return i;
            var due = CardCalculator.PaymentDueFor(card, i.Date, cal);
            return due == i.Date.Date ? i : i.WithDate(due);
        }).ToList();
    }
}
