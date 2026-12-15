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
    /// <summary>Puntos que generó (ej. "+12 puntos"); vacío si no genera.</summary>
    public string PointsText { get; init; } = string.Empty;
    public bool HasPoints => !string.IsNullOrEmpty(PointsText);
}

/// <summary>Compra en cuotas en el detalle de la tarjeta.</summary>
public class InstallmentPlanRow(InstallmentStatus s)
{
    public int Id => s.Plan.Id;
    public string Title => string.IsNullOrWhiteSpace(s.Plan.Description) ? "Compra en cuotas" : s.Plan.Description;
    public string Detail => s.IsFinished
        ? $"Completada · {s.Rows.Count} cuotas de {Money.Format(s.Payment, s.Currency)}"
        : $"Cuota {s.Billed + 1} de {s.Rows.Count} el {Money.ShortDate(s.Next!.Cutoff)}"
          + (s.Plan.AnnualRate > 0 ? $" · {s.Plan.AnnualRate:0.##} %" : " · sin intereses");
    public string Right => Money.Format(s.Payment, s.Currency) + "/mes";
    public string RightDetail => s.IsFinished ? "✓" : "Restan " + Money.Format(s.RemainingToPay, s.Currency);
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
    [ObservableProperty] public partial bool HasUsd { get; set; }

