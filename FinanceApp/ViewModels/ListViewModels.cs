using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public class BanksViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay bancos. Agregue el banco de sus cuentas, tarjetas o préstamos.";
    public override string AddText => "+ Nuevo banco";
    protected override string OpenRoute => Routes.BankEdit;
    protected override string NewRoute => Routes.BankEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Bancos";
        var banks = await db.GetAllAsync<Bank>();
        Summary = Texts.Count(banks.Count, "banco", "bancos");
        return banks.OrderBy(b => b.Name).Select(b => new ListRow { Id = b.Id, Title = b.Name, Subtitle = b.Notes ?? string.Empty });
    }
}

public class AccountsViewModel(Database db, PlanningService planning) : ListViewModelBase
{
    public override string EmptyText => "No hay cuentas. Agregue su primera cuenta de ahorro, corriente o de efectivo.";
    public override string AddText => "+ Nueva cuenta";
    protected override string OpenRoute => Routes.AccountEdit;
    protected override string NewRoute => Routes.AccountEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Cuentas";
        var banks = await db.GetBankNamesAsync();
        var accounts = await db.GetAllAsync<SavingsAccount>();
        var balances = await planning.GetBalancesAsync();
        var dop = accounts.Where(a => a.Currency == Currency.DOP).Sum(a => balances.GetValueOrDefault(a.Id));
        var usd = accounts.Where(a => a.Currency == Currency.USD).Sum(a => balances.GetValueOrDefault(a.Id));
        Summary = usd != 0 || accounts.Any(a => a.Currency == Currency.USD)
            ? $"Total: {Money.Format(dop, Currency.DOP)}  ·  {Money.Format(usd, Currency.USD)}"
            : $"Total: {Money.Format(dop, Currency.DOP)}";

        return accounts.OrderBy(a => a.Type).ThenBy(a => a.Name).Select(a =>
        {
            var bal = balances.GetValueOrDefault(a.Id);
            var bank = a.Type == AccountType.Cash ? "" : banks.GetValueOrDefault(a.BankId, "");
            return new ListRow
            {
                Id = a.Id,
                Title = a.Name,
                Subtitle = string.Join(" · ", new[] { Options.AccountTypeName(a.Type), bank, a.AccountNumber }.Where(x => !string.IsNullOrWhiteSpace(x))),
                Right = Money.Format(bal, a.Currency),
                Tone = bal < 0 ? Tone.Negative : Tone.Neutral
            };
        });
    }
}

public class CardsViewModel(Database db, PlanningService planning) : ListViewModelBase
{
    public override string EmptyText => "No hay tarjetas de crédito. Primero registre el banco emisor.";
    public override string AddText => "+ Nueva tarjeta";
    protected override string OpenRoute => Routes.CardDetail;
    protected override string NewRoute => Routes.CardEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Tarjetas de crédito";
        var banks = await db.GetBankNamesAsync();
        var cal = await planning.GetCalendarAsync();
        var rows = new List<ListRow>();
        decimal dop = 0, usd = 0;
        foreach (var card in (await db.GetAllAsync<CreditCard>()).OrderBy(c => c.Name))
        {
            var ledger = await planning.GetCardLedgerAsync(card, cal);
            var st = ledger.Status;
            dop += st.Dop.Current;
            usd += st.Usd.Current;
            var due = st.Dop.PendingFromCutoff > 0 || st.Usd.PendingFromCutoff > 0;
            var extras = "";
            if (ledger.HasInstallmentLine)
                extras += $"\nCuotas por facturar: {Money.Format(ledger.Line.Used, Currency.DOP)}";
            if (card.HasRewards)
                extras += $"\n{card.RewardsName}: {ledger.Rewards.Balance:N0}";
            rows.Add(new ListRow
            {
                Id = card.Id,
                Title = card.ToString(),
                Subtitle = $"{banks.GetValueOrDefault(card.BankId, "?")}\nCorte: {Money.Date(st.NextCycle.Cutoff)}\nPago: {Money.Date(st.UpcomingPayment)}{extras}",
                Right = Money.Format(st.Dop.Current, Currency.DOP),
                RightDetail = ledger.HasUsd ? Money.Format(st.Usd.Current, Currency.USD) : string.Empty,
                Badge = due && st.LastCycle.PaymentDue >= DateTime.Today ? "Pago pendiente" : string.Empty,
                Tone = st.Dop.Current > 0 ? Tone.Negative : Tone.Neutral,
                Usage = new[] { UsageBar.For(st.Dop), UsageBar.For(st.Usd) }.OfType<UsageBar>().ToList()
            });
        }
        Summary = $"Deuda total: {Money.Format(dop, Currency.DOP)}  ·  {Money.Format(usd, Currency.USD)}";
        return rows;
    }
}

