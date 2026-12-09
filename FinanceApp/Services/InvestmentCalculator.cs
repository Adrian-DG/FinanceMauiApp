using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>
/// Un valor actualizado comparado con el anterior: el cambio descuenta los aportes y retiros
/// hechos entre ambos (no es ganancia poner más dinero).
/// </summary>
public record ValuationPoint(int EntryId, DateTime Date, decimal Value, decimal Change, decimal? ChangePercent, int Days)
{
    /// <summary>
    /// Tasa anual equivalente del período (simple, base 365, como la reportan las AFI):
    /// % de cambio × 365 / días. Null si no hay base o el período es de 0 días.
    /// </summary>
    public decimal? AnnualRate => ChangePercent is { } r && Days > 0 ? r * 365m / Days : null;
}

public record InvestmentSummary(
    decimal Contributed,
    decimal Withdrawn,
    decimal Distributions,
    decimal CurrentValue,
    DateTime? LastValuationDate,
    bool IsEstimated,
    IReadOnlyList<ValuationPoint> Valuations,
    decimal? AnnualReturn = null)
{
    // AnnualReturn: rendimiento anual efectivo (TIR) considerando fechas y montos de aportes,
    // retiros y rendimientos cobrados hasta el valor actual. Null si no se puede calcular.
    /// <summary>Dinero puesto neto (aportes − retiros).</summary>
    public decimal NetInvested => Contributed - Withdrawn;
    public bool HasValuation => LastValuationDate is not null;
    /// <summary>Ganancia = valor actual − neto invertido + rendimientos ya cobrados.</summary>
    public decimal Gain => CurrentValue - NetInvested + Distributions;
    public decimal? GainPercent => NetInvested > 0 ? Gain / NetInvested : Contributed > 0 ? Gain / Contributed : null;
    public ValuationPoint? LastChange => Valuations.Count > 0 ? Valuations[^1] : null;
}

/// <summary>Aviso de una inversión: vence pronto o hace falta actualizar su valor.</summary>
public record InvestmentNotice(int InvestmentId, string Name, string Text, bool IsMaturity, bool IsUrgent);

/// <summary>Un punto del gráfico de evolución: valor y neto aportado a una fecha.</summary>
public record InvestmentChartPoint(DateTime Date, decimal? Value, decimal NetInvested);

public static class InvestmentCalculator
{
    /// <summary>Avisos de vencimiento y de valor desactualizado (solo inversiones activas).</summary>
    public static List<InvestmentNotice> Notices(Investment inv, InvestmentSummary s, DateTime today)
    {
        var result = new List<InvestmentNotice>();
        if (inv.IsClosed) return result;
        today = today.Date;

        if (inv.MaturityDate is { } m)
        {
            var days = (m.Date - today).Days;
            if (days < 0)
                result.Add(new(inv.Id, inv.Name, $"{inv.Name} venció el {Money.ShortDate(m)}: registre el rescate, renuévela o márquela como liquidada.", true, true));
            else if (inv.MaturityReminderDays >= 0 && days <= inv.MaturityReminderDays)
                result.Add(new(inv.Id, inv.Name, $"{inv.Name} vence {WhenText(days)} ({Money.ShortDate(m)}).", true, days <= 1));
        }

        if (inv.ValuationReminderDays > 0)
        {
            if (s.LastValuationDate is { } last)
            {
                var age = (today - last.Date).Days;
                if (age >= inv.ValuationReminderDays)
                    result.Add(new(inv.Id, inv.Name, $"Actualice el valor de {inv.Name}: el último es de hace {age} días.", false, false));
            }
            else if ((today - inv.StartDate.Date).Days >= inv.ValuationReminderDays)
            {
                result.Add(new(inv.Id, inv.Name, $"Registre el valor actual de {inv.Name} para calcular su ganancia.", false, false));
            }
        }
        return result;
    }

