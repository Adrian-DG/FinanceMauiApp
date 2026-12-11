using FinanceApp.Models;

namespace FinanceApp.Services;

// ====================================================================== Modelo (no se guarda)

public enum CommitmentKind
{
    Subscription = 0, // Suscripción
    Loan = 1,         // Préstamo (la cuota se calcula con capital, tasa y plazo)
    Debt = 2,         // Deuda (cuota acordada)
    OneTime = 3,      // Compra o pago único
    Other = 4,
    Property = 5      // Propiedad o terreno: inicial (de una vez o en cuotas), gastos de cierre y financiamiento
}

/// <summary>A qué corresponde un pago simulado.</summary>
public enum PaymentPart
{
    Regular = 0,      // Pago del compromiso (o cuota de un préstamo)
    DownPayment = 1,  // Inicial (o cuota del inicial)
    ClosingCosts = 2, // Gastos de cierre
    Financing = 3     // Cuota del financiamiento de una propiedad
}

/// <summary>Hasta cuándo se repite un compromiso.</summary>
public enum CommitmentEnd
{
    None = 0,      // Sin fin (p. ej. una suscripción)
    UntilDate = 1, // Hasta una fecha
    Count = 2      // Un número de pagos
}

/// <summary>Compromiso hipotético que se evalúa en el simulador de gastos. No se guarda en la base de datos.</summary>
public class SimulatedCommitment
{
    public string Name { get; set; } = string.Empty;
    public CommitmentKind Kind { get; set; }
    public Currency Currency { get; set; }

    /// <summary>Monto de cada pago (no aplica a préstamos: la cuota se calcula).</summary>
    public decimal Amount { get; set; }
    /// <summary>Una vez, quincenal o mensual.</summary>
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    /// <summary>Fecha del primer pago (o del gasto único). En un préstamo: fecha del desembolso.</summary>
    public DateTime StartDate { get; set; } = DateTime.Today;
    public int Day1 { get; set; } = 15;
    public int Day2 { get; set; } = 30;
    public CommitmentEnd End { get; set; }
    public DateTime? EndDate { get; set; }
    public int Count { get; set; }

    // ---- Préstamo
    public decimal Principal { get; set; }
    /// <summary>Tasa anual en %.</summary>
    public decimal AnnualRate { get; set; }
    public int TermMonths { get; set; } = 12;
    /// <summary>El capital se deposita en la cuenta (entra al flujo de caja el día del desembolso).</summary>
    public bool PrincipalToAccount { get; set; }

    // ---- Propiedad o terreno (StartDate = fecha del inicial o de su primera cuota)
    public decimal PropertyValue { get; set; }
    /// <summary>Inicial en % del valor.</summary>
    public decimal DownPaymentPercent { get; set; }
    /// <summary>Cuotas mensuales del inicial (0 = se paga de una vez).</summary>
    public int DownPaymentInstallments { get; set; }
    /// <summary>Gastos de cierre (monto), pagados al iniciar el financiamiento.</summary>
    public decimal ClosingCosts { get; set; }
    /// <summary>Inicio del financiamiento (p. ej. la entrega): la primera cuota es después de esta fecha.</summary>
    public DateTime FinancingStartDate { get; set; } = DateTime.Today;

    public decimal DownPayment => Math.Round(PropertyValue * DownPaymentPercent / 100m, 2);
    public decimal Financed => Math.Max(0, PropertyValue - DownPayment);

    public bool IsLoan => Kind == CommitmentKind.Loan;
    public bool IsProperty => Kind == CommitmentKind.Property;
    public bool IsOnce => !IsLoan && !IsProperty && (Kind == CommitmentKind.OneTime || Frequency == Frequency.Once);
    /// <summary>Se repite sin fecha de fin.</summary>
    public bool IsIndefinite => !IsLoan && !IsProperty && !IsOnce && End == CommitmentEnd.None;
    /// <summary>Tiene una cuota calculada con tasa y plazo (préstamo o financiamiento de una propiedad).</summary>
    public bool HasFinancing => IsLoan ? Principal > 0 : IsProperty && Financed > 0;
    /// <summary>Cuenta como cuota de deuda (préstamos, deudas y financiamientos) en el % del ingreso comprometido.</summary>
    public bool IsDebtPayment => Kind is CommitmentKind.Loan or CommitmentKind.Debt or CommitmentKind.Property;
}