    // Límite aprobado e indicadores de uso
    public ObservableCollection<CardLimitRow> Limits { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoLimits))] public partial bool HasLimits { get; set; }
    public bool HasNoLimits => !HasLimits;
    [ObservableProperty] public partial string LimitActionText { get; set; } = "Aumentar límite";
    [ObservableProperty] public partial string PaymentBadge { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPaymentBadge { get; set; }

    // Línea de cuotas
    public ObservableCollection<InstallmentPlanRow> Plans { get; } = [];
    [ObservableProperty] public partial bool HasInstallmentLine { get; set; }
    [ObservableProperty] public partial string LineLimit { get; set; } = string.Empty;
    [ObservableProperty] public partial string LineUsed { get; set; } = string.Empty;
    [ObservableProperty] public partial string LineAvailable { get; set; } = string.Empty;
    [ObservableProperty] public partial string LineNote { get; set; } = string.Empty;

    // Puntos / millas
    [ObservableProperty] public partial bool HasRewards { get; set; }
    [ObservableProperty] public partial string RewardsTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string RewardsBalance { get; set; } = string.Empty;
    [ObservableProperty] public partial string RewardsDetail { get; set; } = string.Empty;

    private CreditCard? _card;
    private RewardsStatus? _rewards;

    /// <summary>Saldo al corte: 0 si se pagó completo; con abono parcial, lo facturado y lo abonado.</summary>
    private static string CutoffText(CurrencyBalance b) => b.CutoffState switch
    {
        CutoffPaymentState.Paid => $"{Money.Format(0, b.Currency)}\nPagado ✓",
        CutoffPaymentState.Partial => $"{Money.Format(b.AtCutoff, b.Currency)}\nAbonado {Money.Format(b.PaidToCutoff, b.Currency)}",
        _ => Money.Format(b.CutoffToShow, b.Currency)
    };

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var card = await db.GetAsync<CreditCard>(_id);
        if (card is null) return;
        _card = card;
        var bank = await db.GetAsync<Bank>(card.BankId);
        var ledger = await planning.GetCardLedgerAsync(card);
        var txs = ledger.Transactions;
        var st = ledger.Status;
        HasUsd = ledger.HasUsd;

        Title = card.Name;
        CardName = card.Name + (string.IsNullOrWhiteSpace(card.LastFourDigits) ? "" : $" ****{card.LastFourDigits}");
        BankName = bank?.Name ?? string.Empty;
        LastCutoff = Money.Date(st.LastCycle.Cutoff);
        LastPayment = Money.Date(st.LastCycle.PaymentDue) + (st.IsOverdue ? " (vencida)" : "");
        NextCutoff = Money.Date(st.NextCycle.Cutoff);
        NextPayment = Money.Date(st.NextCycle.PaymentDue);

        DopCurrent = Money.Format(st.Dop.Current, Currency.DOP);
        DopAtCutoff = CutoffText(st.Dop);
        DopPending = Money.Format(st.Dop.PendingFromCutoff, Currency.DOP);
        DopAvailable = Money.Format(st.Dop.Available, Currency.DOP);
        UsdCurrent = Money.Format(st.Usd.Current, Currency.USD);
        UsdAtCutoff = CutoffText(st.Usd);
        UsdPending = Money.Format(st.Usd.PendingFromCutoff, Currency.USD);
        UsdAvailable = Money.Format(st.Usd.Available, Currency.USD);

        // Límite aprobado (por moneda) con su barra de uso, igual que en la lista de tarjetas.
        Limits.Clear();
        foreach (var b in new[] { st.Dop, st.Usd })
            if (UsageBar.For(b) is { } usage)
                Limits.Add(new CardLimitRow(
                    b.Currency == Currency.USD ? "Límite aprobado en dólares" : "Límite aprobado en pesos",
                    Money.Format(b.Limit, b.Currency),
                    $"Consumido {Money.Format(Math.Max(0, b.Current), b.Currency)}",
                    usage));
        HasLimits = Limits.Count > 0;
        LimitActionText = HasLimits ? "Aumentar límite" : "Registrar límite";
        HasPaymentBadge = st.HasPendingStatement;
        PaymentBadge = st.IsOverdue ? $"Pago vencido · venció el {Money.ShortDate(st.LastCycle.PaymentDue)}"
            : st.IsPaymentDue ? $"Pago pendiente · vence el {Money.ShortDate(st.LastCycle.PaymentDue)}"
            : string.Empty;

        // Línea de cuotas
        HasInstallmentLine = ledger.HasInstallmentLine;
        LineLimit = Money.Format(ledger.Line.Limit, Currency.DOP);
        LineUsed = Money.Format(ledger.Line.Used, Currency.DOP);
        LineAvailable = Money.Format(ledger.Line.Available, Currency.DOP);
        var nextInstallments = ledger.Plans.Where(p => p.Next is { } n && n.Cutoff == st.NextCycle.Cutoff).Sum(p => p.Next!.Payment);
        LineNote = ledger.Line.Available < 0
            ? "⚠ Las compras en cuotas superan el límite de la línea."
            : nextInstallments > 0 ? $"En el corte del {Money.ShortDate(st.NextCycle.Cutoff)} se facturan {Money.Format(nextInstallments, Currency.DOP)} en cuotas." : string.Empty;
        Plans.Clear();
        foreach (var p in ledger.Plans)
            Plans.Add(new InstallmentPlanRow(p));

        // Puntos
        HasRewards = card.HasRewards;
        _rewards = ledger.Rewards;
        RewardsTitle = card.RewardsName;
        RewardsBalance = $"{ledger.Rewards.Balance:N0}"
            + (card.RewardsValueDop > 0 ? $"  ≈ {Money.Format(ledger.Rewards.Balance * card.RewardsValueDop, Currency.DOP)}" : "");
        var since = card.RewardsBalanceDate is { } d ? $" al {Money.ShortDate(d)}" : "";
        RewardsDetail = $"Saldo{since}: {ledger.Rewards.Opening:N0} · generados: +{ledger.Rewards.Earned:N0}"
            + (ledger.Rewards.Redeemed > 0 ? $" · canjeados: −{ledger.Rewards.Redeemed:N0}" : "")
            + $"\nRegla: {Rule(card)}";

        Transactions.Clear();
        foreach (var t in txs)
        {
            var pts = card.HasRewards && (card.RewardsBalanceDate is null || t.Date.Date > card.RewardsBalanceDate.Value.Date)
                ? RewardsCalculator.PointsFor(card, t) : 0;
            Transactions.Add(new TransactionRow { Transaction = t, PointsText = pts > 0 ? $"+{pts:N0} {card.RewardsName.ToLowerInvariant()}" : string.Empty });
        }
    }

    private static string Rule(CreditCard c)
    {
        var unit = c.RewardsName.ToLowerInvariant();
        var usd = c.RewardsSpendUsd > 0 ? $"; cada {Money.Format(c.RewardsSpendUsd, Currency.USD)} = {c.RewardsPerSpend:0.##}" : "; dólares convertidos a pesos";
        return $"cada {Money.Format(c.RewardsSpendDop, Currency.DOP)} = {c.RewardsPerSpend:0.##} {unit}{usd}";
    }

    [RelayCommand]
    private async Task Redeem()
    {
        if (_card is null || _rewards is null) return;
        var text = await PromptAsync($"Canjear {_card.RewardsName.ToLowerInvariant()}",
            $"Disponibles: {_rewards.Balance:N0}. ¿Cuántos desea canjear?");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!Parse.TryDecimal(text, out var points) || points <= 0)
        {
            await AlertAsync("Indique una cantidad mayor que cero.");
            return;
        }
        if (points > _rewards.Balance && !await ConfirmAsync($"Solo tiene {_rewards.Balance:N0} disponibles. ¿Registrar el canje de todas formas?"))
            return;
        _card.RewardsRedeemed += points;
        await db.SaveAsync(_card);
        await LoadAsync();
    }

    /// <summary>
    /// Registra el nuevo límite aprobado por el banco. Solo aumenta: para reducirlo se usa Editar.
    /// En tarjetas de doble saldo pregunta primero qué límite cambia.
    /// </summary>
    [RelayCommand]
    private async Task IncreaseLimit()
    {
        if (_card is null) return;
        const string dop = "Pesos (RD$)", usd = "Dólares (US$)";
        var currency = _card.MainCurrency;
        if (_card.IsDualCurrency)
        {
            var choice = await ChooseAsync("¿Qué límite desea aumentar?", dop, usd);
            if (choice is null || choice == "Cancelar") return;
            currency = choice == usd ? Currency.USD : Currency.DOP;
        }

        var current = currency == Currency.USD ? _card.LimitUsd : _card.LimitDop;
        var message = current > 0
            ? $"Límite actual: {Money.Format(current, currency)}. Indique el nuevo límite aprobado."
            : "Indique el límite aprobado por el banco.";
        var text = await PromptAsync(current > 0 ? "Aumentar límite" : "Registrar límite", message,
            current > 0 ? current.ToString("0.##") : "");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!Parse.TryDecimal(text, out var limit) || limit <= 0)
        {
            await AlertAsync("Indique un límite mayor que cero.");
            return;
        }
        if (limit <= current)
        {
            await AlertAsync($"El nuevo límite debe ser mayor que {Money.Format(current, currency)}. Para reducirlo, use Editar.");
            return;
        }

        try
        {
            if (currency == Currency.USD) _card.LimitUsd = limit;
            else _card.LimitDop = limit;
            await db.SaveAsync(_card);
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
            return;
        }
        Toast.Show($"Límite actualizado a {Money.Format(limit, currency)}");
        await LoadAsync();
    }

    [RelayCommand]
    private Task AddInstallment() => GoToAsync($"{Routes.CardInstallmentEdit}?cardId={_id}");

    [RelayCommand]
    private Task OpenInstallment(InstallmentPlanRow? row) =>
        row is null ? Task.CompletedTask : GoToAsync($"{Routes.CardInstallmentEdit}?id={row.Id}&cardId={_id}");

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
        row is null ? Task.CompletedTask
        : row.Transaction.IsInstallment ? GoToAsync($"{Routes.CardInstallmentEdit}?id={row.Transaction.InstallmentPlanId}&cardId={_id}")
        : GoToAsync($"{Routes.TransactionEdit}?id={row.Id}&cardId={_id}");
}

