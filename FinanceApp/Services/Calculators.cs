using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Calendario laboral: excluye sábados, domingos y feriados.</summary>
public class BusinessCalendar
{
    private readonly HashSet<DateTime> _holidays;

    public BusinessCalendar(IEnumerable<Holiday> holidays)
    {
        _holidays = holidays.Select(h => h.Date.Date).ToHashSet();
    }

    public bool IsBusinessDay(DateTime date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(date.Date);

    public DateTime Adjust(DateTime date, DateAdjustment rule)
    {
        var step = rule == DateAdjustment.NextBusinessDay ? 1 : -1;
        var d = date.Date;
        while (!IsBusinessDay(d))
            d = d.AddDays(step);
        return d;
    }

    /// <summary>Fecha con un día del mes, limitado al último día (ej. 31 en febrero → 28/29).</summary>
    public static DateTime DayInMonth(int year, int month, int day) =>
        new(year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(year, month)));
}

public record CardCycle(DateTime Cutoff, DateTime PaymentDue);

public record CurrencyBalance(Currency Currency, decimal Limit, decimal Current, decimal AtCutoff, decimal PendingFromCutoff)
{
    public decimal Available => Limit - Current;
}

public record CardStatus(
    CreditCard Card,
    CardCycle LastCycle,
    CardCycle NextCycle,
    CurrencyBalance Dop,
    CurrencyBalance Usd)
{
    /// <summary>Próxima fecha de pago relevante (la del último corte si aún no ha pasado).</summary>
    public DateTime UpcomingPayment => LastCycle.PaymentDue >= DateTime.Today ? LastCycle.PaymentDue : NextCycle.PaymentDue;
}

public static class CardCalculator
{
    /// <summary>Corte (ajustado) de un mes específico y su fecha límite de pago.</summary>
    public static CardCycle CycleFor(CreditCard card, int year, int month, BusinessCalendar cal)
    {
        var cutoff = cal.Adjust(BusinessCalendar.DayInMonth(year, month, card.CutoffDay), card.CutoffAdjustment);
        var payment = cal.Adjust(cutoff.AddDays(card.PaymentDueDays), card.PaymentAdjustment);
        return new CardCycle(cutoff, payment);
    }

    /// <summary>Último corte ocurrido (≤ fecha) y el próximo corte (&gt; fecha).</summary>
    public static (CardCycle Last, CardCycle Next) Cycles(CreditCard card, DateTime date, BusinessCalendar cal)
    {
        var month = new DateTime(date.Year, date.Month, 1);
        var current = CycleFor(card, month.Year, month.Month, cal);
        if (current.Cutoff <= date.Date)
        {
            var next = month.AddMonths(1);
            return (current, CycleFor(card, next.Year, next.Month, cal));
        }
        var prev = month.AddMonths(-1);
        return (CycleFor(card, prev.Year, prev.Month, cal), current);
    }

    /// <summary>Ciclos cuyo pago vence dentro del rango.</summary>
    public static IEnumerable<CardCycle> CyclesWithPaymentIn(CreditCard card, DateTime from, DateTime to, BusinessCalendar cal)
    {
        var m = new DateTime(from.Year, from.Month, 1).AddMonths(-2);
        var end = new DateTime(to.Year, to.Month, 1).AddMonths(1);
        for (; m <= end; m = m.AddMonths(1))
        {
            var c = CycleFor(card, m.Year, m.Month, cal);
            if (c.PaymentDue >= from.Date && c.PaymentDue <= to.Date)
                yield return c;
        }
    }

    public static decimal SignedAmount(CardTransaction t) => t.Type == TransactionType.Payment ? -t.Amount : t.Amount;

    public static CardStatus Status(CreditCard card, IReadOnlyList<CardTransaction> txs, BusinessCalendar cal, DateTime? today = null)
    {
        var day = (today ?? DateTime.Today).Date;
        var (last, next) = Cycles(card, day, cal);
        return new CardStatus(card, last, next,
            Balance(Currency.DOP, card.LimitDop, txs, last.Cutoff),
            Balance(Currency.USD, card.LimitUsd, txs, last.Cutoff));
    }

    private static CurrencyBalance Balance(Currency c, decimal limit, IReadOnlyList<CardTransaction> txs, DateTime lastCutoff)
    {
        var list = txs.Where(t => t.Currency == c).ToList();
        var current = list.Sum(SignedAmount);
        var atCutoff = list.Where(t => t.Date.Date <= lastCutoff).Sum(SignedAmount);
        var paidAfter = list.Where(t => t.Date.Date > lastCutoff && t.Type == TransactionType.Payment).Sum(t => t.Amount);
        var pending = Math.Max(0, atCutoff - paidAfter);
        return new CurrencyBalance(c, limit, current, atCutoff, pending);
    }
}

public record AmortizationRow(int Number, DateTime Date, decimal Payment, decimal Interest, decimal Principal, decimal Balance)
{
    /// <summary>Cuota pagada (confirmada por el usuario o anterior al período de seguimiento).</summary>
    public bool IsPaid { get; init; }
}

public static class LoanCalculator
{
    public static int Installments(Loan loan) =>
        loan.Frequency == LoanFrequency.SemiMonthly ? loan.TermMonths * 2 : loan.TermMonths;

