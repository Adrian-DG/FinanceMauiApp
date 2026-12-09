using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Nivel de uso de un presupuesto.</summary>
public enum BudgetLevel
{
    Ok = 0,      // menos del 80 %
    Warning = 1, // 80 % o más
    Over = 2     // 100 % o más
}

/// <summary>Cómo va un presupuesto en el mes.</summary>
public record BudgetStatus(Budget Budget, string CategoryName, DateTime Month, decimal Spent, decimal Committed)
{
    public decimal Limit => Budget.Amount;
    public decimal Remaining => Limit - Spent;
    /// <summary>Fracción gastada (1 = 100 %).</summary>
    public decimal Ratio => Limit > 0 ? Spent / Limit : 0;
    public BudgetLevel Level => BudgetCalculator.LevelOf(Ratio);
    /// <summary>Gastado + lo programado que aún falta en el mes.</summary>
    public decimal Projected => Spent + Committed;
}

/// <summary>Cómo va una meta de ahorro.</summary>
public record GoalStatus(SavingsGoal Goal, decimal Saved, string SourceText, DateTime Today)
{
    public decimal Target => Goal.TargetAmount;
    public decimal Missing => Math.Max(0, Target - Saved);
    public decimal Ratio => Target > 0 ? Math.Min(1, Math.Max(0, Saved / Target)) : 0;
    public bool IsDone => Target > 0 && Saved >= Target;
    public int? MonthsLeft => Goal.TargetDate is { } d ? GoalCalculator.MonthsLeft(Today, d) : null;
    /// <summary>Aporte mensual sugerido para llegar a tiempo (null sin fecha objetivo).</summary>
    public decimal? MonthlySuggested => IsDone ? 0 : MonthsLeft is { } m ? Math.Ceiling(Missing / m) : null;
    /// <summary>Lo que se esperaba tener hoy si se ahorrara en línea recta desde el inicio.</summary>
    public decimal? Expected => GoalCalculator.Expected(Goal, Today);
    /// <summary>true = atrasada respecto al avance esperado (con 1 % de tolerancia).</summary>
    public bool IsBehind => !IsDone && Expected is { } e && Saved < e - Target * 0.01m;
}

public static class BudgetCalculator
{
    public const decimal WarningRatio = 0.8m;

    public static BudgetLevel LevelOf(decimal ratio) =>
        ratio >= 1 ? BudgetLevel.Over : ratio >= WarningRatio ? BudgetLevel.Warning : BudgetLevel.Ok;

    public static DateTime MonthStart(DateTime d) => new(d.Year, d.Month, 1);
    public static DateTime MonthEnd(DateTime d) => MonthStart(d).AddMonths(1).AddDays(-1);

    /// <summary>Convierte entre monedas con la tasa del dólar (US$ → RD$).</summary>
    public static decimal Convert(decimal amount, Currency from, Currency to, decimal usdRate) =>
        from == to ? amount
        : to == Currency.DOP ? amount * usdRate
        : usdRate > 0 ? amount / usdRate : 0;

    /// <summary>La categoría y todas sus subcategorías.</summary>
    public static HashSet<int> CategoryTree(int categoryId, IEnumerable<Category> all)
    {
        var set = new HashSet<int> { categoryId };
        foreach (var c in all.Where(c => c.ParentId == categoryId))
            set.Add(c.Id);
        return set;
    }

    /// <summary>
    /// Gastado en las categorías entre dos fechas: gastos de cuenta confirmados y consumos con tarjeta
    /// (las cuotas cuando se facturan). No cuentan pagos de tarjeta, transferencias ni el saldo inicial de una tarjeta.
    /// </summary>
    public static decimal Spent(HashSet<int> categories, IEnumerable<AccountMovement> movements,
        IReadOnlyDictionary<int, Currency> accountCurrency, IEnumerable<CardTransaction> cardTransactions,
        DateTime from, DateTime to, Currency currency, decimal usdRate)
    {
        decimal total = 0;
        foreach (var m in movements)
        {
            if (!m.IsConfirmed || m.Type != MovementType.Expense || !categories.Contains(m.CategoryId)) continue;
            if (m.Date.Date < from || m.Date.Date > to) continue;
            total += Convert(m.Amount, accountCurrency.GetValueOrDefault(m.AccountId), currency, usdRate);
        }
        foreach (var t in cardTransactions)
        {
            if (t.Type != TransactionType.Charge || !categories.Contains(t.CategoryId) || HealthCalculator.IsOpeningBalance(t)) continue;
            if (t.Date.Date < from || t.Date.Date > to) continue;
            total += Convert(t.Amount, t.Currency, currency, usdRate);
        }
        return total;
    }
}

public static class GoalCalculator
{
    /// <summary>Meses que quedan hasta la fecha objetivo, contando el mes en curso (mínimo 1).</summary>
    public static int MonthsLeft(DateTime today, DateTime target)
    {
        var months = (target.Year - today.Year) * 12 + target.Month - today.Month + (target.Day >= today.Day ? 1 : 0);
        return Math.Max(1, months);
    }

    /// <summary>Avance esperado a hoy, en línea recta desde (inicio, monto inicial) hasta (fecha objetivo, meta).</summary>
    public static decimal? Expected(SavingsGoal g, DateTime today)
    {
        if (g.TargetDate is not { } end || end.Date <= g.StartDate.Date) return null;
        var total = (end.Date - g.StartDate.Date).Days;
        var elapsed = Math.Clamp((today.Date - g.StartDate.Date).Days, 0, total);
        return g.StartAmount + (g.TargetAmount - g.StartAmount) * elapsed / total;
    }
}

