using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>
/// Un valor actualizado comparado con el anterior: el cambio descuenta los aportes y retiros
/// hechos entre ambos (no es ganancia poner más dinero).
/// </summary>
public record ValuationPoint(int EntryId, DateTime Date, decimal Value, decimal Change, decimal? ChangePercent, int Days);

public record InvestmentSummary(
    decimal Contributed,
    decimal Withdrawn,
    decimal Distributions,
    decimal CurrentValue,
    DateTime? LastValuationDate,
    bool IsEstimated,
    IReadOnlyList<ValuationPoint> Valuations)
{
    /// <summary>Dinero puesto neto (aportes − retiros).</summary>
    public decimal NetInvested => Contributed - Withdrawn;
    public bool HasValuation => LastValuationDate is not null;
    /// <summary>Ganancia = valor actual − neto invertido + rendimientos ya cobrados.</summary>
    public decimal Gain => CurrentValue - NetInvested + Distributions;
    public decimal? GainPercent => NetInvested > 0 ? Gain / NetInvested : Contributed > 0 ? Gain / Contributed : null;
    public ValuationPoint? LastChange => Valuations.Count > 0 ? Valuations[^1] : null;
}

public static class InvestmentCalculator
{
    /// <summary>Orden cronológico; en el mismo día, los aportes/retiros antes que el valor actualizado.</summary>
    public static List<InvestmentEntry> Ordered(IEnumerable<InvestmentEntry> entries) =>
        entries.OrderBy(e => e.Date.Date)
               .ThenBy(e => e.Type == InvestmentEntryType.Valuation ? 1 : 0)
               .ThenBy(e => e.Id)
               .ToList();

    public static InvestmentSummary Summarize(Investment inv, IEnumerable<InvestmentEntry> entries, DateTime? today = null)
    {
        var day = (today ?? DateTime.Today).Date;
        decimal contributed = 0, withdrawn = 0, distributions = 0, flowsSince = 0;
        decimal? lastValue = null;
        DateTime? lastDate = null;
        DateTime? firstDate = null;
        var points = new List<ValuationPoint>();
        var flowsAfterValuation = new List<(DateTime Date, decimal Amount)>();

        foreach (var e in Ordered(entries))
        {
            firstDate ??= e.Date.Date;
            switch (e.Type)
            {
                case InvestmentEntryType.Contribution:
                    contributed += e.Amount;
                    flowsSince += e.Amount;
                    flowsAfterValuation.Add((e.Date.Date, e.Amount));
                    break;
                case InvestmentEntryType.Withdrawal:
                    withdrawn += e.Amount;
                    flowsSince -= e.Amount;
                    flowsAfterValuation.Add((e.Date.Date, -e.Amount));
                    break;
                case InvestmentEntryType.Distribution:
                    distributions += e.Amount; // se cobró: no cambia el valor del fondo
                    break;
                case InvestmentEntryType.Valuation:
                    var basis = (lastValue ?? 0) + flowsSince;
                    var change = e.Amount - basis;
                    var from = lastDate ?? firstDate ?? e.Date.Date;
                    points.Add(new ValuationPoint(e.Id, e.Date.Date, e.Amount, change,
                        basis > 0 ? change / basis : null, (e.Date.Date - from).Days));
                    lastValue = e.Amount;
                    lastDate = e.Date.Date;
                    flowsSince = 0;
                    flowsAfterValuation.Clear();
                    break;
            }
        }

        // Valor actual: el último valor actualizado más lo aportado/retirado después.
        var current = (lastValue ?? 0) + flowsSince;
        var estimated = false;

        // Ahorro complementario con tasa: se estima el interés desde el último valor conocido.
        if (inv.Kind == InvestmentKind.ComplementarySavings && inv.AnnualRate > 0)
        {
            var daily = (double)inv.AnnualRate / 100 / 365;
            decimal Grow(decimal amount, DateTime since) =>
                amount * (decimal)Math.Pow(1 + daily, Math.Max(0, (day - since).Days));
            var est = (lastValue is { } v ? Grow(v, lastDate!.Value) : 0)
                      + flowsAfterValuation.Sum(f => Grow(f.Amount, f.Date));
            est = Math.Round(est, 2);
            if (est != current)
            {
                current = est;
                estimated = true;
            }
        }

        return new InvestmentSummary(contributed, withdrawn, distributions, current, lastDate, estimated, points);
    }
}