    public static decimal PeriodRate(Loan loan) =>
        loan.AnnualRate / 100m / (loan.Frequency == LoanFrequency.SemiMonthly ? 24m : 12m);

    /// <summary>Cuota fija (sistema francés).</summary>
    public static decimal Payment(Loan loan)
    {
        var n = Installments(loan);
        if (n <= 0 || loan.Principal <= 0) return 0;
        var r = (double)PeriodRate(loan);
        if (r == 0) return Math.Round(loan.Principal / n, 2);
        var p = (double)loan.Principal * r / (1 - Math.Pow(1 + r, -n));
        return Math.Round((decimal)p, 2);
    }

    /// <summary>Fechas de pago: días de pago posteriores a la fecha de inicio, ajustadas a día laborable.</summary>
    public static IEnumerable<DateTime> PaymentDates(Loan loan, BusinessCalendar cal)
    {
        var n = Installments(loan);
        var days = loan.Frequency == LoanFrequency.SemiMonthly
            ? new[] { loan.PaymentDay, loan.SecondPaymentDay }.Distinct().OrderBy(d => d).ToArray()
            : new[] { loan.PaymentDay };

        var count = 0;
        var month = new DateTime(loan.StartDate.Year, loan.StartDate.Month, 1);
        while (count < n)
        {
            foreach (var d in days)
            {
                var date = BusinessCalendar.DayInMonth(month.Year, month.Month, d);
                if (date <= loan.StartDate.Date) continue;
                yield return cal.Adjust(date, DateAdjustment.NextBusinessDay);
                if (++count >= n) yield break;
            }
            month = month.AddMonths(1);
        }
    }

    /// <param name="isPaid">Indica si la cuota de una fecha está pagada. Por defecto: fecha anterior a hoy.</param>
    public static List<AmortizationRow> Schedule(Loan loan, BusinessCalendar cal, Func<DateTime, bool>? isPaid = null)
    {
        isPaid ??= d => d.Date < DateTime.Today;
        var rows = new List<AmortizationRow>();
        var payment = Payment(loan);
        var rate = PeriodRate(loan);
        var balance = loan.Principal;
        var n = Installments(loan);
        var i = 0;
        foreach (var date in PaymentDates(loan, cal))
        {
            i++;
            var interest = Math.Round(balance * rate, 2);
            var principal = i == n ? balance : payment - interest;
            var pay = i == n ? principal + interest : payment;
            balance -= principal;
            rows.Add(new AmortizationRow(i, date, pay, interest, principal, Math.Max(0, balance)) { IsPaid = isPaid(date) });
        }
        return rows;
    }

    /// <summary>Balance pendiente: capital original menos el capital de las cuotas pagadas.</summary>
    public static decimal CurrentBalance(List<AmortizationRow> schedule, Loan loan) =>
        Math.Max(0, loan.Principal - schedule.Where(r => r.IsPaid).Sum(r => r.Principal));
}

public static class RecurrenceCalculator
{
    /// <summary>Fechas en que ocurre un ingreso/gasto dentro del rango [from, to].</summary>
    public static IEnumerable<DateTime> Occurrences(RecurringItem item, DateTime from, DateTime to)
    {
        if (!item.IsActive) yield break;
        var start = item.StartDate.Date;
        var end = item.EndDate?.Date is { } e && e < to.Date ? e : to.Date;
        var begin = from.Date > start ? from.Date : start;
        if (begin > end) yield break;

        switch (item.Frequency)
        {
            case Frequency.Once:
                if (start >= from.Date && start <= end) yield return start;
                break;

            case Frequency.Weekly:
            case Frequency.Biweekly:
                var step = item.Frequency == Frequency.Weekly ? 7 : 14;
                var diff = (begin - start).Days;
                var first = start.AddDays((diff + step - 1) / step * step);
                for (var d = first; d <= end; d = d.AddDays(step))
                    yield return d;
                break;

            case Frequency.SemiMonthly:
            case Frequency.Monthly:
                var days = item.Frequency == Frequency.Monthly
                    ? new[] { item.Day1 }
                    : new[] { item.Day1, item.Day2 }.Distinct().OrderBy(x => x).ToArray();
                for (var m = new DateTime(begin.Year, begin.Month, 1); m <= end; m = m.AddMonths(1))
                    foreach (var day in days)
                    {
                        var d = BusinessCalendar.DayInMonth(m.Year, m.Month, day);
                        if (d >= begin && d <= end) yield return d;
                    }
                break;

            case Frequency.Yearly:
                for (var y = begin.Year; y <= end.Year; y++)
                {
                    var d = BusinessCalendar.DayInMonth(y, start.Month, start.Day);
                    if (d >= begin && d <= end) yield return d;
                }
                break;
        }
    }

    /// <summary>Equivalente mensual aproximado de un monto recurrente.</summary>
    public static decimal MonthlyEquivalent(RecurringItem item) => !item.IsActive ? 0 : item.Frequency switch
    {
        Frequency.Weekly => item.Amount * 52m / 12m,
        Frequency.Biweekly => item.Amount * 26m / 12m,
        Frequency.SemiMonthly => item.Amount * 2,
        Frequency.Monthly => item.Amount,
        Frequency.Yearly => item.Amount / 12m,
        _ => 0
    };
}