/// <summary>Un pago de un compromiso simulado (monto positivo = sale dinero).</summary>
public record SimulatedPayment(DateTime Date, decimal Amount, decimal Interest = 0, PaymentPart Part = PaymentPart.Regular);

/// <summary>Resumen de un compromiso simulado (en su moneda).</summary>
/// <param name="PaymentAmount">Monto de cada pago (en un préstamo o propiedad, la cuota del financiamiento).</param>
/// <param name="MonthlyEquivalent">Equivalente mensual del pago recurrente (en una propiedad, del financiamiento).</param>
public record CommitmentSummary(
    SimulatedCommitment Commitment,
    IReadOnlyList<SimulatedPayment> Payments,
    decimal PaymentAmount,
    decimal MonthlyEquivalent)
{
    public DateTime? FirstDate => Payments.Count > 0 ? Payments[0].Date : null;
    public DateTime? LastDate => Commitment.IsIndefinite || Payments.Count == 0 ? null : Payments[^1].Date;
    /// <summary>Total a pagar (null si no tiene fin).</summary>
    public decimal? Total => Commitment.IsIndefinite ? null : Payments.Sum(p => p.Amount);
    public decimal Interest => Payments.Sum(p => p.Interest);

    public IEnumerable<SimulatedPayment> PaymentsOf(PaymentPart part) => Payments.Where(p => p.Part == part);
    public decimal TotalOf(PaymentPart part) => PaymentsOf(part).Sum(p => p.Amount);

    /// <summary>Cuota mensual del inicial (0 si se paga de una vez).</summary>
    public decimal DownPaymentInstallment =>
        Commitment.IsProperty && Commitment.DownPaymentInstallments > 0 ? PaymentsOf(PaymentPart.DownPayment).FirstOrDefault()?.Amount ?? 0 : 0;

    /// <summary>Pagos que salen de una sola vez (gasto único, inicial de una vez, gastos de cierre).</summary>
    public decimal OneTimeAmount => Commitment.IsOnce ? Payments.Sum(p => p.Amount)
        : Commitment.IsProperty ? TotalOf(PaymentPart.ClosingCosts) + (Commitment.DownPaymentInstallments > 0 ? 0 : TotalOf(PaymentPart.DownPayment))
        : 0;

    /// <summary>Carga mensual recurrente (en su moneda) durante el mes que empieza en <paramref name="month"/>.</summary>
    public decimal MonthlyLoadIn(DateTime month)
    {
        var end = month.AddMonths(1);
        bool Any(PaymentPart part) => Payments.Any(p => p.Part == part && p.Date >= month && p.Date < end);
        var c = Commitment;
        if (c.IsOnce) return 0;
        if (c.IsProperty)
            return (c.DownPaymentInstallments > 0 && Any(PaymentPart.DownPayment) ? DownPaymentInstallment : 0)
                   + (Any(PaymentPart.Financing) ? MonthlyEquivalent : 0);
        if (c.IsIndefinite) return FirstDate < end ? MonthlyEquivalent : 0;
        return Any(PaymentPart.Regular) ? MonthlyEquivalent : 0;
    }
}

/// <summary>Proyección de una moneda sin y con los compromisos simulados.</summary>
public record CashFlowComparison(Currency Currency, CashFlowSeries? Before, CashFlowSeries After);

/// <summary>Resultado del simulador de gastos (montos en RD$ salvo el flujo de caja).</summary>
/// <param name="NewMonthly">Nuevos pagos recurrentes en el mes de mayor carga.</param>
/// <param name="OneTimeTotal">Gastos únicos.</param>
public record ExpenseSimulationResult(
    FinancialBaseline Baseline,
    IReadOnlyList<CommitmentSummary> Commitments,
    decimal NewMonthly,
    DateTime? PeakMonth,
    decimal OneTimeTotal,
    decimal SurplusBefore,
    decimal SurplusAfter,
    decimal? SavingsRateBefore,
    decimal? SavingsRateAfter,
    decimal? CommittedBefore,
    decimal? CommittedAfter,
    decimal? EmergencyMonthsBefore,
    decimal? EmergencyMonthsAfter,
    HealthLevel Level,
    string Verdict,
    IReadOnlyList<HealthInsight> Insights,
    IReadOnlyList<CashFlowComparison> CashFlow,
    int HorizonDays);

