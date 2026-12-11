using FinanceApp.Models;

namespace FinanceApp.Services;

// ====================================================================== Resultados

public enum HealthLevel { Alert = 0, Warning = 1, Good = 2 }

/// <summary>Recomendación o hallazgo concreto.</summary>
public record HealthInsight(HealthLevel Level, string Title, string Text);

/// <summary>Uno de los pilares (gastos vs ingresos, tarjetas, emergencia, inversiones).</summary>
public record HealthPillar(string Key, string Icon, string Title, int? Score, string Headline, IReadOnlyList<string> Facts, IReadOnlyList<HealthInsight> Insights)
{
    public HealthLevel Level => HealthCalculator.LevelOf(Score);
}

public record MonthFlow(DateTime Month, decimal Income, decimal Expenses, decimal Invested)
{
    public decimal Net => Income - Expenses;
}

public enum CycleOutcome { PaidFull, PaidPartial, Missed }

public record CardCycleResult(int CardId, Currency Currency, DateTime Cutoff, DateTime Due, decimal Statement, decimal PaidByDue, CycleOutcome Outcome);

public record HealthReport(
    int Score,
    string Label,
    IReadOnlyList<HealthPillar> Pillars,
    IReadOnlyList<HealthInsight> Future,
    IReadOnlyList<string> FutureFacts,
    decimal NetWorth,
    bool HasEnoughData);

/// <summary>Situación mensual actual (en RD$), con los mismos criterios de Salud financiera.</summary>
/// <param name="LoanPayments">Cuotas de préstamos (ya incluidas en <paramref name="AvgExpenses"/>).</param>
/// <param name="DebtInstallments">Cuotas de deudas personales (no incluidas en <paramref name="AvgExpenses"/>).</param>
public record FinancialBaseline(
    decimal AvgIncome,
    decimal AvgExpenses,
    decimal LoanPayments,
    decimal DebtInstallments,
    decimal EmergencyFund,
    string Basis,
    bool HasHistory)
{
    public bool HasData => AvgIncome > 0 || AvgExpenses > 0;
}

// ====================================================================== Cálculos (puros)

public static class HealthCalculator
{
    public static HealthLevel LevelOf(int? score) => score switch
    {
        null => HealthLevel.Warning,
        >= 70 => HealthLevel.Good,
        >= 40 => HealthLevel.Warning,
        _ => HealthLevel.Alert
    };

    public static string LabelOf(int score) => score switch
    {
        >= 80 => "Excelente",
        >= 60 => "Buena",
        >= 40 => "Regular",
        _ => "Necesita atención"
    };

    public static decimal ToDop(decimal amount, Currency c, decimal usdRate) => c == Currency.USD ? amount * usdRate : amount;

    /// <summary>Interpolación lineal por tramos: (x0,y0),(x1,y1)…; fuera del rango se limita a los extremos.</summary>
    public static int Scale(decimal x, params (decimal X, decimal Y)[] points)
    {
        if (x <= points[0].X) return (int)Math.Round(points[0].Y);
        for (var i = 1; i < points.Length; i++)
        {
            if (x <= points[i].X)
            {
                var (x0, y0) = points[i - 1];
                var (x1, y1) = points[i];
                return (int)Math.Round(y0 + (y1 - y0) * (x - x0) / (x1 - x0));
            }
        }
        return (int)Math.Round(points[^1].Y);
    }

    /// <summary>
    /// Ingresos, gastos e inversión por mes (en RD$). Gastos = gastos de cuenta + consumos con tarjeta
    /// (las cuotas cuando se facturan) + retiros de cajero que no van a otra cuenta. No cuentan: pagos de
    /// tarjeta (ya se contó el consumo), transferencias, deudas personales ni aportes a inversiones.
    /// </summary>
    public static List<MonthFlow> MonthlyFlows(
        IEnumerable<AccountMovement> movements, IReadOnlyDictionary<int, Currency> accountCurrency,
        IEnumerable<CardTransaction> cardCharges, DateTime fromMonth, DateTime toMonth, decimal usdRate)
    {
        var months = new Dictionary<DateTime, (decimal Inc, decimal Exp, decimal Inv)>();
        for (var m = fromMonth; m <= toMonth; m = m.AddMonths(1)) months[m] = (0, 0, 0);

        void Add(DateTime date, decimal inc, decimal exp, decimal inv)
        {
            var key = new DateTime(date.Year, date.Month, 1);
            if (!months.TryGetValue(key, out var v)) return;
            months[key] = (v.Inc + inc, v.Exp + exp, v.Inv + inv);
        }

        foreach (var m in movements)
        {
            if (!m.IsConfirmed || m.DebtId != 0) continue;
            var amount = ToDop(m.Amount, accountCurrency.GetValueOrDefault(m.AccountId), usdRate);
            switch (m.Type)
            {
                case MovementType.Income: Add(m.Date, amount, 0, 0); break;
                case MovementType.Expense: Add(m.Date, 0, amount, 0); break;
                case MovementType.Withdrawal when m.ToAccountId == 0: Add(m.Date, 0, amount + m.Fee, 0); break;
                case MovementType.Withdrawal or MovementType.Transfer when m.Fee > 0: Add(m.Date, 0, m.Fee, 0); break;
                case MovementType.InvestmentContribution: Add(m.Date, 0, 0, amount); break;
                case MovementType.InvestmentWithdrawal: Add(m.Date, 0, 0, -amount); break;
            }
        }
        foreach (var t in cardCharges)
        {
            if (t.Type != TransactionType.Charge || IsOpeningBalance(t)) continue;
            Add(t.Date, 0, ToDop(t.Amount, t.Currency, usdRate), 0);
        }
        return months.OrderBy(k => k.Key).Select(k => new MonthFlow(k.Key, k.Value.Inc, k.Value.Exp, k.Value.Inv)).ToList();
    }

