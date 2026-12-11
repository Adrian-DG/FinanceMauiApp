using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Una partida del patrimonio (cuenta, inversión, tarjeta…) en su moneda.</summary>
public record NetWorthItem(string Group, string Name, Currency Currency, decimal Amount, bool IsLiability);

/// <summary>Patrimonio a una fecha: activos − pasivos, con el detalle por partida.</summary>
public record NetWorthStatus(DateTime AsOf, IReadOnlyList<NetWorthItem> Items, decimal UsdRate)
{
    private decimal Sum(bool liability, string? group = null) =>
        Items.Where(i => i.IsLiability == liability && (group is null || i.Group == group))
             .Sum(i => BudgetCalculator.Convert(i.Amount, i.Currency, Currency.DOP, UsdRate));

    public const string AccountsGroup = "Cuentas";
    public const string InvestmentsGroup = "Inversiones";
    public const string ReceivablesGroup = "Me deben";
    public const string CardsGroup = "Tarjetas";
    public const string LoansGroup = "Préstamos";
    public const string DebtsGroup = "Yo debo";

    public decimal Assets => Sum(false);
    public decimal Liabilities => Sum(true);
    public decimal NetWorth => Assets - Liabilities;

    public NetWorthSnapshot ToSnapshot(DateTime month, bool reconstructed) => new()
    {
        Month = BudgetCalculator.MonthStart(month),
        Accounts = Sum(false, AccountsGroup),
        Investments = Sum(false, InvestmentsGroup),
        Receivables = Sum(false, ReceivablesGroup),
        Cards = Sum(true, CardsGroup),
        Loans = Sum(true, LoansGroup),
        Debts = Sum(true, DebtsGroup),
        UsdRate = UsdRate,
        IsReconstructed = reconstructed,
        CreatedAt = DateTime.Now
    };
}

/// <summary>Patrimonio neto actual y su historial mensual (<see cref="NetWorthSnapshot"/>).</summary>
public class NetWorthService(Database db, PlanningService planning)
{
    /// <summary>Meses hacia atrás que se reconstruyen como máximo.</summary>
    public const int MaxHistoryMonths = 36;

    /// <summary>
    /// Patrimonio al cierre de <paramref name="asOf"/>. Con fechas pasadas se reconstruye: movimientos,
    /// consumos y valores de inversión hasta esa fecha; cuotas de préstamo vencidas hasta entonces como pagadas.
    /// Los saldos iniciales de las cuentas se cuentan siempre (no tienen fecha).
    /// </summary>
    public async Task<NetWorthStatus> GetAsync(DateTime? asOf = null)
    {
        var today = DateTime.Today;
        var day = (asOf ?? today).Date;
        var isToday = day >= today;
        var items = new List<NetWorthItem>();
        var cal = await planning.GetCalendarAsync();
        var movements = (await db.GetAllAsync<AccountMovement>()).Where(m => m.IsConfirmed && m.Date.Date <= day).ToList();

        // Cuentas
        var balances = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id, a => (Account: a, Balance: a.OpeningBalance));
        foreach (var m in movements)
            foreach (var (acc, delta) in PlanningService.Effects(m))
                if (balances.TryGetValue(acc, out var b))
                    balances[acc] = (b.Account, b.Balance + delta);
        foreach (var (a, bal) in balances.Values)
            if (bal != 0)
                items.Add(new(NetWorthStatus.AccountsGroup, a.Name, a.Currency, bal, false));

        // Inversiones: valor a la fecha con los registros hasta entonces.
        foreach (var inv in await db.GetAllAsync<Investment>())
        {
            var entries = (await db.GetInvestmentEntriesAsync(inv.Id)).Where(e => e.Date.Date <= day).ToList();
            if (entries.Count == 0) continue;
            var value = InvestmentCalculator.Summarize(inv, entries, day).CurrentValue;
            if (value > 0)
                items.Add(new(NetWorthStatus.InvestmentsGroup, inv.Name, inv.Currency, value, false));
        }

        // Tarjetas: saldo actual de cada moneda a la fecha.
        foreach (var card in await db.GetAllAsync<CreditCard>())
        {
            var stored = (await db.GetCardTransactionsAsync(card.Id)).Where(t => t.Date.Date <= day).ToList();
            var plans = (await db.GetCardInstallmentsAsync(card.Id)).Where(p => p.PurchaseDate.Date <= day).ToList();
            var status = CardLedger.Build(card, stored, plans, cal, day).Status;
            if (status.Dop.Current > 0) items.Add(new(NetWorthStatus.CardsGroup, card.Name, Currency.DOP, status.Dop.Current, true));
            if (status.Usd.Current > 0) items.Add(new(NetWorthStatus.CardsGroup, card.Name, Currency.USD, status.Usd.Current, true));
        }

