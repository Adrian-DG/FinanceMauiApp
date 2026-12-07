using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public class TransactionRow
{
    public required CardTransaction Transaction { get; init; }
    public int Id => Transaction.Id;
    public string Description => string.IsNullOrWhiteSpace(Transaction.Description)
        ? (Transaction.Type == TransactionType.Payment ? "Pago" : "Consumo")
        : Transaction.Description;
    public string DateText => Money.ShortDate(Transaction.Date);
    public string AmountText => (Transaction.Type == TransactionType.Payment ? "−" : "") + Money.Format(Transaction.Amount, Transaction.Currency);
    public bool IsPayment => Transaction.Type == TransactionType.Payment;
}

public partial class CardDetailViewModel(Database db, PlanningService planning) : BaseViewModel, IQueryAttributable
{
    private int _id;

    public ObservableCollection<TransactionRow> Transactions { get; } = [];

    [ObservableProperty] public partial string CardName { get; set; } = string.Empty;
    [ObservableProperty] public partial string BankName { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastCutoff { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string NextCutoff { get; set; } = string.Empty;
    [ObservableProperty] public partial string NextPayment { get; set; } = string.Empty;

    [ObservableProperty] public partial string DopCurrent { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopAtCutoff { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopPending { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopAvailable { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdCurrent { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdAtCutoff { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdPending { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdAvailable { get; set; } = string.Empty;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var card = await db.GetAsync<CreditCard>(_id);
        if (card is null) return;
        var bank = await db.GetAsync<Bank>(card.BankId);
        var txs = await db.GetCardTransactionsAsync(card.Id);
        var st = CardCalculator.Status(card, txs, await planning.GetCalendarAsync());

        Title = card.Name;
        CardName = card.Name + (string.IsNullOrWhiteSpace(card.LastFourDigits) ? "" : $" ****{card.LastFourDigits}");
        BankName = bank?.Name ?? string.Empty;
        LastCutoff = Money.Date(st.LastCycle.Cutoff);
        LastPayment = Money.Date(st.LastCycle.PaymentDue) + (st.LastCycle.PaymentDue < DateTime.Today ? " (vencida)" : "");
        NextCutoff = Money.Date(st.NextCycle.Cutoff);
        NextPayment = Money.Date(st.NextCycle.PaymentDue);

        DopCurrent = Money.Format(st.Dop.Current, Currency.DOP);
        DopAtCutoff = Money.Format(st.Dop.AtCutoff, Currency.DOP);
        DopPending = Money.Format(st.Dop.PendingFromCutoff, Currency.DOP);
        DopAvailable = Money.Format(st.Dop.Available, Currency.DOP);
        UsdCurrent = Money.Format(st.Usd.Current, Currency.USD);
        UsdAtCutoff = Money.Format(st.Usd.AtCutoff, Currency.USD);
        UsdPending = Money.Format(st.Usd.PendingFromCutoff, Currency.USD);
        UsdAvailable = Money.Format(st.Usd.Available, Currency.USD);

        Transactions.Clear();
        foreach (var t in txs)
            Transactions.Add(new TransactionRow { Transaction = t });
    }

    [RelayCommand]
    private Task Edit() => GoToAsync($"{Routes.CardEdit}?id={_id}");

    [RelayCommand]
    private Task AddTransaction() => GoToAsync($"{Routes.TransactionEdit}?cardId={_id}");

    [RelayCommand]
    private Task OpenTransaction(TransactionRow? row) =>
        row is null ? Task.CompletedTask : GoToAsync($"{Routes.TransactionEdit}?id={row.Id}&cardId={_id}");
}

public class AmortizationRowView(AmortizationRow row, Currency currency)
{
    public string Number => row.Number.ToString();
    public string Date => Money.ShortDate(row.Date);
    public string Payment => Money.Format(row.Payment, currency);
    public string Interest => Money.Format(row.Interest, currency);
    public string Principal => Money.Format(row.Principal, currency);
    public string Balance => Money.Format(row.Balance, currency);
    public bool IsPaid => row.IsPaid;
    public double Opacity => row.IsPaid ? 0.5 : 1.0;
}

public partial class LoanDetailViewModel(Database db, PlanningService planning) : BaseViewModel, IQueryAttributable
{
    private int _id;

    public ObservableCollection<AmortizationRowView> Schedule { get; } = [];

    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial string Payment { get; set; } = string.Empty;
    [ObservableProperty] public partial string Balance { get; set; } = string.Empty;
    [ObservableProperty] public partial string NextPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string Totals { get; set; } = string.Empty;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var loan = await db.GetAsync<Loan>(_id);
        if (loan is null) return;
        var bank = loan.BankId == 0 ? null : await db.GetAsync<Bank>(loan.BankId);
        var schedule = LoanCalculator.Schedule(loan, await planning.GetCalendarAsync());
        var c = loan.Currency;

        Title = loan.Name;
        var freq = loan.Frequency == LoanFrequency.SemiMonthly ? $"quincenal (días {loan.PaymentDay} y {loan.SecondPaymentDay})" : $"mensual (día {loan.PaymentDay})";
        Summary = $"{bank?.Name ?? "Sin banco"} · {Money.Format(loan.Principal, c)} al {loan.AnnualRate:0.##}% anual · {loan.TermMonths} meses · pago {freq}";
        Payment = Money.Format(LoanCalculator.Payment(loan), c);
        Balance = Money.Format(LoanCalculator.CurrentBalance(schedule, loan), c);
        var next = schedule.FirstOrDefault(r => !r.IsPaid);
        NextPayment = next is null ? "Préstamo saldado" : $"{Money.Date(next.Date)} (cuota {next.Number} de {schedule.Count})";
        var totalInterest = schedule.Sum(r => r.Interest);
        Totals = $"Total intereses: {Money.Format(totalInterest, c)} · Total a pagar: {Money.Format(schedule.Sum(r => r.Payment), c)}";

        Schedule.Clear();
        foreach (var r in schedule)
            Schedule.Add(new AmortizationRowView(r, c));
    }

    [RelayCommand]
    private Task Edit() => GoToAsync($"{Routes.LoanEdit}?id={_id}");
}

public partial class DashboardViewModel(PlanningService planning) : BaseViewModel
{
    public ObservableCollection<PlannedMovement> Movements { get; } = [];

    [ObservableProperty] public partial DateTime FromDate { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] public partial DateTime ToDate { get; set; } = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1).AddDays(-1);
    [ObservableProperty] public partial bool IncludeSavings { get; set; } = true;

    [ObservableProperty] public partial string AvailableTotal { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsNegative { get; set; }
    [ObservableProperty] public partial string RateText { get; set; } = string.Empty;

    [ObservableProperty] public partial string DopSavings { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopIncomes { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopExpenses { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopLoans { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopCards { get; set; } = string.Empty;
    [ObservableProperty] public partial string DopAvailable { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdSavings { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdIncomes { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdExpenses { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdLoans { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdCards { get; set; } = string.Empty;
    [ObservableProperty] public partial string UsdAvailable { get; set; } = string.Empty;

    [ObservableProperty] public partial string Debts { get; set; } = string.Empty;
    [ObservableProperty] public partial string MonthlyFlow { get; set; } = string.Empty;

    private PlanResult? _last;

    partial void OnIncludeSavingsChanged(bool value) => ShowTotals();

    public override Task LoadAsync() => Calculate();

    [RelayCommand]
    private async Task Calculate()
    {
        if (IsBusy) return;
        if (ToDate < FromDate)
        {
            await AlertAsync("La fecha final es anterior a la inicial.");
            return;
        }
        IsBusy = true;
        try
        {
            _last = await planning.BuildAsync(FromDate, ToDate);
            Movements.Clear();
            foreach (var m in _last.Movements)
                Movements.Add(m);
            ShowTotals();
        }
        catch (Exception ex)
        {
            await AlertAsync(ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ThisMonth()
    {
        FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        ToDate = FromDate.AddMonths(1).AddDays(-1);
        return Calculate();
    }

    [RelayCommand]
    private Task NextMonth()
    {
        FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1);
        ToDate = FromDate.AddMonths(1).AddDays(-1);
        return Calculate();
    }

    [RelayCommand]
    private Task FromToday()
    {
        FromDate = DateTime.Today;
        ToDate = DateTime.Today.AddDays(30);
        return Calculate();
    }

    private void ShowTotals()
    {
        if (_last is null) return;
        var d = _last.Dop;
        var u = _last.Usd;
        string F(decimal v, Currency c) => Money.Format(v, c);

        DopSavings = F(d.Savings, Currency.DOP);
        DopIncomes = F(d.Incomes, Currency.DOP);
        DopExpenses = F(d.Expenses, Currency.DOP);
        DopLoans = F(d.Loans, Currency.DOP);
        DopCards = F(d.Cards, Currency.DOP);
        DopAvailable = F(d.Available(IncludeSavings), Currency.DOP);
        UsdSavings = F(u.Savings, Currency.USD);
        UsdIncomes = F(u.Incomes, Currency.USD);
        UsdExpenses = F(u.Expenses, Currency.USD);
        UsdLoans = F(u.Loans, Currency.USD);
        UsdCards = F(u.Cards, Currency.USD);
        UsdAvailable = F(u.Available(IncludeSavings), Currency.USD);

        var total = d.Available(IncludeSavings) + Money.ToDop(u.Available(IncludeSavings), Currency.USD);
        AvailableTotal = F(total, Currency.DOP);
        IsNegative = total < 0;
        RateText = $"Consolidado en pesos · tasa US$1 = {F(Money.UsdRate, Currency.DOP)}";

        Debts = $"Tarjetas: {F(_last.TotalCardDebtDop, Currency.DOP)} + {F(_last.TotalCardDebtUsd, Currency.USD)}\n"
              + $"Préstamos: {F(_last.TotalLoanBalanceDop, Currency.DOP)} + {F(_last.TotalLoanBalanceUsd, Currency.USD)}";
        MonthlyFlow = $"Ingresos ≈ {F(_last.MonthlyIncomeDop, Currency.DOP)} / mes · Gastos recurrentes ≈ {F(_last.MonthlyExpenseDop, Currency.DOP)} / mes";
    }
}

public partial class SettingsViewModel(Database db) : BaseViewModel
{
    public ObservableCollection<Holiday> Holidays { get; } = [];

    [ObservableProperty] public partial string UsdRate { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime NewHolidayDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string NewHolidayName { get; set; } = string.Empty;
    [ObservableProperty] public partial string Year { get; set; } = DateTime.Today.Year.ToString();
    [ObservableProperty] public partial bool ShowPast { get; set; }

    public string DatabasePath => Database.DatabasePath;

    partial void OnShowPastChanged(bool value) => _ = LoadAsync();

    public override async Task LoadAsync()
    {
        UsdRate = Parse.Text(Money.UsdRate);
        var from = ShowPast ? DateTime.MinValue : DateTime.Today;
        var list = (await db.GetAllAsync<Holiday>()).Where(h => h.Date >= from).OrderBy(h => h.Date);
        Holidays.Clear();
        foreach (var h in list)
            Holidays.Add(h);
    }

    [RelayCommand]
    private async Task SaveRate()
    {
        if (!Parse.TryDecimal(UsdRate, out var r) || r <= 0)
        {
            await AlertAsync("Indique una tasa válida.");
            return;
        }
        Money.UsdRate = r;
        await AlertAsync("Tasa guardada.");
    }

    [RelayCommand]
    private async Task AddHoliday()
    {
        if (string.IsNullOrWhiteSpace(NewHolidayName))
        {
            await AlertAsync("Indique el nombre del feriado.");
            return;
        }
        await db.SaveAsync(new Holiday { Date = NewHolidayDate.Date, Name = NewHolidayName.Trim() });
        NewHolidayName = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteHoliday(Holiday? h)
    {
        if (h is null) return;
        if (!await ConfirmAsync($"¿Eliminar \"{h.Name}\" ({Money.ShortDate(h.Date)})?")) return;
        await db.DeleteAsync(h);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadDefaults()
    {
        var y = Parse.Int(Year);
        if (y is < 2000 or > 2100)
        {
            await AlertAsync("Indique un año válido.");
            return;
        }
        var added = await db.AddDefaultHolidaysAsync(y);
        await AlertAsync($"Se agregaron {added} feriado(s) de {y}. Verifique las fechas con el calendario oficial.");
        await LoadAsync();
    }
}