public class AmortizationRowView(AmortizationRow row, Currency currency, bool showRate = false)
{
    private static readonly System.Globalization.CultureInfo Culture = System.Globalization.CultureInfo.GetCultureInfo("es-DO");
    /// <summary>Monto sin símbolo de moneda, para que las columnas quepan en el teléfono.</summary>
    private static string N(decimal amount) => amount.ToString("N2", Culture);

    public string Number => row.Number.ToString();
    /// <summary>Fecha (y tasa aplicada, si el préstamo tiene tasa variable).</summary>
    public string Date => showRate ? $"{Money.ShortDate(row.Date)} · {row.AnnualRate:0.##} %" : Money.ShortDate(row.Date);
    /// <summary>Lo que se paga en la cuota: capital + intereses + otros (seguros y comisiones).</summary>
    public string Payment => row.IsPayoff ? "Saldado" : Money.Format(row.TotalPayment, currency);
    public string Principal => N(row.Principal);
    public string Interest => N(row.Interest);
    /// <summary>Diferencia entre la cuota del banco y la de capital e intereses (seguros, comisiones).</summary>
    public string Others => row.Charges > 0 ? N(row.Charges) : "—";
    public string Balance => N(row.Balance);
    public bool HasDetail => !row.IsPayoff;
    public bool IsPaid => row.IsPaid;
    public double Opacity => row.IsPaid ? 0.5 : 1.0;
    /// <summary>Abono a capital realizado antes de esta cuota.</summary>
    public string Extra => row.IsPayoff
        ? $"Abono a capital {Money.Format(row.ExtraPrincipal, currency)}: saldó el préstamo"
        : $"Antes de esta cuota: abono a capital {Money.Format(row.ExtraPrincipal, currency)}";
    public bool HasExtra => row.ExtraPrincipal > 0;
}