    /// <summary>Saldo que ya tenía la tarjeta al registrarla: no es un gasto del período.</summary>
    public static bool IsOpeningBalance(CardTransaction t) =>
        t.Description.StartsWith("Saldo inicial", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cortes vencidos de los últimos meses: si lo facturado se pagó completo (o en parte) a la fecha límite.
    /// Solo se evalúan cortes desde que se registran movimientos de la tarjeta.
    /// </summary>
    public static List<CardCycleResult> CardCycles(CreditCard card, IReadOnlyList<CardTransaction> txs,
        BusinessCalendar cal, DateTime today, int monthsBack = 6)
    {
        var result = new List<CardCycleResult>();
        if (txs.Count == 0) return result;
        var tracking = txs.Min(t => t.Date.Date);
        var start = new DateTime(today.Year, today.Month, 1).AddMonths(-monthsBack);
        for (var m = start; m <= today; m = m.AddMonths(1))
        {
            var cycle = CardCalculator.CycleFor(card, m.Year, m.Month, cal);
            if (cycle.PaymentDue >= today.Date || cycle.Cutoff < tracking) continue;
            foreach (var cur in new[] { Currency.DOP, Currency.USD })
            {
                var list = txs.Where(t => t.Currency == cur).ToList();
                var statement = list.Where(t => t.Date.Date <= cycle.Cutoff).Sum(CardCalculator.SignedAmount);
                if (statement <= 0.01m) continue;
                var paid = list.Where(t => t.Type == TransactionType.Payment && t.Date.Date > cycle.Cutoff && t.Date.Date <= cycle.PaymentDue).Sum(t => t.Amount);
                var outcome = paid >= statement - 0.01m ? CycleOutcome.PaidFull : paid > 0 ? CycleOutcome.PaidPartial : CycleOutcome.Missed;
                result.Add(new CardCycleResult(card.Id, cur, cycle.Cutoff, cycle.PaymentDue, statement, paid, outcome));
            }
        }
        return result;
    }

    /// <summary>Equivalente mensual de un monto recurrente.</summary>
    public static decimal MonthlyEquivalent(decimal amount, Frequency f) => f switch
    {
        Frequency.Weekly => amount * 52 / 12,
        Frequency.Biweekly => amount * 26 / 12,
        Frequency.SemiMonthly => amount * 2,
        Frequency.Monthly => amount,
        Frequency.Yearly => amount / 12,
        _ => 0
    };

    // ---- Puntajes por pilar

    /// <summary>Tasa de ahorro: ≥20 % excelente, 10 % aceptable, negativa crítica.</summary>
    public static int FlowScore(decimal savingsRate) =>
        Scale(savingsRate, (-0.2m, 0), (0m, 40), (0.1m, 70), (0.2m, 100));

    /// <summary>Puntualidad (pago completo = 1, parcial = 0.5) con penalidad por uso alto del límite.</summary>
    public static int CardScore(decimal onTimeRatio, decimal utilization, bool overdueNow)
    {
        var score = onTimeRatio * 100m;
        score -= utilization switch { <= 0.3m => 0, <= 0.5m => 10, <= 0.75m => 20, _ => 30 };
        var s = (int)Math.Round(Math.Clamp(score, 0, 100));
        return overdueNow ? Math.Min(s, 30) : s;
    }

    /// <summary>Meses de gastos cubiertos: 6+ ideal, 3 aceptable.</summary>
    public static int EmergencyScore(decimal months) =>
        Scale(months, (0m, 0), (1m, 20), (3m, 60), (6m, 100));

    /// <summary>Porción del ingreso que se invierte: 15 %+ ideal.</summary>
    public static int InvestmentScore(decimal investRate, bool hasInvestments) =>
        investRate <= 0 ? (hasInvestments ? 35 : 10)
        : Scale(investRate, (0m, 30), (0.05m, 50), (0.10m, 80), (0.15m, 100));

    /// <summary>Promedio ponderado de los pilares disponibles.</summary>
    public static int Overall(IEnumerable<(int? Score, int Weight)> pillars)
    {
        var list = pillars.Where(p => p.Score.HasValue).ToList();
        if (list.Count == 0) return 0;
        return (int)Math.Round(list.Sum(p => p.Score!.Value * (decimal)p.Weight) / list.Sum(p => p.Weight));
    }
}

// ====================================================================== Servicio

/// <summary>Reúne los datos de la app y arma el diagnóstico de salud financiera.</summary>
public class FinancialHealthService(Database db, PlanningService planning, BudgetService budgets)
{
    private const int HistoryMonths = 3;

