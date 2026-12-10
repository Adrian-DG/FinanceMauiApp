using System.Globalization;
using System.Text;
using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Monto en cada moneda y el total convertido a RD$.</summary>
public record MoneyPair(decimal Dop, decimal Usd, decimal UsdRate)
{
    public decimal TotalDop => Dop + Usd * UsdRate;
    public bool HasUsd => Usd != 0;
}

/// <summary>Una categoría principal en el reporte (montos en RD$, los dólares convertidos).</summary>
public record ReportCategory(string Name, decimal Amount, decimal Previous, decimal? Budget)
{
    public decimal Change => Amount - Previous;
    public decimal? ChangePercent => Previous > 0 ? Change / Previous : null;
    public decimal? BudgetRatio => Budget is > 0 ? Amount / Budget : null;
}

public record ReportPayment(string Group, string Name, decimal Amount);

/// <summary>Inversión en el mes: valor al inicio y al cierre, lo aportado neto y la ganancia.</summary>
public record ReportInvestment(string Name, Currency Currency, decimal StartValue, decimal EndValue, decimal NetFlows, decimal Distributions)
{
    public decimal Gain => EndValue - StartValue - NetFlows + Distributions;
}

public record MonthlyReport(
    DateTime Month,
    bool IsPartial,
    decimal UsdRate,
    MoneyPair Income,
    MoneyPair Expenses,
    MoneyPair PreviousIncome,
    MoneyPair PreviousExpenses,
    IReadOnlyList<ReportCategory> ExpenseCategories,
    IReadOnlyList<ReportCategory> IncomeCategories,
    IReadOnlyList<ReportPayment> Payments,
    IReadOnlyList<ReportInvestment> Investments,
    IReadOnlyList<GoalStatus> Goals)
{
    public decimal Saved => Income.TotalDop - Expenses.TotalDop;
    /// <summary>Tasa de ahorro: lo que quedó de los ingresos (null sin ingresos).</summary>
    public decimal? SavingsRate => Income.TotalDop > 0 ? Saved / Income.TotalDop : null;
    public decimal PaymentsTotal => Payments.Sum(p => p.Amount);
    public decimal InvestmentGainDop => Investments.Sum(i => BudgetCalculator.Convert(i.Gain, i.Currency, Currency.DOP, UsdRate));
}

/// <summary>Reporte de un mes: ingresos, gastos por categoría, ahorro, pagos a deudas, inversiones y metas.</summary>
/// <remarks>
/// Gastos = gastos de cuenta confirmados y consumos con tarjeta (las cuotas cuando se facturan), como en los presupuestos.
/// Los pagos de préstamos, tarjetas y deudas "yo debo" no son gastos: se muestran aparte. Lo recibido o cobrado de deudas
/// y los rescates de inversiones no cuentan como ingresos.
/// </remarks>
public class ReportService(Database db, PlanningService planning, BudgetService budgets)
{
    private const string NoCategory = "Sin categoría";

    public async Task<MonthlyReport> BuildAsync(DateTime month)
    {
        var start = BudgetCalculator.MonthStart(month);
        var end = BudgetCalculator.MonthEnd(start);
        var prevStart = start.AddMonths(-1);
        var prevEnd = start.AddDays(-1);
        var rate = Money.UsdRate;
        var today = DateTime.Today;

        var categories = await db.GetAllAsync<Category>();
        var byId = categories.ToDictionary(c => c.Id);
        string TopName(int id) =>
            !byId.TryGetValue(id, out var c) ? NoCategory
            : c.ParentId != 0 && byId.TryGetValue(c.ParentId, out var p) ? p.Name : c.Name;

        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id);
        Currency CurOf(int accountId) => accounts.TryGetValue(accountId, out var a) ? a.Currency : Currency.DOP;
        var movements = (await db.GetAllAsync<AccountMovement>()).Where(m => m.IsConfirmed).ToList();
        var debts = (await db.GetAllAsync<Debt>()).ToDictionary(d => d.Id);
        var cal = await planning.GetCalendarAsync();
        var cards = await db.GetAllAsync<CreditCard>();
        var cardTxs = new List<CardTransaction>();
        foreach (var card in cards)
            cardTxs.AddRange((await planning.GetCardLedgerAsync(card, cal)).Transactions);

        bool IsExpense(AccountMovement m) =>
            m.Type == MovementType.Expense && m.DebtId == 0 && m.RecurringKind != RecurringKind.Loan;
        bool IsIncome(AccountMovement m) => m.Type == MovementType.Income && m.DebtId == 0;
        bool In(DateTime d, DateTime from, DateTime to) => d.Date >= from && d.Date <= to;