// ====================================================================== Cálculos (puros)

public static class ExpenseSimulatorCalculator
{
    /// <summary>Tope de pagos generados para compromisos sin fin (cubre el horizonte máximo de proyección).</summary>
    public const int MaxHorizonDays = 365;

    /// <summary>Límite recomendado de cuotas de préstamos y deudas sobre el ingreso (el mismo de Salud financiera).</summary>
    public const decimal DebtRatioLimit = 0.35m;

    /// <summary>Préstamo equivalente (en una propiedad, el financiamiento del monto que no cubre el inicial).</summary>
    public static Loan ToLoan(SimulatedCommitment c) => new()
    {
        Name = c.Name,
        Currency = c.Currency,
        Principal = c.IsProperty ? c.Financed : c.Principal,
        AnnualRate = c.AnnualRate,
        TermMonths = c.TermMonths,
        StartDate = (c.IsProperty ? c.FinancingStartDate : c.StartDate).Date,
        Frequency = c.Frequency == Frequency.SemiMonthly ? LoanFrequency.SemiMonthly : LoanFrequency.Monthly,
        PaymentDay = c.Day1,
        SecondPaymentDay = c.Day2
    };

    /// <summary>Plazo en meses a partir de un número de pagos (null si en quincenal no es par).</summary>
    public static int? TermFromPayments(int payments, Frequency frequency) =>
        frequency == Frequency.SemiMonthly ? (payments % 2 == 0 ? payments / 2 : null) : payments;

    /// <summary>Cuotas mensuales del inicial: monto repartido en partes iguales (la última lleva los centavos).</summary>
    public static List<SimulatedPayment> DownPaymentSchedule(SimulatedCommitment c)
    {
        var total = c.DownPayment;
        if (total <= 0) return [];
        if (c.DownPaymentInstallments <= 0)
            return [new SimulatedPayment(c.StartDate.Date, total, Part: PaymentPart.DownPayment)];

        var n = c.DownPaymentInstallments;
        var each = Math.Round(total / n, 2, MidpointRounding.AwayFromZero);
        var item = new RecurringExpense { Frequency = Frequency.Monthly, StartDate = c.StartDate.Date, Day1 = c.StartDate.Day, Day2 = c.StartDate.Day };
        return RecurrenceCalculator.Occurrences(item, c.StartDate.Date, c.StartDate.Date.AddYears(50)).Take(n)
            .Select((d, i) => new SimulatedPayment(d, i == n - 1 ? total - each * (n - 1) : each, Part: PaymentPart.DownPayment))
            .ToList();
    }

    /// <summary>Pagos del compromiso, por fecha. Los que no tienen fin se generan hasta <paramref name="until"/>.</summary>
    public static List<SimulatedPayment> Payments(SimulatedCommitment c, BusinessCalendar cal, DateTime until)
    {
        if (c.IsLoan)
            return LoanCalculator.Schedule(ToLoan(c), cal, (_, _) => false)
                .Select(r => new SimulatedPayment(r.Date, r.Payment, r.Interest)).ToList();

        if (c.IsProperty)
        {
            var list = DownPaymentSchedule(c);
            if (c.ClosingCosts > 0)
                list.Add(new SimulatedPayment(c.FinancingStartDate.Date, c.ClosingCosts, Part: PaymentPart.ClosingCosts));
            if (c.HasFinancing)
                list.AddRange(LoanCalculator.Schedule(ToLoan(c), cal, (_, _) => false)
                    .Select(r => new SimulatedPayment(r.Date, r.Payment, r.Interest, PaymentPart.Financing)));
            return list.OrderBy(p => p.Date).ThenBy(p => p.Part).ToList();
        }

        if (c.IsOnce)
            return [new SimulatedPayment(c.StartDate.Date, c.Amount)];

        var item = new RecurringExpense
        {
            Amount = c.Amount,
            Frequency = c.Frequency,
            StartDate = c.StartDate.Date,
            Day1 = c.Day1,
            Day2 = c.Day2,
            EndDate = c.End == CommitmentEnd.UntilDate ? c.EndDate?.Date : null
        };
        var to = c.End switch
        {
            CommitmentEnd.UntilDate => c.EndDate?.Date ?? until,
            CommitmentEnd.Count => c.StartDate.Date.AddYears(50),
            _ => until
        };
        var dates = RecurrenceCalculator.Occurrences(item, c.StartDate.Date, to);
        if (c.End == CommitmentEnd.Count) dates = dates.Take(Math.Max(c.Count, 0));
        return dates.Select(d => new SimulatedPayment(d, c.Amount)).ToList();
    }