    public async Task<HealthReport> BuildAsync(DateTime? asOf = null)
    {
        var today = (asOf ?? DateTime.Today).Date;
        var rate = Money.UsdRate;
        decimal Dop(decimal a, Currency c) => HealthCalculator.ToDop(a, c, rate);
        string F(decimal a) => Money.Format(a, Currency.DOP);
        string Pct(decimal p) => (p * 100).ToString("0.#") + " %";

        var data = await LoadAsync(today, rate);
        var (cal, accounts, balances, cards, ledgers, invSummaries) =
            (data.Calendar, data.Accounts, data.Balances, data.Cards, data.Ledgers, data.Investments);
        var (full, current, hasHistory) = (data.FullMonths, data.CurrentMonth, data.HasHistory);
        var (plannedIncome, plannedExpenses, loanPayments, loanBalance) =
            (data.PlannedIncome, data.PlannedExpenses, data.LoanPayments, data.LoanBalance);
        var (avgIncome, avgExpenses, avgInvested, basis) = (data.AvgIncome, data.AvgExpenses, data.AvgInvested, data.Basis);

        // ================================================ 1. Gastos vs ingresos
        var flowFacts = new List<string>();
        var flowInsights = new List<HealthInsight>();
        int? flowScore = null;
        decimal savingsRate = 0;
        string flowHeadline;
        if (avgIncome <= 0 && avgExpenses <= 0)
        {
            flowHeadline = "Sin datos suficientes";
            flowInsights.Add(new(HealthLevel.Warning, "Registre sus ingresos y gastos",
                "Agregue sus ingresos recurrentes (salario) y gastos fijos, o registre movimientos durante un mes para ver este indicador."));
        }
        else
        {
            savingsRate = avgIncome > 0 ? (avgIncome - avgExpenses) / avgIncome : -1;
            flowScore = HealthCalculator.FlowScore(savingsRate);
            flowHeadline = avgIncome > 0 ? $"Ahorra el {Pct(Math.Max(savingsRate, -9.99m))} de sus ingresos" : "Gastos sin ingresos registrados";
            flowFacts.Add($"Ingresos: {F(avgIncome)}/mes ({basis})");
            flowFacts.Add($"Gastos: {F(avgExpenses)}/mes");
            flowFacts.Add($"Diferencia: {Money.Format(avgIncome - avgExpenses, Currency.DOP)}/mes");
            if (hasHistory && plannedIncome > 0)
                flowFacts.Add($"Programado: ingresos {F(plannedIncome)} · gastos fijos y cuotas {F(plannedExpenses)}");
            if (current is not null && hasHistory)
                flowFacts.Add($"Este mes hasta hoy: ingresos {F(current.Income)} · gastos {F(current.Expenses)}");

            if (savingsRate < 0)
                flowInsights.Add(new(HealthLevel.Alert, "Gasta más de lo que gana",
                    $"Cada mes faltan {F(avgExpenses - avgIncome)}. Revise gastos variables y suscripciones, y evite cubrir la diferencia con la tarjeta."));
            else if (savingsRate < 0.1m)
                flowInsights.Add(new(HealthLevel.Warning, "Margen de ahorro bajo",
                    $"Ahorra menos del 10 %. Apunte a separar al menos {F(avgIncome * 0.1m)} al mes apenas reciba el ingreso."));
            else if (savingsRate < 0.2m)
                flowInsights.Add(new(HealthLevel.Good, "Va por buen camino",
                    $"Ahorra el {Pct(savingsRate)}. Llegar al 20 % ({F(avgIncome * 0.2m)}/mes) le daría más margen."));
            else
                flowInsights.Add(new(HealthLevel.Good, "Excelente control de gastos",
                    $"Ahorra el {Pct(savingsRate)} de sus ingresos. Destine ese excedente a su fondo de emergencia e inversiones."));

            if (avgIncome > 0 && loanPayments / avgIncome > 0.35m)
                flowInsights.Add(new(HealthLevel.Alert, "Cuotas de préstamos altas",
                    $"Las cuotas suman {Pct(loanPayments / avgIncome)} de sus ingresos (lo recomendable es menos del 35 %). Evite nuevos préstamos y considere abonar a capital."));
            if (hasHistory && full.Count >= 2 && full[^1].Expenses > full.Take(full.Count - 1).Average(f => f.Expenses) * 1.2m)
                flowInsights.Add(new(HealthLevel.Warning, "Sus gastos subieron",
                    $"El mes pasado gastó {F(full[^1].Expenses)}, más del 20 % por encima de su promedio anterior."));
        }

        // ================================================ 2. Tarjetas
        var cardFacts = new List<string>();
        var cardInsights = new List<HealthInsight>();
        int? cardScore = null;
        string cardHeadline;
        decimal cardDebt = ledgers.Sum(l => Math.Max(0, Dop(l.Status.Dop.Current, Currency.DOP)) + Math.Max(0, Dop(l.Status.Usd.Current, Currency.USD)));
        var cardPending = data.CardPending;
        if (cards.Count == 0)
        {
            cardHeadline = "No tiene tarjetas registradas";
        }
        else
        {
            var cycles = cards.SelectMany((c, i) => HealthCalculator.CardCycles(c, ledgers[i].Transactions, cal, today)).ToList();
            var limit = ledgers.Sum(l => Dop(l.Status.Card.LimitDop, Currency.DOP) + Dop(l.Status.Card.LimitUsd, Currency.USD));
            var utilization = limit > 0 ? cardDebt / limit : 0;
            var overdue = ledgers.Where(l => l.Status.LastCycle.PaymentDue < today && (l.Status.Dop.PendingFromCutoff > 0 || l.Status.Usd.PendingFromCutoff > 0)).ToList();
            var full_ = cycles.Count(c => c.Outcome == CycleOutcome.PaidFull);
            var partial = cycles.Count(c => c.Outcome == CycleOutcome.PaidPartial);
            var missed = cycles.Count(c => c.Outcome == CycleOutcome.Missed);
            var ratio = cycles.Count > 0 ? (full_ + partial * 0.5m) / cycles.Count : 1m;
            cardScore = HealthCalculator.CardScore(ratio, utilization, overdue.Count > 0);
            cardHeadline = cycles.Count > 0 ? $"{full_} de {cycles.Count} cortes pagados completos a tiempo" : "Aún no hay cortes vencidos para evaluar";
            cardFacts.Add($"Deuda actual: {F(cardDebt)}" + (limit > 0 ? $" · uso del límite: {Pct(utilization)}" : ""));
            if (cycles.Count > 0)
                cardFacts.Add($"Últimos 6 meses: {full_} completos · {partial} parciales · {missed} sin pago");

            foreach (var l in overdue)
                cardInsights.Add(new(HealthLevel.Alert, $"Pago vencido: {l.Status.Card.Name}",
                    $"Venció el {Money.ShortDate(l.Status.LastCycle.PaymentDue)} y quedan pendientes {Money.Format(l.Status.Dop.PendingFromCutoff, Currency.DOP)}"
                    + (l.Status.Usd.PendingFromCutoff > 0 ? $" y {Money.Format(l.Status.Usd.PendingFromCutoff, Currency.USD)}" : "")
                    + ". Páguelo cuanto antes para evitar mora e intereses."));
            if (missed > 0)
                cardInsights.Add(new(HealthLevel.Alert, "Cortes sin pago",
                    $"En {Texts.Count(missed, "corte", "cortes")} no se registró ningún pago antes de la fecha límite. Active el recordatorio de la tarjeta o un débito automático."));
            if (partial > 0)
                cardInsights.Add(new(HealthLevel.Warning, "Pagos parciales",
                    $"En {Texts.Count(partial, "corte", "cortes")} pagó solo una parte: el resto genera intereses. Intente pagar el saldo al corte completo."));
            if (utilization > 0.3m)
                cardInsights.Add(new(utilization > 0.75m ? HealthLevel.Alert : HealthLevel.Warning, "Uso alto del límite",
                    $"Usa el {Pct(utilization)} de su límite. Mantenerlo por debajo del 30 % ({F(limit * 0.3m)}) mejora su historial de crédito."));
            if (cardInsights.Count == 0)
                cardInsights.Add(new(HealthLevel.Good, "Tarjetas bajo control",
                    cycles.Count > 0 ? "Paga el saldo completo a tiempo y con un uso moderado del límite. ¡Siga así!" : "Registre sus consumos y pagos para evaluar la puntualidad."));
            if (ledgers.Any(l => l.HasInstallmentLine && l.Line.Used > 0))
                cardFacts.Add($"Compras en cuotas por facturar: {F(ledgers.Sum(l => l.Line.Used))}");
        }

        // ================================================ 3. Fondo de emergencia
        var emergencyFacts = new List<string>();
        var emergencyInsights = new List<HealthInsight>();
        var (cash, liquidInvestments, emergencyFund) = (data.Cash, data.LiquidInvestments, data.EmergencyFund);
        var monthlyNeed = avgExpenses;
        int? emergencyScore = null;
        decimal months = 0;
        string emergencyHeadline;
        if (monthlyNeed <= 0)
        {
            emergencyHeadline = $"{F(emergencyFund)} disponibles";
            emergencyInsights.Add(new(HealthLevel.Warning, "Faltan sus gastos mensuales",
                "Registre sus gastos para saber cuántos meses cubre su fondo de emergencia."));
        }
        else
        {
            months = emergencyFund / monthlyNeed;
            emergencyScore = HealthCalculator.EmergencyScore(months);
            emergencyHeadline = $"Cubre {months:0.#} {(Math.Round(months, 1) == 1 ? "mes" : "meses")} de gastos";
            emergencyFacts.Add($"Cuentas: {F(cash)}" + (liquidInvestments > 0 ? $" · inversiones líquidas: {F(liquidInvestments)}" : ""));
            if (cardPending > 0) emergencyFacts.Add($"Menos lo pendiente de tarjetas: −{F(cardPending)}");
            emergencyFacts.Add($"Meta: 3 meses ({F(monthlyNeed * 3)}) · ideal 6 meses ({F(monthlyNeed * 6)})");
            if ((await budgets.GetGoalsAsync()).FirstOrDefault(g => g.Goal.IsEmergencyFund) is { } goal)
            {
                var c = goal.Goal.Currency;
                var goalMonths = Dop(goal.Target, c) / monthlyNeed;
                emergencyFacts.Add($"Su meta \"{goal.Goal.Name}\": {Money.Format(goal.Saved, c)} de {Money.Format(goal.Target, c)} ({goal.Ratio * 100:0} %)"
                                   + $" · equivale a {goalMonths:0.#} meses de gastos");
                if (goalMonths < 3)
                    emergencyInsights.Add(new(HealthLevel.Warning, "Su meta de emergencia es baja",
                        $"Cubre menos de 3 meses de gastos. Considere subirla a {F(monthlyNeed * 3)} o más."));
            }

            if (months < 1)
                emergencyInsights.Add(new(HealthLevel.Alert, "Sin colchón para imprevistos",
                    $"Un gasto inesperado le obligaría a usar la tarjeta o pedir prestado. Empiece por juntar un mes de gastos ({F(monthlyNeed)})."));
            else if (months < 3)
                emergencyInsights.Add(new(HealthLevel.Warning, "Fondo de emergencia en construcción",
                    $"Le faltan {F(monthlyNeed * 3 - emergencyFund)} para cubrir 3 meses. Un ahorro complementario con aporte automático ayuda a lograrlo."));
            else if (months < 6)
                emergencyInsights.Add(new(HealthLevel.Good, "Buen fondo de emergencia",
                    $"Tiene más de 3 meses cubiertos. Para llegar a 6 le faltan {F(monthlyNeed * 6 - emergencyFund)}."));
            else
                emergencyInsights.Add(new(HealthLevel.Good, "Fondo de emergencia completo",
                    "Cubre 6 meses o más. El excedente puede rendir más en inversiones de mayor plazo."));
            if (cash > monthlyNeed * 6 && liquidInvestments < monthlyNeed)
                emergencyInsights.Add(new(HealthLevel.Warning, "Dinero sin rendimiento",
                    "Tiene mucho efectivo en cuentas. Mover parte a un fondo abierto o ahorro con interés lo haría crecer sin perder liquidez."));
        }

        // ================================================ 4. Inversiones
        var invFacts = new List<string>();
        var invInsights = new List<HealthInsight>();
        var invValue = invSummaries.Sum(x => Dop(x.S.CurrentValue, x.Inv.Currency));
        var invGain = invSummaries.Where(x => x.S.HasValuation || x.S.IsEstimated).Sum(x => Dop(x.S.Gain, x.Inv.Currency));
        var invNet = invSummaries.Sum(x => Dop(x.S.NetInvested, x.Inv.Currency));
        var investRate = avgIncome > 0 ? Math.Max(0, avgInvested) / avgIncome : 0;
        var investScore = HealthCalculator.InvestmentScore(investRate, invSummaries.Count > 0);
        var invHeadline = invSummaries.Count == 0 ? "Aún no registra inversiones" : $"{F(invValue)} invertidos";
        if (invSummaries.Count > 0)
        {
            invFacts.Add($"{Texts.Count(invSummaries.Count, "inversión activa", "inversiones activas")} · ganancia: {Money.Format(invGain, Currency.DOP)}"
                + (invNet > 0 ? $" ({(invGain / invNet * 100):0.##} %)" : ""));
            var fixedShare = invValue > 0 ? invSummaries.Where(x => x.Inv.Kind != InvestmentKind.Fund || x.Inv.IncomeType == FundIncomeType.Fixed).Sum(x => Dop(x.S.CurrentValue, x.Inv.Currency)) / invValue : 1;
            invFacts.Add($"Renta fija / ahorro: {Pct(fixedShare)} · renta variable: {Pct(1 - fixedShare)}");
            if (invSummaries.Any(x => x.Inv.Currency == Currency.USD))
                invFacts.Add($"En dólares: {F(invSummaries.Where(x => x.Inv.Currency == Currency.USD).Sum(x => Dop(x.S.CurrentValue, Currency.USD)))}");
        }
        if (avgIncome > 0)
            invFacts.Add($"Invierte {Pct(investRate)} de sus ingresos ({F(Math.Max(0, avgInvested))}/mes, {basis})");

        if (emergencyScore is < 60 && monthlyNeed > 0)
            invInsights.Add(new(HealthLevel.Warning, "Primero, el fondo de emergencia",
                "Antes de invertir a largo plazo o en renta variable, complete al menos 3 meses de gastos en algo líquido (cuenta, ahorro complementario o fondo abierto)."));
        else if (investRate < 0.1m && avgIncome > 0)
            invInsights.Add(new(invSummaries.Count == 0 ? HealthLevel.Warning : HealthLevel.Good, "Ponga su dinero a trabajar",
                $"Invertir el 10 % de sus ingresos ({F(avgIncome * 0.1m)}/mes) en un fondo o un aporte automático hace crecer su patrimonio con el tiempo."));
        else if (investRate >= 0.1m)
            invInsights.Add(new(HealthLevel.Good, "Invierte de forma constante",
                $"Destina el {Pct(investRate)} de sus ingresos a inversiones. Revise que su mezcla de renta fija y variable vaya con su plazo y tolerancia al riesgo."));
        var losing = invSummaries.Where(x => x.S.HasValuation && x.S.Gain < 0).ToList();
        if (losing.Count > 0)
            invInsights.Add(new(HealthLevel.Warning, "Inversiones con pérdida",
                $"{string.Join(", ", losing.Select(x => x.Inv.Name))} vale(n) menos de lo aportado. En renta variable es normal a corto plazo; evalúe si coincide con su horizonte."));
        var stale = invSummaries.Where(x => x.S.LastValuationDate is { } d && (today - d).Days > 45 || (!x.S.HasValuation && x.S.Contributed > 0 && x.Inv.Kind == InvestmentKind.Fund)).ToList();
        if (stale.Count > 0)
            invInsights.Add(new(HealthLevel.Warning, "Actualice sus valores",
                $"{string.Join(", ", stale.Select(x => x.Inv.Name))}: hace tiempo que no registra el valor actual; la ganancia mostrada puede no estar al día."));

        // ================================================ Patrimonio y futuro
        decimal debtsIOwe = 0, debtsOwedToMe = 0;
        foreach (var d in await db.GetAllAsync<Debt>())
        {
            var bal = Dop(await planning.GetDebtBalanceAsync(d), d.Currency);
            if (d.Direction == DebtDirection.IOwe) debtsIOwe += bal; else debtsOwedToMe += bal;
        }
        var assets = accounts.Sum(a => Dop(balances.GetValueOrDefault(a.Id), a.Currency)) + invValue + debtsOwedToMe;
        var liabilities = cardDebt + loanBalance + debtsIOwe;
        var netWorth = assets - liabilities;
        var monthlyNet = avgIncome - avgExpenses; // incluye lo que se invierte (sigue siendo patrimonio)

        var futureFacts = new List<string>
        {
            $"Patrimonio neto hoy: {Money.Format(netWorth, Currency.DOP)} (tiene {F(assets)} · debe {F(liabilities)})"
        };
        var future = new List<HealthInsight>();

        // Crecimiento del patrimonio frente a la foto de hace 12 meses (historial de NetWorthService).
        var history = (await db.GetAllAsync<NetWorthSnapshot>()).OrderBy(s => s.Month).ToList();
        if (NetWorthService.Growth(history, netWorth, today) is { } growth)
        {
            var pct = growth.Percent is { } gp ? $" ({(gp >= 0 ? "+" : "−")}{Pct(Math.Abs(gp))})" : "";
            futureFacts.Add($"Crecimiento del patrimonio en {growth.Months} meses: {(growth.Change >= 0 ? "+" : "−")}{F(Math.Abs(growth.Change))}{pct}");
            if (growth.Change < 0)
                future.Add(new(HealthLevel.Warning, "Su patrimonio bajó",
                    $"Tiene {F(-growth.Change)} menos que hace {growth.Months} meses. Revise el reporte mensual para ver en qué se fue."));
        }

        try
        {
            var p30 = await planning.ProjectAsync(today.AddDays(30));
            futureFacts.Add($"En 30 días, después de lo programado: {Money.Format(p30.AvailableDop, Currency.DOP)} disponibles en cuentas");
            if (p30.AvailableDop < 0)
                future.Add(new(HealthLevel.Alert, "Saldo insuficiente en los próximos 30 días",
                    $"Con los pagos programados le faltarían {F(-p30.AvailableDop)}. Reprograme gastos o prevea ese monto."));
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
        if (avgIncome > 0 || avgExpenses > 0)
        {
            futureFacts.Add($"Si sigue igual, en 12 meses su patrimonio sería de unos {Money.Format(netWorth + monthlyNet * 12, Currency.DOP)}");
            if (monthlyNeed > 0)
            {
                var months6 = Math.Max(0, emergencyFund + Math.Max(0, monthlyNet - Math.Max(0, avgInvested)) * 6) / monthlyNeed;
                futureFacts.Add($"Fondo de emergencia en 6 meses: {months6:0.#} meses de gastos");
                if (months < 3 && monthlyNet > 0)
                {
                    var toGoal = (monthlyNeed * 3 - emergencyFund) / monthlyNet;
                    future.Add(new(HealthLevel.Warning, "Meta de 3 meses de emergencia",
                        $"Ahorrando todo su excedente ({F(monthlyNet)}/mes) la alcanzaría en {Texts.Count(Math.Ceiling(toGoal), "mes", "meses")}."));
                }
            }
            if (cardDebt > 0 && monthlyNet > 0)
                future.Add(new(HealthLevel.Warning, "Salir de la deuda de tarjetas",
                    $"Destinando su excedente mensual podría saldar {F(cardDebt)} en unos {Texts.Count(Math.Ceiling(cardDebt / monthlyNet), "mes", "meses")}."));
            if (monthlyNet < 0)
                future.Add(new(HealthLevel.Alert, "Su patrimonio va a la baja",
                    $"Al ritmo actual pierde {F(-monthlyNet)} al mes: en 12 meses serían {F(-monthlyNet * 12)} menos."));
            else if (future.Count == 0)
                future.Add(new(HealthLevel.Good, "Proyección positiva",
                    $"Su patrimonio crece unos {F(monthlyNet)} al mes. Mantenga el hábito y revise este resumen cada mes."));
        }

        var pillars = new List<HealthPillar>
        {
            new("flow", "💵", "Gastos vs ingresos", flowScore, flowHeadline, flowFacts, flowInsights),
            new("cards", "💳", "Tarjetas de crédito", cardScore, cardHeadline, cardFacts, cardInsights),
            new("emergency", "🛟", "Fondo de emergencia", emergencyScore, emergencyHeadline, emergencyFacts, emergencyInsights),
            new("invest", "📈", "Inversiones", investScore, invHeadline, invFacts, invInsights)
        };
        var score = HealthCalculator.Overall([(flowScore, 30), (cardScore, 25), (emergencyScore, 25), (investScore, 20)]);
        var enough = flowScore.HasValue;
        return new HealthReport(score, enough ? HealthCalculator.LabelOf(score) : "Faltan datos", pillars, future, futureFacts, netWorth, enough);
    }

    /// <summary>
    /// Ingresos, gastos, cuotas y fondo de emergencia actuales (en RD$), calculados igual que en Salud financiera.
    /// Es el "antes" del simulador de gastos.
    /// </summary>
    public async Task<FinancialBaseline> GetBaselineAsync(DateTime? asOf = null)
    {
        var today = (asOf ?? DateTime.Today).Date;
        var rate = Money.UsdRate;
        var data = await LoadAsync(today, rate);

        // Las cuotas de deudas personales no cuentan en los flujos (MonthlyFlows excluye los movimientos de deudas).
        decimal debtInstallments = 0;
        foreach (var d in (await db.GetAllAsync<Debt>()).Where(d => d.Direction == DebtDirection.IOwe && d.InstallmentAmount > 0))
        {
            var balance = await planning.GetDebtBalanceAsync(d);
            if (balance > 0)
                debtInstallments += HealthCalculator.ToDop(Math.Min(balance, d.InstallmentAmount), d.Currency, rate);
        }

        return new FinancialBaseline(data.AvgIncome, data.AvgExpenses, data.LoanPayments, debtInstallments,
            data.EmergencyFund, data.Basis, data.HasHistory);
    }

    private static bool Active(RecurringItem i) => i.IsActive && (i.EndDate is null || i.EndDate.Value.Date >= DateTime.Today);

    /// <summary>Datos de la app que usan el diagnóstico y la línea base (montos en RD$).</summary>
    private sealed class HealthData
    {
        public required BusinessCalendar Calendar { get; init; }
        public required List<SavingsAccount> Accounts { get; init; }
        public required Dictionary<int, decimal> Balances { get; init; }
        public required List<CreditCard> Cards { get; init; }
        public required List<CardLedger> Ledgers { get; init; }
        public required List<(Investment Inv, InvestmentSummary S)> Investments { get; init; }
        public required List<MonthFlow> FullMonths { get; init; }
        public MonthFlow? CurrentMonth { get; init; }
        public bool HasHistory => FullMonths.Count > 0;
        public decimal PlannedIncome { get; init; }
        /// <summary>Gastos recurrentes + cuotas de préstamos.</summary>
        public decimal PlannedExpenses { get; init; }
        public decimal LoanPayments { get; init; }
        public decimal LoanBalance { get; init; }
        public decimal AvgIncome { get; init; }
        public decimal AvgExpenses { get; init; }
        public decimal AvgInvested { get; init; }
        public required string Basis { get; init; }
        public decimal CardPending { get; init; }
        public decimal Cash { get; init; }
        public decimal LiquidInvestments { get; init; }
        public decimal EmergencyFund { get; init; }
    }

    private async Task<HealthData> LoadAsync(DateTime today, decimal rate)
    {
        decimal Dop(decimal a, Currency c) => HealthCalculator.ToDop(a, c, rate);

        var cal = await planning.GetCalendarAsync();
        var accounts = await db.GetAllAsync<SavingsAccount>();
        var accountCurrency = accounts.ToDictionary(a => a.Id, a => a.Currency);
        var balances = await planning.GetBalancesAsync();
        var movements = await db.GetAllAsync<AccountMovement>();
        var cards = await db.GetAllAsync<CreditCard>();
        var ledgers = new List<CardLedger>();
        foreach (var c in cards) ledgers.Add(await planning.GetCardLedgerAsync(c, cal));
        var investments = await db.GetAllAsync<Investment>();
        var invSummaries = new List<(Investment Inv, InvestmentSummary S)>();
        foreach (var i in investments.Where(i => !i.IsClosed))
            invSummaries.Add((i, InvestmentCalculator.Summarize(i, await db.GetInvestmentEntriesAsync(i.Id), today)));

        // ------------------------------------------------ Historia (meses completos con datos)
        var dataDates = movements.Where(m => m.IsConfirmed).Select(m => m.Date.Date)
            .Concat(ledgers.SelectMany(l => l.Transactions).Where(t => !HealthCalculator.IsOpeningBalance(t)).Select(t => t.Date.Date))
            .ToList();
        var thisMonth = new DateTime(today.Year, today.Month, 1);
        var firstFull = dataDates.Count == 0 ? thisMonth
            : dataDates.Min() is var first && first.Day <= 3 ? new DateTime(first.Year, first.Month, 1) : new DateTime(first.Year, first.Month, 1).AddMonths(1);
        var fromMonth = firstFull > thisMonth.AddMonths(-HistoryMonths) ? firstFull : thisMonth.AddMonths(-HistoryMonths);
        var flows = HealthCalculator.MonthlyFlows(movements, accountCurrency,
            ledgers.SelectMany(l => l.Transactions), fromMonth, thisMonth, rate);
        var full = flows.Where(f => f.Month < thisMonth).ToList();
        var current = flows.LastOrDefault(f => f.Month == thisMonth);
        var hasHistory = full.Count > 0;

        // ------------------------------------------------ Lo programado (equivalente mensual)
        var plannedIncome = (await db.GetAllAsync<Income>()).Where(Active).Sum(i => Dop(RecurrenceCalculator.MonthlyEquivalent(i), i.Currency));
        var plannedExpenses = (await db.GetAllAsync<RecurringExpense>()).Where(Active).Sum(e => Dop(RecurrenceCalculator.MonthlyEquivalent(e), e.Currency));
        decimal loanPayments = 0, loanBalance = 0;
        foreach (var loan in await db.GetAllAsync<Loan>())
        {
            var schedule = LoanCalculator.Schedule(loan, cal, await planning.GetLoanPaidPredicateAsync(loan));
            var balance = LoanCalculator.CurrentBalance(schedule, loan);
            loanBalance += Dop(balance, loan.Currency);
            if (balance > 0)
                loanPayments += Dop(LoanCalculator.CurrentPayment(schedule, loan) * (loan.Frequency == LoanFrequency.SemiMonthly ? 2 : 1), loan.Currency);
        }
        plannedExpenses += loanPayments;
        var plannedInvest = investments.Where(i => i.HasAutoContribution).Sum(i => Dop(HealthCalculator.MonthlyEquivalent(i.AutoAmount, i.AutoFrequency), i.Currency));

        // ------------------------------------------------ Fondo de emergencia (cuentas + inversiones líquidas − tarjetas por pagar)
        var cardPending = ledgers.Sum(l => Dop(l.Status.Dop.PendingFromCutoff, Currency.DOP) + Dop(l.Status.Usd.PendingFromCutoff, Currency.USD));
        var cash = accounts.Sum(a => Math.Max(0, Dop(balances.GetValueOrDefault(a.Id), a.Currency)));
        var liquidInvestments = invSummaries
            .Where(x => x.Inv.Kind == InvestmentKind.ComplementarySavings || (x.Inv.Kind == InvestmentKind.Fund && x.Inv.Structure == FundStructure.Open))
            .Sum(x => Dop(x.S.CurrentValue, x.Inv.Currency));

        return new HealthData
        {
            Calendar = cal,
            Accounts = accounts,
            Balances = balances,
            Cards = cards,
            Ledgers = ledgers,
            Investments = invSummaries,
            FullMonths = full,
            CurrentMonth = current,
            PlannedIncome = plannedIncome,
            PlannedExpenses = plannedExpenses,
            LoanPayments = loanPayments,
            LoanBalance = loanBalance,
            AvgIncome = hasHistory ? full.Average(f => f.Income) : plannedIncome,
            AvgExpenses = hasHistory ? full.Average(f => f.Expenses) : plannedExpenses,
            AvgInvested = hasHistory ? full.Average(f => f.Invested) : plannedInvest,
            Basis = hasHistory ? $"promedio de {full.Count} {(full.Count == 1 ? "mes" : "meses")} completos" : "según lo programado",
            CardPending = cardPending,
            Cash = cash,
            LiquidInvestments = liquidInvestments,
            EmergencyFund = Math.Max(0, cash + liquidInvestments - cardPending)
        };
    }
}
