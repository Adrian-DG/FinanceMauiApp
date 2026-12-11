using System.Globalization;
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

    /// <summary>Fecha límite de pago del corte en que se factura un cargo hecho en <paramref name="chargeDate"/>.</summary>
    public static DateTime PaymentDueFor(CreditCard card, DateTime chargeDate, BusinessCalendar cal)
    {
        var month = new DateTime(chargeDate.Year, chargeDate.Month, 1);
        var cycle = CycleFor(card, month.Year, month.Month, cal);
        if (cycle.Cutoff < chargeDate.Date)
        {
            var next = month.AddMonths(1);
            cycle = CycleFor(card, next.Year, next.Month, cal);
        }
        return cycle.PaymentDue;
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

    /// <summary>
    /// Movimientos iniciales: lo facturado como cargo al corte; la diferencia con el saldo actual
    /// como consumo posterior al corte (si es mayor) o como pago ya hecho (si es menor).
    /// </summary>
    public static List<CardTransaction> OpeningTransactions(int cardId, DateTime lastCutoff, DateTime today,
        (decimal Cutoff, decimal Current) dop, (decimal Cutoff, decimal Current) usd)
    {
        var list = new List<CardTransaction>();
        var after = lastCutoff.AddDays(1) > today ? today : lastCutoff.AddDays(1);
        foreach (var ((cutoff, current), cur) in new[] { (dop, Currency.DOP), (usd, Currency.USD) })
        {
            if (cutoff > 0)
                list.Add(new CardTransaction
                {
                    CreditCardId = cardId, Date = lastCutoff, Amount = cutoff, Currency = cur,
                    Type = TransactionType.Charge, ExcludeFromRewards = true, Description = "Saldo inicial (al corte)"
                });
            var diff = current - cutoff;
            if (diff > 0)
                list.Add(new CardTransaction
                {
                    CreditCardId = cardId, Date = after, Amount = diff, Currency = cur,
                    Type = TransactionType.Charge, ExcludeFromRewards = true, Description = "Saldo inicial (después del corte)"
                });
            else if (diff < 0)
                list.Add(new CardTransaction
                {
                    CreditCardId = cardId, Date = after, Amount = -diff, Currency = cur,
                    Type = TransactionType.Payment, Description = "Saldo inicial (pagos desde el corte)"
                });
        }
        return list;
    }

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

// ---------------------------------------------------------------- Compras en cuotas

/// <summary>Cuota de una compra a cuotas, facturada en el corte indicado.</summary>
public record InstallmentRow(int Number, DateTime Cutoff, decimal Payment, decimal Interest, decimal Principal, decimal Balance);

public record InstallmentStatus(CardInstallment Plan, IReadOnlyList<InstallmentRow> Rows, int Billed)
{
    public Currency Currency => Plan.Currency;
    public decimal Payment => Rows.Count > 0 ? Rows[0].Payment : 0;
    /// <summary>Capital aún no facturado: es lo que ocupa de la línea de cuotas.</summary>
    public decimal RemainingPrincipal => Billed == 0 ? Plan.Amount : Billed >= Rows.Count ? 0 : Rows[Billed - 1].Balance;
    /// <summary>Lo que falta por facturar (capital + intereses).</summary>
    public decimal RemainingToPay => Rows.Skip(Billed).Sum(r => r.Payment);
    public decimal TotalInterest => Rows.Sum(r => r.Interest);
    public InstallmentRow? Next => Billed < Rows.Count ? Rows[Billed] : null;
    public bool IsFinished => Billed >= Rows.Count;
}

/// <summary>Línea de crédito para cuotas (en RD$): límite y capital pendiente de facturar, con los dólares convertidos.</summary>
public record InstallmentLine(decimal Limit, decimal Used)
{
    public decimal Available => Limit - Used;
}

public static class InstallmentCalculator
{
    /// <summary>
    /// Plan de cuotas (sistema francés; a 0 % son cuotas iguales). La primera cuota se factura
    /// en el primer corte en o después de la compra; luego una por cada corte.
    /// </summary>
    public static IReadOnlyList<InstallmentRow> Schedule(CardInstallment plan, CreditCard card, BusinessCalendar cal)
    {
        var rows = new List<InstallmentRow>();
        if (plan.Amount <= 0) return rows;
        var n = Math.Max(1, plan.Installments);
        var rate = Math.Max(0, plan.AnnualRate) / 1200m;
        var payment = LoanCalculator.Pmt(plan.Amount, rate, n);

        var month = new DateTime(plan.PurchaseDate.Year, plan.PurchaseDate.Month, 1);
        if (CardCalculator.CycleFor(card, month.Year, month.Month, cal).Cutoff < plan.PurchaseDate.Date)
            month = month.AddMonths(1);

        var balance = plan.Amount;
        for (var k = 1; k <= n; k++)
        {
            var m = month.AddMonths(k - 1);
            var cutoff = CardCalculator.CycleFor(card, m.Year, m.Month, cal).Cutoff;
            var interest = Math.Round(balance * rate, 2);
            var principal = k == n ? balance : Math.Min(balance, payment - interest);
            balance -= principal;
            rows.Add(new InstallmentRow(k, cutoff, principal + interest, interest, principal, balance));
        }
        return rows;
    }

    public static InstallmentStatus Status(CardInstallment plan, CreditCard card, BusinessCalendar cal, DateTime? today = null)
    {
        var day = (today ?? DateTime.Today).Date;
        var rows = Schedule(plan, card, cal);
        var billed = Math.Min(rows.Count, Math.Max(plan.BilledBefore, rows.Count(r => r.Cutoff <= day)));
        return new InstallmentStatus(plan, rows, billed);
    }

    /// <summary>Cuotas que ya debieron facturarse al registrar la compra (cortes ya pasados).</summary>
    public static int CutoffsPassed(CardInstallment plan, CreditCard card, BusinessCalendar cal, DateTime? today = null)
    {
        var day = (today ?? DateTime.Today).Date;
        return Schedule(plan, card, cal).Count(r => r.Cutoff <= day);
    }

    /// <summary>
    /// Cuotas facturadas hasta <paramref name="asOf"/> como cargos de la tarjeta (las anteriores al
    /// registro se omiten: ya forman parte del saldo que el usuario indicó).
    /// </summary>
    public static IEnumerable<CardTransaction> PostedCharges(CardInstallment plan, CreditCard card, BusinessCalendar cal, DateTime asOf)
    {
        var rows = Schedule(plan, card, cal);
        var name = string.IsNullOrWhiteSpace(plan.Description) ? "Compra en cuotas" : plan.Description;
        return rows
            .Where(r => r.Number > plan.BilledBefore && r.Cutoff <= asOf.Date)
            .Select(r => new CardTransaction
            {
                CreditCardId = card.Id,
                Date = r.Cutoff,
                Amount = r.Payment,
                Currency = plan.Currency,
                Type = TransactionType.Charge,
                CategoryId = plan.CategoryId,
                Description = $"{name} · cuota {r.Number}/{rows.Count}",
                ExcludeFromRewards = true,
                InstallmentPlanId = plan.Id
            });
    }

    /// <summary>Movimientos de la tarjeta más las cuotas facturadas hasta <paramref name="asOf"/>.</summary>
    public static List<CardTransaction> WithInstallments(CreditCard card, IEnumerable<CardTransaction> txs,
        IEnumerable<CardInstallment> plans, BusinessCalendar cal, DateTime asOf) =>
        txs.Concat(plans.SelectMany(p => PostedCharges(p, card, cal, asOf)))
           .OrderByDescending(t => t.Date)
           .ToList();
}

// ---------------------------------------------------------------- Puntos / millas

public record RewardsStatus(decimal Opening, decimal Earned, decimal Redeemed)
{
    public decimal Balance => Opening + Earned - Redeemed;
}

public static class RewardsCalculator
{
    /// <summary>Puntos de un consumo: por tramos completos (ej. RD$250 a 1 punto/RD$100 = 2 puntos).</summary>
    public static decimal PointsFor(CreditCard card, decimal amount, Currency currency)
    {
        if (!card.HasRewards || amount <= 0) return 0;
        var tranches = currency == Currency.USD && card.RewardsSpendUsd > 0
            ? Math.Floor(amount / card.RewardsSpendUsd)
            : Math.Floor(Money.ToDop(amount, currency) / card.RewardsSpendDop);
        return tranches * card.RewardsPerSpend;
    }

    public static decimal PointsFor(CreditCard card, CardTransaction t) =>
        t.Type == TransactionType.Charge && !t.ExcludeFromRewards && !t.IsInstallment ? PointsFor(card, t.Amount, t.Currency) : 0;

    /// <summary>Saldo = puntos a la fecha del saldo + generados después − canjeados.</summary>
    public static RewardsStatus Status(CreditCard card, IEnumerable<CardTransaction> txs, IEnumerable<CardInstallment> plans)
    {
        var since = card.RewardsBalanceDate?.Date ?? DateTime.MinValue;
        var earned = txs.Where(t => t.Date.Date > since).Sum(t => PointsFor(card, t))
                   + plans.Where(p => p.PurchaseDate.Date > since).Sum(p => PointsFor(card, p.Amount, p.Currency));
        return new RewardsStatus(card.RewardsBalance, earned, card.RewardsRedeemed);
    }
}

/// <summary>Todo lo que se muestra de una tarjeta: saldos, movimientos (con cuotas), línea de cuotas y puntos.</summary>
public record CardLedger(
    CardStatus Status,
    List<CardTransaction> Transactions,
    List<InstallmentStatus> Plans,
    InstallmentLine Line,
    RewardsStatus Rewards)
{
    public bool HasUsd => Status.Card.LimitUsd > 0 || Transactions.Any(t => t.Currency == Currency.USD);
    public bool HasInstallmentLine => Status.Card.InstallmentLimit > 0 || Plans.Count > 0;

    public static CardLedger Build(CreditCard card, IReadOnlyList<CardTransaction> stored, IReadOnlyList<CardInstallment> plans,
        BusinessCalendar cal, DateTime? today = null)
    {
        var day = (today ?? DateTime.Today).Date;
        var txs = InstallmentCalculator.WithInstallments(card, stored, plans, cal, day);
        var status = CardCalculator.Status(card, txs, cal, day);
        var planStatus = plans.Select(p => InstallmentCalculator.Status(p, card, cal, day))
            .OrderBy(p => p.IsFinished).ThenByDescending(p => p.Plan.PurchaseDate).ToList();
        var line = new InstallmentLine(card.InstallmentLimit, planStatus.Sum(p => Money.ToDop(p.RemainingPrincipal, p.Currency)));
        return new CardLedger(status, txs, planStatus, line, RewardsCalculator.Status(card, stored, plans));
    }
}

public record AmortizationRow(int Number, DateTime Date, decimal Payment, decimal Interest, decimal Principal, decimal Balance)
{
    /// <summary>Cuota pagada (confirmada por el usuario o anterior al período de seguimiento).</summary>
    public bool IsPaid { get; init; }
    /// <summary>Tasa anual (%) aplicada a esta cuota.</summary>
    public decimal AnnualRate { get; init; }
    /// <summary>Abonos a capital realizados antes de esta cuota (ver <see cref="LoanPrepayment"/>).</summary>
    public decimal ExtraPrincipal { get; init; }
    /// <summary>Fila que solo registra el abono que saldó el préstamo (sin cuota).</summary>
    public bool IsPayoff => Payment == 0 && ExtraPrincipal > 0;
}

/// <summary>Nueva tasa anual (%) que rige a partir de un mes del plazo (1 = primer mes).</summary>
public record LoanRateChange(int FromMonth, decimal AnnualRate);

/// <summary>Tramo del plazo con una misma tasa (para resúmenes).</summary>
public record LoanRatePeriod(int FromMonth, int ToMonth, decimal AnnualRate, decimal Payment);

public static class LoanCalculator
{
    public static int Installments(Loan loan) =>
        loan.Frequency == LoanFrequency.SemiMonthly ? loan.TermMonths * 2 : loan.TermMonths;

    private static decimal PeriodsPerYear(Loan loan) => loan.Frequency == LoanFrequency.SemiMonthly ? 24m : 12m;

    /// <summary>Tasa del período al inicio del préstamo.</summary>
    public static decimal PeriodRate(Loan loan) => loan.AnnualRate / 100m / PeriodsPerYear(loan);

    // ------------------------------------------------------------ Tasa variable

    /// <summary>Cambios de tasa válidos (mes 2 al plazo), ordenados; si un mes se repite, gana el último.</summary>
    public static List<LoanRateChange> RateChanges(Loan loan)
    {
        if (string.IsNullOrWhiteSpace(loan.RateChanges)) return [];
        var result = new Dictionary<int, decimal>();
        foreach (var part in loan.RateChanges.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=');
            if (kv.Length == 2
                && int.TryParse(kv[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var month)
                && decimal.TryParse(kv[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var rate)
                && month >= 2 && month <= loan.TermMonths && rate >= 0)
                result[month] = rate;
        }
        return result.OrderBy(x => x.Key).Select(x => new LoanRateChange(x.Key, x.Value)).ToList();
    }

    public static string? FormatRateChanges(IEnumerable<LoanRateChange> changes)
    {
        var text = string.Join(";", changes.OrderBy(c => c.FromMonth)
            .Select(c => $"{c.FromMonth}={c.AnnualRate.ToString(CultureInfo.InvariantCulture)}"));
        return text.Length == 0 ? null : text;
    }

    public static bool HasVariableRate(Loan loan) => RateChanges(loan).Count > 0;

    /// <summary>Texto de la tasa: "18.2%" o "18.2% → 20.5% (mes 37)".</summary>
    public static string RateSummary(Loan loan) =>
        string.Join(" → ", RateChanges(loan).Select(c => $"{c.AnnualRate:0.##} % (mes {c.FromMonth})")
            .Prepend($"{loan.AnnualRate:0.##} %"));

    /// <summary>Mes del plazo (1..TermMonths) al que pertenece una cuota (1..n).</summary>
    public static int MonthOfInstallment(Loan loan, int installment) =>
        loan.Frequency == LoanFrequency.SemiMonthly ? (installment + 1) / 2 : installment;

    /// <summary>Primera cuota que corresponde a un mes del plazo.</summary>
    public static int FirstInstallmentOfMonth(Loan loan, int month) =>
        loan.Frequency == LoanFrequency.SemiMonthly ? (month - 1) * 2 + 1 : month;

    private static decimal AnnualRateAt(int month, decimal initial, List<LoanRateChange> changes) =>
        changes.LastOrDefault(c => c.FromMonth <= month)?.AnnualRate ?? initial;

    /// <summary>Tasa anual (%) vigente en una cuota.</summary>
    public static decimal AnnualRateAt(Loan loan, int installment) =>
        AnnualRateAt(MonthOfInstallment(loan, installment), loan.AnnualRate, RateChanges(loan));

    // ------------------------------------------------------------ Cuota

    /// <summary>Cuota fija (sistema francés) para un saldo, tasa del período y número de cuotas restantes.</summary>
    public static decimal Pmt(decimal balance, decimal periodRate, int remaining)
    {
        if (remaining <= 0 || balance <= 0) return 0;
        var r = (double)periodRate;
        if (r == 0) return Math.Round(balance / remaining, 2);
        var p = (double)balance * r / (1 - Math.Pow(1 + r, -remaining));
        return Math.Round((decimal)p, 2);
    }

    /// <summary>
    /// Tasa anual (%) que produce una cuota fija dada (sistema francés), con los decimales justos para reproducirla.
    /// null si la cuota no alcanza para pagar el monto en el plazo.
    /// </summary>
    public static decimal? AnnualRateForPayment(decimal principal, decimal payment, int installments, LoanFrequency frequency)
    {
        if (principal <= 0 || payment <= 0 || installments <= 0) return null;
        var perYear = frequency == LoanFrequency.SemiMonthly ? 24m : 12m;
        // Sin interés (o la cuota apenas cubre el capital, con redondeo de centavos).
        if (Pmt(principal, 0, installments) >= payment)
            return Pmt(principal, 0, installments) == payment ? 0 : null;

        // Bisección sobre la tasa del período: la cuota crece con la tasa.
        double lo = 0, hi = 1, target = (double)payment, pv = (double)principal;
        double Calc(double r) => pv * r / (1 - Math.Pow(1 + r, -installments));
        while (Calc(hi) < target && hi < 100) hi *= 2;
        for (var i = 0; i < 200; i++)
        {
            var mid = (lo + hi) / 2;
            if (Calc(mid) < target) lo = mid; else hi = mid;
        }
        // La tasa más corta (2 a 8 decimales) que reproduce exactamente la cuota indicada.
        var exact = (decimal)((lo + hi) / 2) * perYear * 100m;
        for (var d = 2; d <= 8; d++)
        {
            var candidate = Math.Round(exact, d);
            if (Pmt(principal, candidate / 100m / perYear, installments) == payment)
                return candidate;
        }
        return Math.Round(exact, 8);
    }

    /// <summary>Cuota inicial (con la tasa del primer tramo).</summary>
    public static decimal Payment(Loan loan) => Pmt(loan.Principal, PeriodRate(loan), Installments(loan));

    /// <summary>Monto de la próxima cuota pendiente (cambia si la tasa varió); la última si está saldado.</summary>
    public static decimal CurrentPayment(List<AmortizationRow> schedule, Loan loan) =>
        schedule.FirstOrDefault(r => !r.IsPaid)?.Payment ?? schedule.LastOrDefault()?.Payment ?? Payment(loan);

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

    /// <summary>
    /// Tabla de amortización (sistema francés). Cuando la tasa cambia, la cuota se recalcula con el
    /// saldo pendiente, la nueva tasa y las cuotas restantes.
    /// Los abonos realizados (<paramref name="prepayments"/>) bajan el saldo antes de su cuota: con
    /// "reducir plazo" se mantiene la cuota y el préstamo termina antes; con "reducir cuota" se recalcula
    /// la cuota para las cuotas restantes. Si un abono salda el préstamo se agrega una fila sin cuota.
    /// </summary>
    /// <param name="isPaid">
    /// Indica si una cuota (número, fecha) está pagada. Por defecto: las primeras
    /// <see cref="Loan.PaidInstallments"/> si se indicaron; si no, las de fecha anterior a hoy.
    /// </param>
    public static List<AmortizationRow> Schedule(Loan loan, BusinessCalendar cal, Func<int, DateTime, bool>? isPaid = null,
        IEnumerable<LoanPrepayment>? prepayments = null)
    {
        isPaid ??= loan.PaidInstallments is { } k ? (n, _) => n <= k : (_, d) => d.Date < DateTime.Today;
        var extras = (prepayments ?? []).Where(p => p.LoanId == loan.Id && p.Amount > 0)
            .OrderBy(p => p.BeforeInstallment).ThenBy(p => p.Date).ToList();
        var rows = new List<AmortizationRow>();
        var changes = RateChanges(loan);
        var perYear = PeriodsPerYear(loan);
        var balance = loan.Principal;
        var n = Installments(loan);
        var remaining = n;          // cuotas que faltan en el plan vigente (baja con "reducir plazo")
        decimal payment = 0;
        decimal? currentAnnual = null;
        var i = 0;
        foreach (var date in PaymentDates(loan, cal))
        {
            i++;
            var annual = AnnualRateAt(MonthOfInstallment(loan, i), loan.AnnualRate, changes);
            var rate = annual / 100m / perYear;
            if (currentAnnual != annual)
            {
                payment = Pmt(balance, rate, remaining);
                currentAnnual = annual;
            }

            // Abonos realizados antes de esta cuota.
            decimal extra = 0;
            foreach (var p in extras.Where(p => p.BeforeInstallment == i))
            {
                var applied = Math.Min(p.Amount, balance);
                balance -= applied;
                extra += applied;
                if (balance <= 0 || remaining <= 0) continue;
                if (p.Strategy == ExtraPaymentStrategy.ReducePayment)
                    payment = Pmt(balance, rate, remaining);
                else
                    remaining = Math.Max(1, Math.Min(remaining, LoanSimulator.Nper(balance, rate, payment)));
            }
            if (balance <= 0)
            {
                // El abono saldó el préstamo: no hay más cuotas.
                rows.Add(new AmortizationRow(i, date, 0, 0, 0, 0) { IsPaid = true, AnnualRate = annual, ExtraPrincipal = extra });
                break;
            }

            var interest = Math.Round(balance * rate, 2);
            var principal = remaining <= 1 ? balance : Math.Min(balance, payment - interest);
            balance -= principal;
            remaining--;
            rows.Add(new AmortizationRow(i, date, principal + interest, interest, principal, Math.Max(0, balance))
            {
                IsPaid = isPaid(i, date), AnnualRate = annual, ExtraPrincipal = extra
            });
            if (balance <= 0) break;
        }
        return rows;
    }

    /// <summary>Tramos de tasa con su cuota (a partir de una tabla de amortización).</summary>
    public static List<LoanRatePeriod> RatePeriods(Loan loan, List<AmortizationRow> schedule)
    {
        var result = new List<LoanRatePeriod>();
        foreach (var r in schedule)
        {
            var month = MonthOfInstallment(loan, r.Number);
            if (result.Count > 0 && result[^1].AnnualRate == r.AnnualRate)
                result[^1] = result[^1] with { ToMonth = month };
            else
                result.Add(new LoanRatePeriod(month, month, r.AnnualRate, r.Payment));
        }
        return result;
    }

    /// <summary>Balance pendiente: capital original menos el capital de las cuotas pagadas y los abonos realizados.</summary>
    public static decimal CurrentBalance(List<AmortizationRow> schedule, Loan loan) =>
        Math.Max(0, loan.Principal - schedule.Where(r => r.IsPaid).Sum(r => r.Principal) - schedule.Sum(r => r.ExtraPrincipal));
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
        Frequency.SemiMonthly => item.SplitSemiMonthly && item.Day1 != item.Day2 ? item.Amount : item.Amount * 2,
        Frequency.Monthly => item.Amount,
        Frequency.Yearly => item.Amount / 12m,
        _ => 0
    };
}
