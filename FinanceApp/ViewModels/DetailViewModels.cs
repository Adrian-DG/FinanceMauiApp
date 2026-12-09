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
    private Task PayFromAccount() => GoToAsync(Routes.MovementEdit, new Dictionary<string, object>
    {
        ["type"] = (int)MovementType.CardPayment,
        ["cardId"] = _id
    });

    [RelayCommand]
    private Task OpenTransaction(TransactionRow? row) =>
        row is null ? Task.CompletedTask : GoToAsync($"{Routes.TransactionEdit}?id={row.Id}&cardId={_id}");
}

public class AmortizationRowView(AmortizationRow row, Currency currency, bool showRate = false)
{
    public string Number => row.Number.ToString();
    /// <summary>Fecha (y tasa aplicada, si el préstamo tiene tasa variable).</summary>
    public string Date => showRate ? $"{Money.ShortDate(row.Date)} · {row.AnnualRate:0.##}%" : Money.ShortDate(row.Date);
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
    [ObservableProperty] public partial string PaidFrom { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaidNote { get; set; } = string.Empty;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id =query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var loan = await db.GetAsync<Loan>(_id);
        if (loan is null) return;
        var bank = loan.BankId == 0 ? null : await db.GetAsync<Bank>(loan.BankId);
        var schedule = LoanCalculator.Schedule(loan, await planning.GetCalendarAsync(), await planning.GetLoanPaidPredicateAsync(loan));
        var c = loan.Currency;

        Title = loan.Name;
        var freq = loan.Frequency == LoanFrequency.SemiMonthly ? $"quincenal (días {loan.PaymentDay} y {loan.SecondPaymentDay})" : $"mensual (día {loan.PaymentDay})";
        Summary = $"{bank?.Name ?? "Sin banco"} · {Money.Format(loan.Principal, c)} al {LoanCalculator.RateSummary(loan)} anual · {loan.TermMonths} meses · pago {freq}";
        // Con tasa variable la cuota cambia: mostrar la de la próxima cuota pendiente.
        Payment = Money.Format(LoanCalculator.CurrentPayment(schedule, loan), c);
        var showRate = LoanCalculator.HasVariableRate(loan);
        Balance = Money.Format(LoanCalculator.CurrentBalance(schedule, loan), c);
        var next = schedule.FirstOrDefault(r => !r.IsPaid);
        NextPayment = next is null ? "Préstamo saldado" : $"{Money.Date(next.Date)} (cuota {next.Number} de {schedule.Count})";
        var account = await db.GetAsync<SavingsAccount>(loan.AccountId);
        PaidFrom = account is null ? "Sin cuenta de pago asignada" : $"Se paga desde: {account.Name}";
        PaidNote = "Las cuotas se confirman desde Inicio › Por confirmar. " + (loan.PaidInstallments is { } k and > 0
            ? $"Las cuotas 1 a {k} se registraron como pagadas al crear el préstamo."
            : loan.PaidInstallments is 0 ? "Se registró sin cuotas pagadas."
            : "Las cuotas anteriores al último mes se consideran pagadas.");
        var totalInterest = schedule.Sum(r => r.Interest);
        Totals = $"Total intereses: {Money.Format(totalInterest, c)} · Total a pagar: {Money.Format(schedule.Sum(r => r.Payment), c)}";

        Schedule.Clear();
        foreach (var r in schedule)
            Schedule.Add(new AmortizationRowView(r, c, showRate));
    }

    [RelayCommand]
    private Task Edit() => GoToAsync($"{Routes.LoanEdit}?id={_id}");

    [RelayCommand]
    private Task Simulate() => GoToAsync($"{Routes.LoanSimulator}?id={_id}");
}