/// <summary>Presupuestos por categoría y metas de ahorro.</summary>
public class BudgetService(Database db, PlanningService planning)
{
    public async Task<List<BudgetStatus>> GetBudgetsAsync(DateTime? month = null, bool includeInactive = false)
    {
        var today = DateTime.Today;
        var start = BudgetCalculator.MonthStart(month ?? today);
        var end = BudgetCalculator.MonthEnd(start);
        var budgets = (await db.GetAllAsync<Budget>()).Where(b => includeInactive || b.IsActive).ToList();
        if (budgets.Count == 0) return [];

        var rate = Money.UsdRate;
        var categories = await db.GetAllAsync<Category>();
        var names = await db.GetCategoryNamesAsync();
        var accountCurrency = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id, a => a.Currency);
        var movements = await db.GetAllAsync<AccountMovement>();
        var cal = await planning.GetCalendarAsync();
        var cardTxs = new List<CardTransaction>();
        foreach (var card in await db.GetAllAsync<CreditCard>())
            cardTxs.AddRange((await planning.GetCardLedgerAsync(card, cal)).Transactions);

        // Lo programado que falta en el mes (solo para el mes en curso o futuros).
        var scheduled = end >= today
            ? (await planning.GetScheduledAsync(start, end)).Where(i => !i.IsIncome && i.CategoryId != 0).ToList()
            : [];

        return budgets.Select(b =>
        {
            var tree = BudgetCalculator.CategoryTree(b.CategoryId, categories);
            var spent = BudgetCalculator.Spent(tree, movements, accountCurrency, cardTxs, start, end, b.Currency, rate);
            var committed = scheduled.Where(i => tree.Contains(i.CategoryId))
                .Sum(i => BudgetCalculator.Convert(Math.Abs(i.Amount), i.Currency, b.Currency, rate));
            return new BudgetStatus(b, names.GetValueOrDefault(b.CategoryId, "(Categoría eliminada)"), start, spent, committed);
        })
        .OrderByDescending(s => s.Ratio)
        .ToList();
    }

    public async Task<List<GoalStatus>> GetGoalsAsync()
    {
        var goals = await db.GetAllAsync<SavingsGoal>();
        if (goals.Count == 0) return [];
        var today = DateTime.Today;
        var rate = Money.UsdRate;
        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id);
        var investments = (await db.GetAllAsync<Investment>()).ToDictionary(i => i.Id);
        var balances = await planning.GetBalancesAsync();

        var result = new List<GoalStatus>();
        foreach (var g in goals)
        {
            decimal saved;
            string source;
            if (g.AccountId != 0 && accounts.TryGetValue(g.AccountId, out var acc))
            {
                saved = BudgetCalculator.Convert(balances.GetValueOrDefault(acc.Id), acc.Currency, g.Currency, rate);
                source = $"Saldo de {acc.Name}";
            }
            else if (g.InvestmentId != 0 && investments.TryGetValue(g.InvestmentId, out var inv))
            {
                var s = InvestmentCalculator.Summarize(inv, await db.GetInvestmentEntriesAsync(inv.Id), today);
                saved = BudgetCalculator.Convert(s.CurrentValue, inv.Currency, g.Currency, rate);
                source = $"Valor de {inv.Name}";
            }
            else
            {
                saved = g.ManualSaved;
                source = "Aportes registrados en la meta";
            }
            result.Add(new GoalStatus(g, Math.Max(0, saved), source, today));
        }
        return result.OrderBy(r => r.IsDone).ThenBy(r => r.Goal.TargetDate ?? DateTime.MaxValue).ThenBy(r => r.Goal.Name).ToList();
    }

    /// <summary>Lo ahorrado hoy en una meta (para guardar el punto de partida al crearla).</summary>
    public async Task<decimal> GetSavedAsync(SavingsGoal goal)
    {
        var rate = Money.UsdRate;
        if (goal.AccountId != 0 && await db.GetAsync<SavingsAccount>(goal.AccountId) is { } acc)
            return BudgetCalculator.Convert((await planning.GetBalancesAsync()).GetValueOrDefault(acc.Id), acc.Currency, goal.Currency, rate);
        if (goal.InvestmentId != 0 && await db.GetAsync<Investment>(goal.InvestmentId) is { } inv)
            return BudgetCalculator.Convert(InvestmentCalculator.Summarize(inv, await db.GetInvestmentEntriesAsync(inv.Id)).CurrentValue,
                inv.Currency, goal.Currency, rate);
        return goal.ManualSaved;
    }

    // ---------------------------------------------------------------- Alertas

    private static string AlertKey(int budgetId, DateTime month) => $"Budget.Alert.{budgetId}.{month:yyyyMM}";

    /// <summary>
    /// Presupuestos que cruzaron el 80 % o el 100 % y aún no se avisaron este mes. Marca el aviso como enviado
    /// (una vez por nivel, presupuesto y mes).
    /// </summary>
    public async Task<List<BudgetStatus>> TakeNewAlertsAsync()
    {
        var result = new List<BudgetStatus>();
        foreach (var s in await GetBudgetsAsync())
        {
            if (!s.Budget.AlertsEnabled || s.Level == BudgetLevel.Ok) continue;
            var key = AlertKey(s.Budget.Id, s.Month);
            var sent = Preferences.Default.Get(key, 0);
            if ((int)s.Level <= sent) continue;
            Preferences.Default.Set(key, (int)s.Level);
            result.Add(s);
        }
        return result;
    }
}