public class LoansViewModel(Database db, PlanningService planning) : ListViewModelBase
{
    public override string EmptyText => "No hay préstamos. Registre los que tiene para seguir sus cuotas y su saldo.";
    public override string AddText => "+ Nuevo préstamo";
    protected override string OpenRoute => Routes.LoanDetail;
    protected override string NewRoute => Routes.LoanEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Préstamos";
        var banks = await db.GetBankNamesAsync();
        var cal = await planning.GetCalendarAsync();
        var rows = new List<ListRow>();
        foreach (var loan in (await db.GetAllAsync<Loan>()).OrderBy(l => l.Name))
        {
            var schedule = await planning.GetLoanScheduleAsync(loan, cal);
            var balance = LoanCalculator.CurrentBalance(schedule, loan);
            var next = schedule.FirstOrDefault(r => !r.IsPaid);
            rows.Add(new ListRow
            {
                Id = loan.Id,
                Title = loan.Name,
                Subtitle = $"{banks.GetValueOrDefault(loan.BankId, "Sin banco")} · {(next?.AnnualRate ?? loan.AnnualRate):0.##} %"
                         + (LoanCalculator.HasVariableRate(loan) ? " (variable)" : "") + $" · {loan.TermMonths} meses\n"
                         + (next is null ? "Saldado" : $"Próxima cuota: {Money.Date(next.Date)}"),
                Right = Money.Format(LoanCalculator.CurrentTotalPayment(schedule, loan), loan.Currency),
                RightDetail = "Saldo " + Money.Format(balance, loan.Currency),
                Badge = next is not null && next.Date < DateTime.Today ? "Cuota vencida" : string.Empty
            });
        }
        Summary = Texts.Count(rows.Count, "préstamo", "préstamos");
        return rows;
    }
}

public abstract class RecurringListViewModel<T>(Database db) : ListViewModelBase where T : RecurringItem, new()
{
    protected abstract Tone AmountTone { get; }

    protected virtual bool Include(T item) => true;

    /// <summary>Equivalente mensual en DOP de los elementos activos.</summary>
    protected static decimal MonthlyDop(IEnumerable<T> items) =>
        items.Where(i => i.IsActive).Sum(i => Money.ToDop(RecurrenceCalculator.MonthlyEquivalent(i), i.Currency));

    protected virtual string SummaryFor(IReadOnlyList<T> items) => $"Equivalente mensual: {Money.Format(MonthlyDop(items), Currency.DOP)}";

    /// <summary>Ruta de edición propia de un elemento; null usa la de la lista.</summary>
    protected virtual string? RouteFor(T item) => null;