    /// <summary>Fecha en que conviene pedir el próximo valor (null si el recordatorio está apagado).</summary>
    public static DateTime? NextValuationDue(Investment inv, InvestmentSummary s) =>
        inv.IsClosed || inv.ValuationReminderDays <= 0 ? null
        : (s.LastValuationDate ?? inv.StartDate).Date.AddDays(inv.ValuationReminderDays);

    private static string WhenText(int days) => days switch { 0 => "hoy", 1 => "mañana", _ => $"en {days} días" };

    /// <summary>
    /// Serie para el gráfico: en cada fecha con movimientos, el neto aportado (aportes − retiros) y el valor
    /// si ese día se actualizó. Si el valor actual es estimado, se agrega un punto hoy.
    /// </summary>
    public static List<InvestmentChartPoint> ChartSeries(IEnumerable<InvestmentEntry> entries, InvestmentSummary s, DateTime today)
    {
        var points = new List<InvestmentChartPoint>();
        decimal net = 0;
        foreach (var day in Ordered(entries).GroupBy(e => e.Date.Date))
        {
            decimal? value = null;
            foreach (var e in day)
            {
                switch (e.Type)
                {
                    case InvestmentEntryType.Contribution: net += e.Amount; break;
                    case InvestmentEntryType.Withdrawal: net -= e.Amount; break;
                    case InvestmentEntryType.Valuation: value = e.Amount; break;
                }
            }
            points.Add(new InvestmentChartPoint(day.Key, value, net));
        }
        if (points.Count > 0 && (s.IsEstimated || points[^1].Date < today.Date))
            points.Add(new InvestmentChartPoint(today.Date, s.HasValuation || s.IsEstimated ? s.CurrentValue : null, net));
        return points;
    }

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

        decimal? annual = null;
        if (lastDate is not null || estimated)
        {
            var list = Ordered(entries);
            var flows = new List<(DateTime Date, double Amount)>();
            foreach (var e in list)
            {
                switch (e.Type)
                {
                    case InvestmentEntryType.Contribution: flows.Add((e.Date.Date, -(double)e.Amount)); break;
                    case InvestmentEntryType.Withdrawal: flows.Add((e.Date.Date, (double)e.Amount)); break;
                    case InvestmentEntryType.Distribution: flows.Add((e.Date.Date, (double)e.Amount)); break;
                }
            }
            // El valor actual se toma como si se rescatara hoy (estimado) o en la fecha del último registro.
            var end = estimated ? day : list.Max(e => e.Date.Date);
            flows.Add((end, (double)current));
            annual = Xirr(flows);
        }

        return new InvestmentSummary(contributed, withdrawn, distributions, current, lastDate, estimated, points, annual);
    }

    /// <summary>
    /// Tasa interna de retorno anual (base 365) por bisección. Requiere al menos 7 días
    /// entre el primer y el último flujo, y flujos de signo opuesto.
    /// </summary>
    public static decimal? Xirr(IReadOnlyList<(DateTime Date, double Amount)> flows)
    {
        if (flows.Count < 2 || !flows.Any(f => f.Amount < 0) || !flows.Any(f => f.Amount > 0)) return null;
        var t0 = flows.Min(f => f.Date);
        if ((flows.Max(f => f.Date) - t0).TotalDays < 7) return null;

        double Npv(double rate) => flows.Sum(f => f.Amount / Math.Pow(1 + rate, (f.Date - t0).TotalDays / 365.0));

        double lo = -0.99, hi = 10; // −99 % a +1000 % anual
        double fLo = Npv(lo), fHi = Npv(hi);
        if (double.IsNaN(fLo) || double.IsNaN(fHi) || Math.Sign(fLo) == Math.Sign(fHi)) return null;
        for (var i = 0; i < 200 && hi - lo > 1e-10; i++)
        {
            var mid = (lo + hi) / 2;
            var fMid = Npv(mid);
            if (Math.Sign(fMid) == Math.Sign(fLo)) { lo = mid; fLo = fMid; }
            else hi = mid;
        }
        return (decimal)Math.Round((lo + hi) / 2, 6);
    }
}
