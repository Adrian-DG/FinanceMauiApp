using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public class BanksViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay bancos registrados.";
    public override string AddText => "+ Nuevo banco";
    protected override string OpenRoute => Routes.BankEdit;
    protected override string NewRoute => Routes.BankEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var banks = await db.GetAllAsync<Bank>();
        Summary = $"{banks.Count} banco(s)";
        return banks.OrderBy(b => b.Name).Select(b => new ListRow { Id = b.Id, Title = b.Name, Subtitle = b.Notes ?? string.Empty });
    }
}

public class AccountsViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay cuentas de ahorro. Primero registre un banco.";
    public override string AddText => "+ Nueva cuenta";
    protected override string OpenRoute => Routes.AccountEdit;
    protected override string NewRoute => Routes.AccountEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var banks = await db.GetBankNamesAsync();
        var accounts = await db.GetAllAsync<SavingsAccount>();
        var dop = accounts.Where(a => a.Currency == Currency.DOP).Sum(a => a.Balance);
        var usd = accounts.Where(a => a.Currency == Currency.USD).Sum(a => a.Balance);
        Summary = $"Total: {Money.Format(dop, Currency.DOP)}  ·  {Money.Format(usd, Currency.USD)}";

        return accounts.OrderBy(a => banks.GetValueOrDefault(a.BankId)).ThenBy(a => a.Name).Select(a => new ListRow
        {
            Id = a.Id,
            Title = a.Name,
            Subtitle = $"{banks.GetValueOrDefault(a.BankId, "?")}{(string.IsNullOrWhiteSpace(a.AccountNumber) ? "" : " · " + a.AccountNumber)}",
            Right = Money.Format(a.Balance, a.Currency)
        });
    }
}

public class CardsViewModel(Database db, PlanningService planning) : ListViewModelBase
{
    public override string EmptyText => "No hay tarjetas de crédito. Primero registre un banco.";
    public override string AddText => "+ Nueva tarjeta";
    protected override string OpenRoute => Routes.CardDetail;
    protected override string NewRoute => Routes.CardEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var banks = await db.GetBankNamesAsync();
        var cal = await planning.GetCalendarAsync();
        var rows = new List<ListRow>();
        decimal dop = 0, usd = 0;
        foreach (var card in (await db.GetAllAsync<CreditCard>()).OrderBy(c => c.Name))
        {
            var st = CardCalculator.Status(card, await db.GetCardTransactionsAsync(card.Id), cal);
            dop += st.Dop.Current;
            usd += st.Usd.Current;
            var digits = string.IsNullOrWhiteSpace(card.LastFourDigits) ? "" : $" ****{card.LastFourDigits}";
            rows.Add(new ListRow
            {
                Id = card.Id,
                Title = card.Name + digits,
                Subtitle = $"{banks.GetValueOrDefault(card.BankId, "?")}\nPróximo corte: {Money.Date(st.NextCycle.Cutoff)}\nPróximo pago: {Money.Date(st.UpcomingPayment)}",
                Right = Money.Format(st.Dop.Current, Currency.DOP),
                RightDetail = Money.Format(st.Usd.Current, Currency.USD)
            });
        }
        Summary = $"Deuda total: {Money.Format(dop, Currency.DOP)}  ·  {Money.Format(usd, Currency.USD)}";
        return rows;
    }
}

public class LoansViewModel(Database db, PlanningService planning) : ListViewModelBase
{
    public override string EmptyText => "No hay préstamos registrados.";
    public override string AddText => "+ Nuevo préstamo";
    protected override string OpenRoute => Routes.LoanDetail;
    protected override string NewRoute => Routes.LoanEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var banks = await db.GetBankNamesAsync();
        var cal = await planning.GetCalendarAsync();
        var rows = new List<ListRow>();
        foreach (var loan in (await db.GetAllAsync<Loan>()).OrderBy(l => l.Name))
        {
            var schedule = LoanCalculator.Schedule(loan, cal);
            var balance = LoanCalculator.CurrentBalance(schedule, loan);
            var next = schedule.FirstOrDefault(r => !r.IsPaid);
            rows.Add(new ListRow
            {
                Id = loan.Id,
                Title = loan.Name,
                Subtitle = $"{banks.GetValueOrDefault(loan.BankId, "Sin banco")} · {loan.AnnualRate:0.##}% · {loan.TermMonths} meses\n"
                         + (next is null ? "Pagado" : $"Próxima cuota: {Money.Date(next.Date)}"),
                Right = Money.Format(LoanCalculator.Payment(loan), loan.Currency),
                RightDetail = "Balance " + Money.Format(balance, loan.Currency)
            });
        }
        Summary = $"{rows.Count} préstamo(s)";
        return rows;
    }
}

public abstract class RecurringListViewModel<T>(Database db) : ListViewModelBase where T : RecurringItem, new()
{
    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        var items = await db.GetAllAsync<T>();
        var monthly = items.Sum(i => Money.ToDop(RecurrenceCalculator.MonthlyEquivalent(i), i.Currency));
        Summary = $"Equivalente mensual: {Money.Format(monthly, Currency.DOP)}";
        return items.OrderByDescending(i => i.IsActive).ThenBy(i => i.Name).Select(i => new ListRow
        {
            Id = i.Id,
            Title = i.Name + (i.IsActive ? "" : " (inactivo)"),
            Subtitle = Describe(i),
            Right = Money.Format(i.Amount, i.Currency),
            RightDetail = Options.FrequencyName(i.Frequency)
        });
    }

    protected virtual string Describe(T i) => i.Frequency switch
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
    public override string EmptyText => "No hay ingresos registrados.";
    public override string AddText => "+ Nuevo ingreso";
    protected override string OpenRoute => Routes.IncomeEdit;
    protected override string NewRoute => Routes.IncomeEdit;
}

public class ExpensesViewModel(Database db) : RecurringListViewModel<RecurringExpense>(db)
{
    public override string EmptyText => "No hay gastos recurrentes registrados.";
    public override string AddText => "+ Nuevo gasto";
    protected override string OpenRoute => Routes.ExpenseEdit;
    protected override string NewRoute => Routes.ExpenseEdit;

    protected override string Describe(RecurringExpense i) =>
        (string.IsNullOrWhiteSpace(i.Category) ? "" : i.Category + " · ") + base.Describe(i);
}