    /// <summary>Etiqueta extra para elementos activos sin otra etiqueta.</summary>
    protected virtual string ExtraBadge(T item) => string.Empty;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var items = (await db.GetAllAsync<T>()).Where(Include).ToList();
        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id, a => a.Name);
        var cards = (await db.GetAllAsync<CreditCard>()).ToDictionary(c => c.Id, c => "💳 " + c);
        var categories = await db.GetCategoryNamesAsync();
        Summary = SummaryFor(items);
        string PaidWith(T i) => i is RecurringExpense { CreditCardId: > 0 } e && cards.TryGetValue(e.CreditCardId, out var c)
            ? c : accounts.GetValueOrDefault(i.AccountId, "⚠ Sin cuenta");
        return items.OrderByDescending(i => i.IsActive).ThenBy(i => i.Name).Select(i => new ListRow
        {
            Id = i.Id,
            Title = i.Name,
            Subtitle = string.Join("\n", new[]
            {
                Describe(i),
                string.Join(" · ", new[] { PaidWith(i), categories.GetValueOrDefault(i.CategoryId) }.Where(x => !string.IsNullOrEmpty(x)))
            }),
            Right = (i.IsVariable ? "≈ " : "") + Money.Format(i.Amount, i.Currency),
            RightDetail = i.Frequency == Frequency.SemiMonthly && i.SplitSemiMonthly ? "Mensual · " + Money.Format(i.PerOccurrence(), i.Currency) + " por quincena" : Options.FrequencyName(i.Frequency),
            Badge = !i.IsActive ? "Inactivo" : i.IsVariable ? "Variable" : ExtraBadge(i) is { Length: > 0 } extra ? extra : i.AutoConfirm ? "Automático" : string.Empty,
            Tone = i.IsActive ? AmountTone : Tone.Neutral,
            Route = RouteFor(i)
        });
    }

    private static string Describe(T i) => i.Frequency switch
    {
        Frequency.Once => $"El {Money.ShortDate(i.StartDate)}",
        Frequency.Monthly => $"Día {i.Day1} de cada mes",
        Frequency.SemiMonthly => $"Días {i.Day1} y {i.Day2} de cada mes",
        Frequency.Yearly => $"Cada {i.StartDate:dd/MM}",
        _ => $"Desde {Money.ShortDate(i.StartDate)}"
    };
}

public class IncomesViewModel(Database db) : RecurringListViewModel<Income>(db)
{
    public override string EmptyText => "No hay ingresos recurrentes (salario, alquileres cobrados, etc.).";
    public override string AddText => "+ Nuevo ingreso";
    protected override string OpenRoute => Routes.IncomeEdit;
    protected override string NewRoute => Routes.IncomeEdit;
    protected override Tone AmountTone => Tone.Positive;

    public override Task LoadAsync()
    {
        Title = "Ingresos recurrentes";
        return base.LoadAsync();
    }
}

public class ExpensesViewModel(Database db) : RecurringListViewModel<RecurringExpense>(db)
{
    public override string EmptyText => "No hay gastos recurrentes (luz, internet, alquiler, etc.).";
    public override string AddText => "+ Nuevo gasto";
    protected override string OpenRoute => Routes.ExpenseEdit;
    protected override string NewRoute => Routes.ExpenseEdit;
    protected override Tone AmountTone => Tone.Negative;

    // Las suscripciones son gastos recurrentes: se listan y suman aquí, y se editan en su propio formulario.
    protected override string? RouteFor(RecurringExpense item) => item.IsSubscription ? Routes.SubscriptionEdit : null;
    protected override string ExtraBadge(RecurringExpense item) => item.IsSubscription ? "Suscripción" : string.Empty;

    protected override string SummaryFor(IReadOnlyList<RecurringExpense> items)
    {
        var total = MonthlyDop(items);
        var subs = MonthlyDop(items.Where(i => i.IsSubscription));
        var text = $"Equivalente mensual: {Money.Format(total, Currency.DOP)}";
        return subs > 0 ? $"{text}\nIncluye {Money.Format(subs, Currency.DOP)} en suscripciones" : text;
    }

    public override Task LoadAsync()
    {
        Title = "Gastos recurrentes";
        return base.LoadAsync();
    }
}

public class SubscriptionsViewModel(Database db) : RecurringListViewModel<RecurringExpense>(db)
{
    public override string EmptyText => "No hay suscripciones. Agregue Netflix, Spotify, iCloud, el gimnasio, etc.";
    public override string AddText => "+ Nueva suscripción";
    protected override string OpenRoute => Routes.SubscriptionEdit;
    protected override string NewRoute => Routes.SubscriptionEdit;
    protected override Tone AmountTone => Tone.Negative;
    protected override bool Include(RecurringExpense item) => item.IsSubscription;