    public static CommitmentSummary Summarize(SimulatedCommitment c, BusinessCalendar cal, DateTime until)
    {
        var payments = Payments(c, cal, until);
        decimal payment, monthly;
        if (c.IsLoan || c.IsProperty)
        {
            var loan = ToLoan(c);
            payment = c.HasFinancing ? LoanCalculator.Payment(loan) : 0;
            monthly = payment * (loan.Frequency == LoanFrequency.SemiMonthly ? 2 : 1);
        }
        else
        {
            payment = c.Amount;
            monthly = c.IsOnce ? 0 : HealthCalculator.MonthlyEquivalent(c.Amount, c.Frequency);
        }
        return new CommitmentSummary(c, payments, payment, monthly);
    }

    /// <summary>
    /// Mes de mayor carga: suma de la carga mensual (RD$) de los compromisos recurrentes en cada mes, a partir
    /// de <paramref name="today"/> (cuotas del inicial y del financiamiento por separado). Devuelve el mes más alto.
    /// </summary>
    public static (decimal Amount, DateTime? Month) PeakMonthly(IReadOnlyList<CommitmentSummary> items, DateTime today, Func<decimal, Currency, decimal> toDop)
    {
        var recurring = items.Where(s => !s.Commitment.IsOnce && s.Payments.Count > 0).ToList();
        if (recurring.Count == 0) return (0, null);

        var first = new DateTime(today.Year, today.Month, 1);
        var last = recurring.Select(s => s.LastDate ?? today.AddDays(MaxHorizonDays)).Max();
        last = new DateTime(last.Year, last.Month, 1);
        decimal best = 0;
        DateTime? bestMonth = null;
        for (var m = first; m <= last; m = m.AddMonths(1))
        {
            var sum = recurring.Sum(s => toDop(s.MonthlyLoadIn(m), s.Commitment.Currency));
            if (sum > best)
            {
                best = sum;
                bestMonth = m;
            }
        }
        return (best, bestMonth);
    }

    /// <summary>Días a proyectar: hasta el último pago (30 a 365 días); 90 como mínimo si algo no tiene fin.</summary>
    public static int HorizonDays(IReadOnlyList<CommitmentSummary> items, DateTime today)
    {
        var days = 30;
        foreach (var s in items)
        {
            if (s.Commitment.IsIndefinite) days = Math.Max(days, 90);
            else if (s.Payments.Count > 0) days = Math.Max(days, (s.Payments[^1].Date - today).Days + 1);
        }
        return Math.Min(days, MaxHorizonDays);
    }

    /// <summary>Movimientos hipotéticos para la proyección del flujo de caja.</summary>
    public static IEnumerable<ScheduledItem> ToScheduledItems(CommitmentSummary s)
    {
        var c = s.Commitment;
        var name = string.IsNullOrWhiteSpace(c.Name) ? "Compromiso" : c.Name.Trim();
        if (c.IsLoan && c.PrincipalToAccount && c.Principal > 0)
            yield return new ScheduledItem
            {
                Date = c.StartDate.Date, Concept = $"{name}: desembolso (simulación)", Currency = c.Currency, Amount = c.Principal
            };
        foreach (var p in s.Payments)
        {
            var part = p.Part switch
            {
                PaymentPart.DownPayment => c.DownPaymentInstallments > 0 ? ": cuota del inicial" : ": inicial",
                PaymentPart.ClosingCosts => ": gastos de cierre",
                PaymentPart.Financing => ": cuota",
                _ => ""
            };
            yield return new ScheduledItem
            {
                Date = p.Date, Concept = $"{name}{part} (simulación)", Currency = c.Currency, Amount = -p.Amount
            };
        }
    }