        // (moneda, categoría principal, monto) de gastos e ingresos en un rango.
        IEnumerable<(Currency Cur, string Cat, decimal Amount)> Expenses(DateTime from, DateTime to) =>
            movements.Where(m => IsExpense(m) && In(m.Date, from, to))
                .Select(m => (CurOf(m.AccountId), TopName(m.CategoryId), m.Amount))
                .Concat(cardTxs.Where(t => t.Type == TransactionType.Charge && !HealthCalculator.IsOpeningBalance(t) && In(t.Date, from, to))
                    .Select(t => (t.Currency, TopName(t.CategoryId), t.Amount)));
        IEnumerable<(Currency Cur, string Cat, decimal Amount)> Incomes(DateTime from, DateTime to) =>
            movements.Where(m => IsIncome(m) && In(m.Date, from, to))
                .Select(m => (CurOf(m.AccountId), TopName(m.CategoryId), m.Amount));

        MoneyPair Pair(IEnumerable<(Currency Cur, string Cat, decimal Amount)> rows)
        {
            var list = rows.ToList();
            return new MoneyPair(list.Where(r => r.Cur == Currency.DOP).Sum(r => r.Amount),
                list.Where(r => r.Cur == Currency.USD).Sum(r => r.Amount), rate);
        }
        Dictionary<string, decimal> ByCategory(IEnumerable<(Currency Cur, string Cat, decimal Amount)> rows) =>
            rows.GroupBy(r => r.Cat).ToDictionary(g => g.Key, g => g.Sum(r => BudgetCalculator.Convert(r.Amount, r.Cur, Currency.DOP, rate)));

        var expNow = ByCategory(Expenses(start, end));
        var expPrev = ByCategory(Expenses(prevStart, prevEnd));
        var incNow = ByCategory(Incomes(start, end));
        var incPrev = ByCategory(Incomes(prevStart, prevEnd));

        // Presupuestos del mes, sumados por categoría principal y en RD$.
        var budgetByTop = (await budgets.GetBudgetsAsync(start, includeInactive: false))
            .GroupBy(b => TopName(b.Budget.CategoryId))
            .ToDictionary(g => g.Key, g => g.Sum(b => BudgetCalculator.Convert(b.Limit, b.Budget.Currency, Currency.DOP, rate)));

        List<ReportCategory> Rows(Dictionary<string, decimal> now, Dictionary<string, decimal> prev, Dictionary<string, decimal>? budget) =>
            now.Keys.Union(prev.Keys).Union(budget?.Keys ?? Enumerable.Empty<string>())
                .Select(k => new ReportCategory(k, now.GetValueOrDefault(k), prev.GetValueOrDefault(k),
                    budget is not null && budget.TryGetValue(k, out var b) ? b : null))
                .Where(r => r.Amount != 0 || r.Previous != 0 || r.Budget is not null)
                .OrderByDescending(r => r.Amount).ThenByDescending(r => r.Previous)
                .ToList();

        // Pagos a deudas en el mes.
        var loans = (await db.GetAllAsync<Loan>()).ToDictionary(l => l.Id);
        var payments = new List<ReportPayment>();
        foreach (var m in movements.Where(m => In(m.Date, start, end)))
        {
            var amount = BudgetCalculator.Convert(m.Amount, CurOf(m.AccountId), Currency.DOP, rate);
            if (m.Type == MovementType.CardPayment)
                payments.Add(new("Tarjetas", cards.FirstOrDefault(c => c.Id == m.CreditCardId)?.Name ?? "Tarjeta", amount));
            else if (m.Type == MovementType.Expense && m.RecurringKind == RecurringKind.Loan)
                payments.Add(new("Préstamos", loans.TryGetValue(m.RecurringId, out var l) ? l.Name : m.Description, amount));
            else if (m.Type == MovementType.Expense && m.DebtId != 0 && debts.TryGetValue(m.DebtId, out var d) && d.Direction == DebtDirection.IOwe)
                payments.Add(new("Deudas", d.Name, amount));
        }
        payments = payments.GroupBy(p => (p.Group, p.Name))
            .Select(g => new ReportPayment(g.Key.Group, g.Key.Name, g.Sum(p => p.Amount)))
            .OrderBy(p => p.Group).ThenByDescending(p => p.Amount).ToList();