        // Préstamos
        foreach (var loan in await db.GetAllAsync<Loan>())
        {
            if (loan.StartDate.Date > day) continue;
            var schedule = await planning.GetLoanScheduleAsync(loan, cal);
            var balance = isToday
                ? LoanCalculator.CurrentBalance(schedule, loan)
                : Math.Max(0, loan.Principal - schedule.Where(r => r.IsPaid && r.Date.Date <= day).Sum(r => r.Principal)
                    - (await db.GetLoanPrepaymentsAsync(loan.Id)).Where(p => p.Date.Date <= day).Sum(p => p.Amount));
            if (balance > 0)
                items.Add(new(NetWorthStatus.LoansGroup, loan.Name, loan.Currency, balance, true));
        }

        // Deudas en ambas direcciones
        var debts = (await db.GetAllAsync<Debt>()).Where(d => d.Date.Date <= day).ToList();
        var paid = PlanningService.DebtPaidAmounts(movements, debts);
        foreach (var d in debts)
        {
            var balance = Math.Max(0, d.Amount - paid.GetValueOrDefault(d.Id));
            if (balance <= 0) continue;
            var owe = d.Direction == DebtDirection.IOwe;
            items.Add(new(owe ? NetWorthStatus.DebtsGroup : NetWorthStatus.ReceivablesGroup, d.Name, d.Currency, balance, owe));
        }

        return new NetWorthStatus(day, items, Money.UsdRate);
    }

    /// <summary>Primer mes con datos (movimientos, consumos, inversiones, préstamos o deudas).</summary>
    private async Task<DateTime?> FirstMonthAsync()
    {
        var dates = new List<DateTime>();
        dates.AddRange((await db.GetAllAsync<AccountMovement>()).Select(m => m.Date));
        dates.AddRange((await db.GetAllAsync<CardTransaction>()).Select(t => t.Date));
        dates.AddRange((await db.GetAllAsync<InvestmentEntry>()).Select(e => e.Date));
        dates.AddRange((await db.GetAllAsync<Loan>()).Select(l => l.StartDate));
        dates.AddRange((await db.GetAllAsync<Debt>()).Select(d => d.Date));
        return dates.Count == 0 ? null : BudgetCalculator.MonthStart(dates.Min());
    }

    /// <summary>
    /// Guarda la foto de cada mes cerrado que falte (hasta <see cref="MaxHistoryMonths"/> atrás).
    /// La del mes anterior se toma al abrir la app; las más viejas se marcan como reconstruidas.
    /// Devuelve cuántas se agregaron.
    /// </summary>
    public async Task<int> EnsureSnapshotsAsync()
    {
        var first = await FirstMonthAsync();
        if (first is null) return 0;
        var current = BudgetCalculator.MonthStart(DateTime.Today);
        var from = first.Value < current.AddMonths(-MaxHistoryMonths) ? current.AddMonths(-MaxHistoryMonths) : first.Value;
        var existing = (await db.GetAllAsync<NetWorthSnapshot>()).Select(s => s.Month.Date).ToHashSet();
        var added = 0;
        for (var month = from; month < current; month = month.AddMonths(1))
        {
            if (existing.Contains(month)) continue;
            var status = await GetAsync(BudgetCalculator.MonthEnd(month));
            // Solo la del mes recién cerrado, tomada en los primeros días, se considera "al cierre".
            var reconstructed = !(month == current.AddMonths(-1) && DateTime.Today.Day <= 5);
            await db.SaveAsync(status.ToSnapshot(month, reconstructed));
            added++;
        }
        return added;
    }

    /// <summary>Borra el historial y lo vuelve a calcular desde los movimientos (tras corregir datos viejos).</summary>
    public async Task RebuildAsync()
    {
        foreach (var s in await db.GetAllAsync<NetWorthSnapshot>())
            await db.DeleteAsync(s);
        await EnsureSnapshotsAsync();
    }

    public async Task<List<NetWorthSnapshot>> GetHistoryAsync() =>
        (await db.GetAllAsync<NetWorthSnapshot>()).OrderBy(s => s.Month).ToList();

    /// <summary>Cambio del patrimonio frente a la foto de hace 12 meses (o la más vieja si hay al menos 3).</summary>
    public static (decimal Change, decimal? Percent, int Months)? Growth(IReadOnlyList<NetWorthSnapshot> history, decimal current, DateTime today)
    {
        if (history.Count == 0) return null;
        var target = BudgetCalculator.MonthStart(today).AddMonths(-12);
        var baseSnap = history.Where(s => s.Month >= target).OrderBy(s => s.Month).FirstOrDefault();
        if (baseSnap is null) return null;
        var months = (today.Year - baseSnap.Month.Year) * 12 + today.Month - baseSnap.Month.Month;
        if (months < 3) return null;
        var change = current - baseSnap.NetWorth;
        return (change, baseSnap.NetWorth > 0 ? change / baseSnap.NetWorth : null, months);
    }
}