    /// <summary>Semáforo, veredicto y hallazgos del escenario.</summary>
    public static (HealthLevel Level, string Verdict, List<HealthInsight> Insights) Evaluate(
        FinancialBaseline b, decimal oneTime, bool addsDebt,
        decimal surplusAfter, decimal? rateAfter, decimal? committedAfter,
        decimal? emergencyBefore, decimal? emergencyAfter, IReadOnlyList<CashFlowComparison> cashFlow)
    {
        string F(decimal a) => Money.Format(a, Currency.DOP);
        string Pct(decimal p) => (p * 100).ToString("0.#") + " %";
        var insights = new List<HealthInsight>();

        if (!b.HasData)
        {
            insights.Add(new(HealthLevel.Warning, "Faltan sus ingresos y gastos",
                "Registre sus ingresos recurrentes y gastos fijos, o sus movimientos de un mes, para saber cuánto le quedaría disponible."));
        }
        else if (b.AvgIncome <= 0)
        {
            insights.Add(new(HealthLevel.Alert, "Sin ingresos registrados",
                "No hay ingresos con qué cubrir el nuevo compromiso. Registre sus ingresos para evaluarlo."));
        }
        else
        {
            if (rateAfter < 0)
                insights.Add(new(HealthLevel.Alert, "Gastaría más de lo que gana",
                    $"Cada mes le faltarían {F(-surplusAfter)}. Tendría que recortar otros gastos o cubrir la diferencia con deuda."));
            else if (rateAfter < 0.1m)
                insights.Add(new(HealthLevel.Warning, "Margen de ahorro bajo",
                    $"Ahorraría solo el {Pct(rateAfter.Value)} de sus ingresos (lo recomendable es al menos el 10 %)."));
            else
                insights.Add(new(HealthLevel.Good, "Mantiene margen de ahorro",
                    $"Seguiría ahorrando el {Pct(rateAfter!.Value)} de sus ingresos."));

            if (addsDebt && committedAfter > DebtRatioLimit)
                insights.Add(new(HealthLevel.Alert, "Cuotas demasiado altas",
                    $"Sus cuotas de préstamos y deudas sumarían el {Pct(committedAfter.Value)} de sus ingresos (lo recomendable es menos del 35 %)."));
        }

        if (oneTime > 0 && emergencyAfter is { } ea && emergencyBefore is { } eb)
        {
            if (ea < 1)
                insights.Add(new(HealthLevel.Warning, "Se queda sin colchón",
                    $"Después del gasto, su fondo de emergencia cubriría {ea:0.#} meses de gastos (antes: {eb:0.#})."));
            else if (eb >= 3 && ea < 3)
                insights.Add(new(HealthLevel.Warning, "Baja su fondo de emergencia",
                    $"Pasaría de {eb:0.#} a {ea:0.#} meses de gastos cubiertos (la meta es al menos 3)."));
        }

        foreach (var cf in cashFlow)
        {
            var c = cf.Currency;
            if (cf.After.FirstBelowZero is { } z && cf.Before?.FirstBelowZero is null)
                insights.Add(new(HealthLevel.Alert, $"Saldo negativo en {Money.Symbol(c)}",
                    $"Sus cuentas quedarían en {Money.Format(z.Balance, c)} el {Money.ShortDate(z.Date)}."));
            else if (cf.After.FirstBelowZero is { } z2)
                insights.Add(new(HealthLevel.Alert, $"Saldo negativo en {Money.Symbol(c)}",
                    $"Ya se proyecta un saldo negativo; con el compromiso, el más bajo sería {Money.Format(cf.After.Lowest.Balance, c)} el {Money.ShortDate(cf.After.Lowest.Date)}."));
            else if (cf.After.FirstBelowMinimum is { } m && cf.Before?.FirstBelowMinimum is null)
                insights.Add(new(HealthLevel.Warning, $"Por debajo de su mínimo en {Money.Symbol(c)}",
                    $"El saldo bajaría a {Money.Format(m.Balance, c)} el {Money.ShortDate(m.Date)}, por debajo del mínimo que configuró."));
        }

        var level = insights.Count == 0 ? HealthLevel.Good : insights.Min(i => i.Level);
        var title = insights.FirstOrDefault(i => i.Level == level)?.Title ?? string.Empty;
        var reason = title.Length > 0 ? char.ToLowerInvariant(title[0]) + title[1..] : title;
        var free = b.AvgIncome > 0 ? $"le quedarían {F(surplusAfter)} al mes" : "";
        var verdict = level switch
        {
            HealthLevel.Good => $"Puede asumirlo: {free}" + (rateAfter is { } r ? $" ({Pct(r)} de sus ingresos)." : "."),
            HealthLevel.Warning when !b.HasData => "Faltan datos para evaluarlo: registre sus ingresos y gastos.",
            HealthLevel.Warning => $"Ajustado: {reason}." + (free.Length > 0 ? $" {char.ToUpper(free[0])}{free[1..]}." : ""),
            _ => $"No recomendable: {reason}."
        };
        return (level, verdict, insights);
    }
}