        // Inversiones: valor al cierre del mes anterior y de este (o a hoy si el mes no ha terminado).
        var valueDay = end < today ? end : today;
        var investments = new List<ReportInvestment>();
        foreach (var inv in await db.GetAllAsync<Investment>())
        {
            var entries = await db.GetInvestmentEntriesAsync(inv.Id);
            var before = entries.Where(e => e.Date.Date < start).ToList();
            var upTo = entries.Where(e => e.Date.Date <= valueDay).ToList();
            var inMonth = entries.Where(e => In(e.Date, start, end)).ToList();
            if (inMonth.Count == 0 && (before.Count == 0 || inv.IsClosed)) continue;
            var startValue = before.Count > 0 ? InvestmentCalculator.Summarize(inv, before, prevEnd).CurrentValue : 0;
            var endValue = upTo.Count > 0 ? InvestmentCalculator.Summarize(inv, upTo, valueDay).CurrentValue : 0;
            var flows = inMonth.Sum(e => e.Type switch
            {
                InvestmentEntryType.Contribution => e.Amount,
                InvestmentEntryType.Withdrawal => -e.Amount,
                _ => 0
            });
            var distributions = inMonth.Where(e => e.Type == InvestmentEntryType.Distribution).Sum(e => e.Amount);
            investments.Add(new ReportInvestment(inv.Name, inv.Currency, startValue, endValue, flows, distributions));
        }

        return new MonthlyReport(
            start, end >= today, rate,
            Pair(Incomes(start, end)), Pair(Expenses(start, end)),
            Pair(Incomes(prevStart, prevEnd)), Pair(Expenses(prevStart, prevEnd)),
            Rows(expNow, expPrev, budgetByTop), Rows(incNow, incPrev, null),
            payments, investments.OrderByDescending(i => i.EndValue).ToList(),
            await budgets.GetGoalsAsync());
    }

    // ---------------------------------------------------------------- Exportar

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-DO");

    /// <summary>
    /// CSV (separado por punto y coma, UTF-8 con BOM) para abrir en Excel o Google Sheets.
    /// Montos con punto decimal y sin separador de miles.
    /// </summary>
    public static string ToCsv(MonthlyReport r)
    {
        var sb = new StringBuilder();
        string N(decimal v) => Math.Round(v, 2).ToString("0.00", Invariant);
        string P(decimal? v) => v is { } x ? Math.Round(x * 100, 1).ToString("0.0", Invariant) : "";
        string Q(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        void Line(params string[] cells) => sb.AppendLine(string.Join(";", cells.Select(Q)));

        Line("Reporte mensual", r.Month.ToString("MMMM yyyy", Es) + (r.IsPartial ? " (mes en curso)" : ""));
        Line("Tasa del dólar", N(r.UsdRate));
        sb.AppendLine();
        Line("Resumen", "RD$", "US$", "Total en RD$", "Mes anterior (RD$)");
        Line("Ingresos", N(r.Income.Dop), N(r.Income.Usd), N(r.Income.TotalDop), N(r.PreviousIncome.TotalDop));
        Line("Gastos", N(r.Expenses.Dop), N(r.Expenses.Usd), N(r.Expenses.TotalDop), N(r.PreviousExpenses.TotalDop));
        Line("Ahorro", "", "", N(r.Saved), N(r.PreviousIncome.TotalDop - r.PreviousExpenses.TotalDop));
        Line("Tasa de ahorro %", "", "", P(r.SavingsRate), "");
        sb.AppendLine();
        Line("Gastos por categoría", "Este mes (RD$)", "Mes anterior (RD$)", "Cambio %", "Presupuesto (RD$)", "Usado %");
        foreach (var c in r.ExpenseCategories)
            Line(c.Name, N(c.Amount), N(c.Previous), P(c.ChangePercent), c.Budget is { } b ? N(b) : "", P(c.BudgetRatio));
        sb.AppendLine();
        Line("Ingresos por categoría", "Este mes (RD$)", "Mes anterior (RD$)", "Cambio %");
        foreach (var c in r.IncomeCategories)
            Line(c.Name, N(c.Amount), N(c.Previous), P(c.ChangePercent));
        sb.AppendLine();
        Line("Pagos a deudas", "Tipo", "Monto (RD$)");
        foreach (var p in r.Payments)
            Line(p.Name, p.Group, N(p.Amount));
        sb.AppendLine();
        Line("Inversiones", "Moneda", "Valor inicial", "Aportes netos", "Rendimientos cobrados", "Valor final", "Ganancia");
        foreach (var i in r.Investments)
            Line(i.Name, i.Currency.ToString(), N(i.StartValue), N(i.NetFlows), N(i.Distributions), N(i.EndValue), N(i.Gain));
        sb.AppendLine();
        Line("Metas de ahorro (avance actual)", "Moneda", "Ahorrado", "Meta", "Avance %");
        foreach (var g in r.Goals)
            Line(g.Goal.Name, g.Goal.Currency.ToString(), N(g.Saved), N(g.Target), P(g.Ratio));
        return sb.ToString();
    }

    /// <summary>Guarda el CSV en la caché y abre el diálogo de compartir.</summary>
    public static async Task ShareCsvAsync(MonthlyReport r)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, $"reporte-{r.Month:yyyy-MM}.csv");
        await File.WriteAllTextAsync(path, ToCsv(r), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = $"Reporte {r.Month.ToString("MMMM yyyy", Es)}",
            File = new ShareFile(path, "text/csv")
        });
    }
}