    protected override string SummaryFor(IReadOnlyList<RecurringExpense> items)
    {
        var monthly = MonthlyDop(items);
        return $"{Money.Format(monthly, Currency.DOP)} al mes · {Money.Format(monthly * 12, Currency.DOP)} al año";
    }

    public override Task LoadAsync()
    {
        Title = "Suscripciones";
        return base.LoadAsync();
    }
}

public class DebtsViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay deudas. Registre lo que debe a alguien o lo que le deben a usted.";
    public override string AddText => "+ Nueva deuda";
    protected override string OpenRoute => Routes.DebtEdit;
    protected override string NewRoute => Routes.DebtEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Deudas";
        var debts = await db.GetAllAsync<Debt>();
        var paid = PlanningService.DebtPaidAmounts(await db.GetAllAsync<AccountMovement>(), debts);
        decimal owe = 0, owed = 0;
        var rows = new List<ListRow>();
        foreach (var d in debts)
        {
            var balance = Math.Max(0, d.Amount - paid.GetValueOrDefault(d.Id));
            var dop = Money.ToDop(balance, d.Currency);
            if (d.Direction == DebtDirection.IOwe) owe += dop; else owed += dop;
            var plan = d.InstallmentAmount > 0
                ? $"Cuota {Money.Format(d.InstallmentAmount, d.Currency)} el día {d.PaymentDay}"
                : d.DueDate is { } due ? $"Vence el {Money.ShortDate(due)}" : "Sin fecha";
            rows.Add(new ListRow
            {
                Id = d.Id,
                Title = (d.Direction == DebtDirection.IOwe ? "Debo a " : "Me debe ") + d.Name,
                Subtitle = string.Join("\n", new[] { d.Notes, plan }.Where(x => !string.IsNullOrWhiteSpace(x))),
                Right = Money.Format(balance, d.Currency),
                RightDetail = $"de {Money.Format(d.Amount, d.Currency)}",
                Badge = balance <= 0 ? "Saldada" : d.DueDate is { } dd && dd < DateTime.Today ? "Vencida" : string.Empty,
                Tone = balance <= 0 ? Tone.Neutral : d.Direction == DebtDirection.IOwe ? Tone.Negative : Tone.Positive
            });
        }
        Summary = $"Debo: {Money.Format(owe, Currency.DOP)} · Me deben: {Money.Format(owed, Currency.DOP)}";
        return rows.OrderBy(r => r.Badge == "Saldada").ThenBy(r => r.Title);
    }
}

public class CategoriesViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay categorías. Cree una para clasificar sus ingresos y gastos.";
    public override string AddText => "+ Nueva categoría";
    protected override string OpenRoute => Routes.CategoryEdit;
    protected override string NewRoute => Routes.CategoryEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Categorías";
        var all = await db.GetAllAsync<Category>();
        var rows = new List<ListRow>();
        foreach (var kind in new[] { CategoryKind.Expense, CategoryKind.Income })
        {
            foreach (var parent in all.Where(c => c.ParentId == 0 && c.Kind == kind).OrderBy(c => c.Name))
            {
                var children = all.Where(c => c.ParentId == parent.Id).OrderBy(c => c.Name).ToList();
                rows.Add(new ListRow
                {
                    Id = parent.Id,
                    Title = parent.Name,
                    Subtitle = children.Count == 0 ? "" : Texts.Count(children.Count, "subcategoría", "subcategorías"),
                    Badge = kind == CategoryKind.Income ? "Ingreso" : "Gasto",
                    Tone = kind == CategoryKind.Income ? Tone.Positive : Tone.Negative
                });
                rows.AddRange(children.Select(c => new ListRow { Id = c.Id, Title = c.Name, IsChild = true }));
            }
        }
        Summary = "Toque una categoría para editarla. Las subcategorías aparecen debajo de su categoría.";
        return rows;
    }
}