/// <summary>Abono a capital realizado (en el detalle del préstamo).</summary>
public class LoanPrepaymentRow(LoanPrepayment p, Currency currency, string account)
{
    public LoanPrepayment Prepayment { get; } = p;
    public string Title => $"{Money.Format(Prepayment.Amount, currency)} · {Money.ShortDate(Prepayment.Date)}";
    public string Detail => string.Join(" · ", new[]
    {
        Prepayment.Strategy == ExtraPaymentStrategy.ReduceTerm ? "Reduce plazo" : "Reduce cuota",
        $"antes de la cuota {Prepayment.BeforeInstallment}",
        $"desde {account}",
        string.IsNullOrWhiteSpace(Prepayment.Notes) ? null : Prepayment.Notes
    }.Where(x => x is not null));
}

public partial class LoanDetailViewModel(Database db, PlanningService planning) : BaseViewModel, IQueryAttributable
{
    private int _id;
    private Loan? _loan;

    public ObservableCollection<AmortizationRowView> Schedule { get; } = [];
    public ObservableCollection<LoanPrepaymentRow> Prepayments { get; } = [];

    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial string Payment { get; set; } = string.Empty;
    [ObservableProperty] public partial string Balance { get; set; } = string.Empty;
    [ObservableProperty] public partial string NextPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string Totals { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaidFrom { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaidNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPrepayments { get; set; }
    [ObservableProperty] public partial bool CanPrepay { get; set; }
    [ObservableProperty] public partial bool HasCharges { get; set; }
    [ObservableProperty] public partial string FinancialPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string Charges { get; set; } = string.Empty;
    [ObservableProperty] public partial string ChargesNote { get; set; } = string.Empty;
    [ObservableProperty] public partial string TableNote { get; set; } = string.Empty;
    /// <summary>Saldo + intereses acumulados a hoy (lo que muestra el banco como "monto pendiente").</summary>
    [ObservableProperty] public partial string PayoffToday { get; set; } = string.Empty;
    [ObservableProperty] public partial string PayoffNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPayoff { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id =query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var loan = _loan = await db.GetAsync<Loan>(_id);
        if (loan is null) return;
        var bank = loan.BankId == 0 ? null : await db.GetAsync<Bank>(loan.BankId);
        var schedule = await planning.GetLoanScheduleAsync(loan);
        var c = loan.Currency;

        Title = loan.Name;
        var freq = loan.Frequency == LoanFrequency.SemiMonthly ? $"quincenal (días {loan.PaymentDay} y {loan.SecondPaymentDay})" : $"mensual (día {loan.PaymentDay})";
        Summary = $"{Options.LoanTypeName(loan.LoanType)} · {bank?.Name ?? "Sin banco"} · {Money.Format(loan.Principal, c)} al {LoanCalculator.RateSummary(loan)} anual · {loan.TermMonths} meses · pago {freq}";
        // Con tasa variable la cuota cambia: mostrar la de la próxima cuota pendiente.
        Payment = Money.Format(LoanCalculator.CurrentTotalPayment(schedule, loan), c);
        var charges = LoanCalculator.ChargesPerPayment(loan);
        HasCharges = charges > 0;
        FinancialPayment = Money.Format(LoanCalculator.CurrentPayment(schedule, loan), c);
        Charges = Money.Format(charges, c);
        ChargesNote = HasCharges
            ? $"La cuota del banco ({Money.Format(loan.BankPayment, c)}) incluye {Money.Format(charges, c)} de otros cargos (seguros, comisiones) "
              + $"prorrateados en cada cuota: no reducen la deuda. Al préstamo van {Money.Format(LoanCalculator.Payment(loan), c)} de capital e intereses."
            : string.Empty;
        var showRate = LoanCalculator.HasVariableRate(loan);
        var balance = LoanCalculator.CurrentBalance(schedule, loan);
        Balance = Money.Format(balance, c);
        var next = schedule.FirstOrDefault(r => !r.IsPaid);
        var (accrued, days, from) = LoanCalculator.AccruedInterest(loan, schedule, DateTime.Today);
        HasPayoff = balance > 0;
        PayoffToday = Money.Format(balance + accrued, c);
        var daily = Math.Round(balance * (next?.AnnualRate ?? loan.AnnualRate) / 100m / 360m, 2);
        PayoffNote = !HasPayoff ? string.Empty
            : $"Monto para saldar hoy = saldo {Money.Format(balance, c)} + intereses de {days} día{(days == 1 ? "" : "s")} desde el {Money.Date(from)} "
              + $"({Money.Format(accrued, c)}). Sube unos {Money.Format(daily, c)} por día hasta la próxima cuota, que paga esos intereses completos."
              + (next is not null && next.Date.Date < DateTime.Today ? " ⚠ Hay una cuota vencida: el banco puede cobrar además un cargo por mora." : string.Empty)
              + (loan.InterestMethod == LoanInterestMethod.ActualDays360 ? string.Empty : " (Estimado: el préstamo no usa días reales / 360.)");
        NextPayment = next is null ? "Préstamo saldado" : $"{Money.Date(next.Date)} (cuota {next.Number} de {schedule.Count})";
        CanPrepay = next is not null && balance > 0;
        var account = await db.GetAsync<SavingsAccount>(loan.AccountId);
        PaidFrom = account is null ? "Sin cuenta de pago asignada" : $"Se paga desde: {account.Name}";
        PaidNote = "Las cuotas se confirman desde Inicio › Por confirmar. " + (loan.PaidInstallments is { } k and > 0
            ? $"Las cuotas 1 a {k} se registraron como pagadas al crear el préstamo."
            : loan.PaidInstallments is 0 ? "Se registró sin cuotas pagadas."
            : "Las cuotas anteriores al último mes se consideran pagadas.");
        var totalInterest = schedule.Sum(r => r.Interest);
        var totalExtra = schedule.Sum(r => r.ExtraPrincipal);
        var totalCharges = schedule.Sum(r => r.Charges);
        Totals = $"Total intereses: {Money.Format(totalInterest, c)}"
                 + (totalCharges > 0 ? $" · Seguros y cargos: {Money.Format(totalCharges, c)}" : string.Empty)
                 + $" · Total a pagar: {Money.Format(schedule.Sum(r => r.TotalPayment) + totalExtra, c)}"
                 + (totalExtra > 0 ? $" (incluye {Money.Format(totalExtra, c)} en abonos)" : string.Empty);

        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id, a => a.Name);
        Prepayments.Clear();
        foreach (var p in (await db.GetLoanPrepaymentsAsync(loan.Id)).OrderByDescending(p => p.Date).ThenByDescending(p => p.Id))
            Prepayments.Add(new LoanPrepaymentRow(p, c, accounts.GetValueOrDefault(p.AccountId, "cuenta eliminada")));
        HasPrepayments = Prepayments.Count > 0;

        TableNote = $"Montos en {Money.Symbol(c)}. Cuota = capital + interés" + (HasCharges ? " + otros (seguros, comisiones)" : string.Empty) + "; saldo después de pagar la cuota.";
        Schedule.Clear();
        foreach (var r in schedule)
            Schedule.Add(new AmortizationRowView(r, c, showRate));
    }

    [RelayCommand]
    private Task Edit() => GoToAsync($"{Routes.LoanEdit}?id={_id}");

    [RelayCommand]
    private Task Simulate() => GoToAsync($"{Routes.LoanSimulator}?id={_id}");

    [RelayCommand]
    private Task Prepay() => GoToAsync($"{Routes.LoanPrepayment}?loanId={_id}");

    [RelayCommand]
    private async Task UndoPrepayment(LoanPrepaymentRow? row)
    {
        if (row is null || _loan is null) return;
        var ok = await ConfirmAsync(
            $"¿Anular el abono de {row.Title}? Se elimina el gasto de la cuenta (el dinero vuelve a su saldo) "
            + "y la tabla de amortización vuelve a calcularse sin este abono.",
            "Anular abono", "Anular", "Cancelar");
        if (!ok) return;
        try
        {
            await db.DeleteLoanPrepaymentAsync(row.Prepayment);
            Toast.Show("Abono anulado");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
    }
}