// ====================================================================== Servicio

/// <summary>Evalúa compromisos hipotéticos (suscripciones, préstamos, deudas, gastos únicos) sin guardarlos.</summary>
public class ExpenseSimulatorService(FinancialHealthService health, CashFlowService cashFlow, PlanningService planning)
{
    public async Task<ExpenseSimulationResult> SimulateAsync(IReadOnlyList<SimulatedCommitment> commitments)
    {
        var today = DateTime.Today;
        var rate = Money.UsdRate;
        decimal Dop(decimal a, Currency c) => HealthCalculator.ToDop(a, c, rate);

        var cal = await planning.GetCalendarAsync();
        var baseline = await health.GetBaselineAsync(today);
        var until = today.AddDays(ExpenseSimulatorCalculator.MaxHorizonDays);
        var items = commitments.Select(c => ExpenseSimulatorCalculator.Summarize(c, cal, until)).ToList();

        var (newMonthly, peakMonth) = ExpenseSimulatorCalculator.PeakMonthly(items, today, Dop);
        var newDebtMonthly = items.Where(s => s.Commitment.IsDebtPayment && !s.Commitment.IsOnce)
            .Sum(s => Dop(s.MonthlyEquivalent, s.Commitment.Currency));
        var oneTime = items.Sum(s => Dop(s.OneTimeAmount, s.Commitment.Currency));

        var income = baseline.AvgIncome;
        var surplusBefore = income - baseline.AvgExpenses - baseline.DebtInstallments;
        var surplusAfter = surplusBefore - newMonthly;
        decimal? rateBefore = income > 0 ? (income - baseline.AvgExpenses) / income : null;
        decimal? rateAfter = income > 0 ? (income - baseline.AvgExpenses - newMonthly) / income : null;
        var debtBefore = baseline.LoanPayments + baseline.DebtInstallments;
        decimal? committedBefore = income > 0 ? debtBefore / income : null;
        decimal? committedAfter = income > 0 ? (debtBefore + newDebtMonthly) / income : null;
        var need = baseline.AvgExpenses;
        decimal? emergencyBefore = need > 0 ? baseline.EmergencyFund / need : null;
        decimal? emergencyAfter = need > 0 ? Math.Max(0, baseline.EmergencyFund - oneTime) / (need + newMonthly) : null;

        var horizon = ExpenseSimulatorCalculator.HorizonDays(items, today);
        var before = await cashFlow.ProjectAsync(horizon);
        var after = await cashFlow.ProjectAsync(horizon, items.SelectMany(ExpenseSimulatorCalculator.ToScheduledItems));
        var comparisons = after
            .Where(a => commitments.Any(c => c.Currency == a.Currency) || before.Any(b => b.Currency == a.Currency))
            .Select(a => new CashFlowComparison(a.Currency, before.FirstOrDefault(b => b.Currency == a.Currency), a))
            .ToList();

        var (level, verdict, insights) = ExpenseSimulatorCalculator.Evaluate(baseline, oneTime,
            newDebtMonthly > 0, surplusAfter, rateAfter, committedAfter, emergencyBefore, emergencyAfter, comparisons);

        return new ExpenseSimulationResult(baseline, items, newMonthly, peakMonth, oneTime,
            surplusBefore, surplusAfter, rateBefore, rateAfter, committedBefore, committedAfter,
            emergencyBefore, emergencyAfter, level, verdict, insights, comparisons, horizon);
    }
}
