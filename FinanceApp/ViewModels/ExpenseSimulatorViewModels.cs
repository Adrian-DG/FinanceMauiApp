using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;
using FinanceApp.Views;

namespace FinanceApp.ViewModels;

/// <summary>Compromiso agregado al escenario.</summary>
public class CommitmentRow(CommitmentSummary summary)
{
    public CommitmentSummary Summary { get; } = summary;
    private SimulatedCommitment C => Summary.Commitment;
    private string F(decimal a) => Money.Format(a, C.Currency);

    public static string KindName(CommitmentKind k) => k switch
    {
        CommitmentKind.Subscription => "Suscripción",
        CommitmentKind.Loan => "Préstamo",
        CommitmentKind.Debt => "Deuda",
        CommitmentKind.OneTime => "Pago único",
        CommitmentKind.Property => "Propiedad o terreno",
        _ => "Gasto"
    };

    private string Every => C.Frequency == Frequency.SemiMonthly ? "quincenal" : "mensual";

    public string Title => string.IsNullOrWhiteSpace(C.Name) ? KindName(C.Kind) : $"{C.Name.Trim()} · {KindName(C.Kind)}";

    public string Amount =>
        C.IsOnce ? F(Summary.PaymentAmount)
        : C.IsProperty && !C.HasFinancing ? (Summary.DownPaymentInstallment > 0 ? $"≈ {F(Summary.DownPaymentInstallment)}/mes" : F(Summary.Total ?? 0))
        : $"≈ {F(Summary.MonthlyEquivalent)}/mes";

    public string Detail
    {
        get
        {
            var s = Summary;
            if (C.IsOnce)
                return $"Una sola vez, el {Money.ShortDate(C.StartDate)}";
            if (C.IsProperty)
            {
                var lines = new List<string>();
                var down = $"Valor {F(C.PropertyValue)} · inicial {C.DownPaymentPercent:0.##} % ({F(C.DownPayment)})";
                lines.Add(C.DownPaymentInstallments > 0
                    ? down + $" en {Texts.Count(C.DownPaymentInstallments, "cuota", "cuotas")} de {F(s.DownPaymentInstallment)} desde {Money.ShortDate(C.StartDate)}"
                    : down + $" el {Money.ShortDate(C.StartDate)}");
                var fin = s.PaymentsOf(PaymentPart.Financing).ToList();
                if (fin.Count > 0)
                    lines.Add($"Financiado {F(C.Financed)}: {Texts.Count(fin.Count, "cuota", "cuotas")} {Texts.Word(fin.Count, Every, Every + "es")} de {F(s.PaymentAmount)}"
                              + $" del {Money.ShortDate(fin[0].Date)} al {Money.ShortDate(fin[^1].Date)} · intereses {F(s.Interest)}");
                lines.Add((C.ClosingCosts > 0 ? $"Gastos de cierre {F(C.ClosingCosts)} · " : "") + $"costo total {F(s.Total ?? 0)}");
                return string.Join("\n", lines);
            }
            if (C.IsLoan)
                return $"Cuota {Every} de {F(s.PaymentAmount)} · {Texts.Count(s.Payments.Count, "cuota", "cuotas")}"
                       + (s.LastDate is { } l ? $" hasta {Money.ShortDate(l)}" : "")
                       + $"\nIntereses {F(s.Interest)} · total a pagar {F(s.Total ?? 0)}"
                       + (C.PrincipalToAccount ? " · el capital entra a su cuenta" : "");
            var text = $"{F(s.PaymentAmount)} {Every} desde {Money.ShortDate(s.FirstDate ?? C.StartDate)}";
            if (C.IsIndefinite) return text + $" · sin fecha de fin (≈ {F(s.MonthlyEquivalent * 12)} al año)";
            if (s.Payments.Count == 0) return text + " · no tiene pagos en el período indicado";
            return text + $" · {Texts.Count(s.Payments.Count, "pago", "pagos")} hasta {Money.ShortDate(s.LastDate!.Value)} · total {F(s.Total ?? 0)}";
        }
    }
}

/// <summary>
/// Simulador de gastos: evalúa cómo uno o varios compromisos hipotéticos (suscripción, préstamo, deuda, gasto
/// único o temporal) afectarían lo disponible cada mes, el flujo de caja y la salud financiera. No guarda nada.
/// </summary>
public partial class ExpenseSimulatorViewModel(ExpenseSimulatorService simulator) : BaseViewModel
{
    private const int MaxCommitments = 10;
    private readonly List<SimulatedCommitment> _commitments = [];
    private ExpenseSimulationResult? _result;
    private Currency _chartCurrency = Currency.DOP;

    // ------------------------------------------------------------ Formulario

    public ObservableCollection<ChipOption> Kinds { get; } =
    [
        new((int)CommitmentKind.Subscription, "Suscripción"),
        new((int)CommitmentKind.Loan, "Préstamo"),
        new((int)CommitmentKind.Debt, "Deuda"),
        new((int)CommitmentKind.OneTime, "Pago único"),
        new((int)CommitmentKind.Property, "Propiedad o terreno"),
        new((int)CommitmentKind.Other, "Otro gasto")
    ];
    /// <summary>Inicial: 0 = de una vez, 1 = en cuotas.</summary>
    public ObservableCollection<ChipOption> DownPaymentModes { get; } = [new(0, "De una vez"), new(1, "En cuotas")];
    /// <summary>Gastos de cierre: 0 = % del valor, 1 = monto.</summary>
    public ObservableCollection<ChipOption> ClosingModes { get; } = [new(0, "% del valor"), new(1, "Monto")];
    /// <summary>Plazo del financiamiento: 0 = meses, 1 = número de pagos.</summary>
    public ObservableCollection<ChipOption> TermModes { get; } = [new(0, "En meses"), new(1, "N.º de pagos")];
    public ObservableCollection<ChipOption> Currencies { get; } =
    [
        new((int)Currency.DOP, "RD$"),
        new((int)Currency.USD, "US$")
    ];
    public ObservableCollection<ChipOption> Frequencies { get; } =
    [
        new((int)Frequency.Monthly, "Mensual"),
        new((int)Frequency.SemiMonthly, "Quincenal")
    ];
    public ObservableCollection<ChipOption> Ends { get; } =
    [
        new((int)CommitmentEnd.None, "Sin fin"),
        new((int)CommitmentEnd.UntilDate, "Hasta una fecha"),
        new((int)CommitmentEnd.Count, "N.º de pagos")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoan), nameof(IsOnce), nameof(IsProperty), nameof(ShowFrequency), nameof(ShowAmount), nameof(ShowRepeat),
        nameof(ShowEndDate), nameof(ShowCount), nameof(ShowDays), nameof(ShowFinancing), nameof(StartDateLabel), nameof(AmountLabel),
        nameof(FrequencyLabel))]
    public partial CommitmentKind Kind { get; set; }

    [ObservableProperty] public partial Currency Currency { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDays), nameof(AmountLabel), nameof(TermLabel))]
    public partial Frequency Frequency { get; set; } = Frequency.Monthly;

    // ---- Propiedad o terreno
    [ObservableProperty] public partial string PropertyValue { get; set; } = string.Empty;
    [ObservableProperty] public partial string DownPaymentPercent { get; set; } = "20";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartDateLabel))]
    public partial bool DownPaymentInInstallments { get; set; }
    [ObservableProperty] public partial string DownPaymentCount { get; set; } = "12";
    [ObservableProperty] public partial bool ClosingAsAmount { get; set; }
    [ObservableProperty] public partial string ClosingCosts { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime FinancingStartDate { get; set; } = DateTime.Today.AddMonths(12);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TermLabel))]
    public partial bool TermByPayments { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEndDate), nameof(ShowCount))]
    public partial CommitmentEnd End { get; set; }

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial DateTime EndDate { get; set; } = DateTime.Today.AddMonths(6);
    [ObservableProperty] public partial string Count { get; set; } = "12";
    [ObservableProperty] public partial string Day1 { get; set; } = "15";
    [ObservableProperty] public partial string Day2 { get; set; } = "30";
    [ObservableProperty] public partial string Principal { get; set; } = string.Empty;
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string TermMonths { get; set; } = "12";
    [ObservableProperty] public partial bool PrincipalToAccount { get; set; }
    [ObservableProperty] public partial string LoanPreview { get; set; } = string.Empty;
    [ObservableProperty] public partial string FormError { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasFormError { get; set; }

    public bool IsLoan => Kind == CommitmentKind.Loan;
    public bool IsOnce => Kind == CommitmentKind.OneTime;
    public bool IsProperty => Kind == CommitmentKind.Property;
    public bool ShowFrequency => !IsOnce;
    public bool ShowAmount => !IsLoan && !IsProperty;
    /// <summary>Tasa y plazo: préstamo o financiamiento de una propiedad.</summary>
    public bool ShowFinancing => IsLoan || IsProperty;
    /// <summary>"Hasta cuándo": no aplica a un pago único, un préstamo ni una propiedad (tienen plazo).</summary>
    public bool ShowRepeat => !IsLoan && !IsOnce && !IsProperty;
    public bool ShowEndDate => ShowRepeat && End == CommitmentEnd.UntilDate;
    public bool ShowCount => ShowRepeat && End == CommitmentEnd.Count;
    public bool ShowDays => !IsOnce && Frequency == Frequency.SemiMonthly;
    public string StartDateLabel =>
        IsLoan ? "Fecha del desembolso" : IsOnce ? "Fecha del pago"
        : IsProperty ? (DownPaymentInInstallments ? "Primera cuota del inicial" : "Fecha del inicial")
        : "Primer pago";
    public string AmountLabel => IsOnce ? "Monto" : Frequency == Frequency.SemiMonthly ? "Monto de cada quincena" : "Monto mensual";
    public string FrequencyLabel => IsProperty ? "Frecuencia de las cuotas del financiamiento" : "Frecuencia de pago";
    public string TermLabel => !TermByPayments ? "Plazo (meses)" : Frequency == Frequency.SemiMonthly ? "N.º de pagos (quincenas)" : "N.º de pagos";

    // ------------------------------------------------------------ Escenario y resultado

    public ObservableCollection<CommitmentRow> Rows { get; } = [];
    public ObservableCollection<InsightView> Insights { get; } = [];
    public ObservableCollection<ChipOption> ChartCurrencies { get; } = [];
    public CashFlowChart Chart { get; } = new();

    [ObservableProperty] public partial bool HasCommitments { get; set; }
    [ObservableProperty] public partial bool HasResult { get; set; }
    [ObservableProperty] public partial string Verdict { get; set; } = string.Empty;
    [ObservableProperty] public partial string VerdictIcon { get; set; } = string.Empty;
    [ObservableProperty] public partial Color VerdictColor { get; set; } = Colors.Gray;
    [ObservableProperty] public partial string SurplusBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string SurplusAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial bool SurplusAfterNegative { get; set; }
    [ObservableProperty] public partial string RateBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string RateAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string CommittedBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string CommittedAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string EmergencyBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string EmergencyAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewPaymentsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string BasisText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasManyChartCurrencies { get; set; }
    [ObservableProperty] public partial string ChartTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string LowestBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string LowestAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string EndBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string EndAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial int ChartVersion { get; set; }

    public override Task LoadAsync()
    {
        Title = "Simulador de gastos";
        SelectChip(Kinds, (int)Kind);
        SelectChip(Currencies, (int)Currency);
        SelectChip(Frequencies, (int)Frequency);
        SelectChip(Ends, (int)End);
        SelectChip(DownPaymentModes, DownPaymentInInstallments ? 1 : 0);
        SelectChip(ClosingModes, ClosingAsAmount ? 1 : 0);
        SelectChip(TermModes, TermByPayments ? 1 : 0);
        // Al volver a la pantalla, los datos pueden haber cambiado (nuevos gastos, saldos…).
        return _commitments.Count > 0 ? SimulateAsync() : Task.CompletedTask;
    }

    private static void SelectChip(IEnumerable<ChipOption> chips, int value)
    {
        foreach (var c in chips) c.IsSelected = c.Value == value;
    }

    [RelayCommand]
    private void SelectKind(ChipOption? chip)
    {
        if (chip is null) return;
        Kind = (CommitmentKind)chip.Value;
        SelectChip(Kinds, chip.Value);
        // Valores típicos de cada tipo.
        End = Kind switch
        {
            CommitmentKind.Subscription => CommitmentEnd.None,
            CommitmentKind.Debt => CommitmentEnd.Count,
            _ => End
        };
        SelectChip(Ends, (int)End);
    }

    [RelayCommand]
    private void SelectCurrency(ChipOption? chip)
    {
        if (chip is null) return;
        Currency = (Currency)chip.Value;
        SelectChip(Currencies, chip.Value);
    }

    [RelayCommand]
    private void SelectFrequency(ChipOption? chip)
    {
        if (chip is null) return;
        Frequency = (Frequency)chip.Value;
        SelectChip(Frequencies, chip.Value);
    }

    [RelayCommand]
    private void SelectEnd(ChipOption? chip)
    {
        if (chip is null) return;
        End = (CommitmentEnd)chip.Value;
        SelectChip(Ends, chip.Value);
    }

    [RelayCommand]
    private void SelectDownPaymentMode(ChipOption? chip)
    {
        if (chip is null) return;
        DownPaymentInInstallments = chip.Value == 1;
        SelectChip(DownPaymentModes, chip.Value);
    }

    [RelayCommand]
    private void SelectClosingMode(ChipOption? chip)
    {
        if (chip is null) return;
        ClosingAsAmount = chip.Value == 1;
        SelectChip(ClosingModes, chip.Value);
    }

    [RelayCommand]
    private void SelectTermMode(ChipOption? chip)
    {
        if (chip is null) return;
        TermByPayments = chip.Value == 1;
        SelectChip(TermModes, chip.Value);
    }

    partial void OnKindChanged(CommitmentKind value) => UpdateLoanPreview();
    partial void OnPrincipalChanged(string value) => UpdateLoanPreview();
    partial void OnAnnualRateChanged(string value) => UpdateLoanPreview();
    partial void OnTermMonthsChanged(string value) => UpdateLoanPreview();
    partial void OnFrequencyChanged(Frequency value) => UpdateLoanPreview();
    partial void OnCurrencyChanged(Currency value) => UpdateLoanPreview();
    partial void OnTermByPaymentsChanged(bool value) => UpdateLoanPreview();
    partial void OnPropertyValueChanged(string value) => UpdateLoanPreview();
    partial void OnDownPaymentPercentChanged(string value) => UpdateLoanPreview();
    partial void OnDownPaymentInInstallmentsChanged(bool value) => UpdateLoanPreview();
    partial void OnDownPaymentCountChanged(string value) => UpdateLoanPreview();
    partial void OnClosingAsAmountChanged(bool value) => UpdateLoanPreview();
    partial void OnClosingCostsChanged(string value) => UpdateLoanPreview();

    /// <summary>Plazo en meses según lo indicado (meses o número de pagos).</summary>
    private int? TermInMonths() =>
        !int.TryParse(TermMonths, out var n) || n <= 0 ? null
        : TermByPayments ? ExpenseSimulatorCalculator.TermFromPayments(n, Frequency) : n;

    private decimal ClosingAmount(decimal value) =>
        ClosingAsAmount ? Parse.Decimal(ClosingCosts) : Math.Round(value * Parse.Decimal(ClosingCosts) / 100m, 2);

    /// <summary>Cálculo en vivo: cuota del préstamo, o inicial, monto financiado y cuota de una propiedad.</summary>
    private void UpdateLoanPreview()
    {
        string F(decimal a) => Money.Format(a, Currency);
        var every = Frequency == Frequency.SemiMonthly ? "quincenal" : "mensual";
        var lines = new List<string>();
        decimal financed;
        if (IsProperty)
        {
            if (!Parse.TryDecimal(PropertyValue, out var value) || value <= 0)
            {
                LoanPreview = string.Empty;
                return;
            }
            var pct = Math.Clamp(Parse.Decimal(DownPaymentPercent), 0, 100);
            var down = Math.Round(value * pct / 100m, 2);
            financed = value - down;
            var count = Parse.Int(DownPaymentCount);
            lines.Add($"Inicial: {F(down)}" + (DownPaymentInInstallments && count > 0 ? $" ({Texts.Count(count, "cuota", "cuotas")} de {F(Math.Round(down / count, 2))})" : "")
                      + $" · a financiar: {F(financed)}");
            if (ClosingAmount(value) is > 0 and var closing) lines.Add($"Gastos de cierre: {F(closing)}");
        }
        else if (IsLoan)
        {
            financed = Parse.Decimal(Principal);
        }
        else
        {
            LoanPreview = string.Empty;
            return;
        }

        if (financed > 0 && TermInMonths() is { } term)
        {
            var loan = new Loan
            {
                Principal = financed, AnnualRate = Parse.Decimal(AnnualRate), TermMonths = term,
                Frequency = Frequency == Frequency.SemiMonthly ? LoanFrequency.SemiMonthly : LoanFrequency.Monthly
            };
            lines.Add($"Cuota {every} estimada: {F(LoanCalculator.Payment(loan))} · {Texts.Count(LoanCalculator.Installments(loan), "cuota", "cuotas")}");
        }
        LoanPreview = string.Join("\n", lines);
    }

    private void SetFormError(string message)
    {
        FormError = "⚠ " + message;
        HasFormError = true;
    }

    /// <summary>Arma el compromiso con los datos del formulario o devuelve el error.</summary>
    private string? TryBuild(out SimulatedCommitment commitment)
    {
        commitment = new SimulatedCommitment
        {
            Name = Name.Trim(),
            Kind = Kind,
            Currency = Currency,
            Frequency = IsOnce ? Frequency.Once : Frequency,
            StartDate = StartDate.Date,
            End = IsLoan || IsOnce ? CommitmentEnd.None : End
        };
        if (StartDate.Date < DateTime.Today)
            return IsLoan ? "La fecha del desembolso debe ser hoy o posterior."
                : IsProperty ? "La fecha del inicial debe ser hoy o posterior."
                : "La fecha del pago debe ser hoy o posterior.";

        // Mensual: el día de la fecha indicada (en una propiedad, la del inicio del financiamiento). Quincenal: los dos días del mes.
        var anchor = IsProperty ? FinancingStartDate : StartDate;
        commitment.Day1 = anchor.Day;
        commitment.Day2 = anchor.Day;
        if (ShowDays)
        {
            if (!int.TryParse(Day1, out var d1) || !int.TryParse(Day2, out var d2) || d1 is < 1 or > 31 || d2 is < 1 or > 31)
                return "Indique los dos días de pago de la quincena (del 1 al 31).";
            if (d1 == d2) return "Los dos días de pago de la quincena deben ser distintos.";
            commitment.Day1 = Math.Min(d1, d2);
            commitment.Day2 = Math.Max(d1, d2);
        }

        // Tasa y plazo (préstamo o financiamiento de una propiedad).
        string? Financing(SimulatedCommitment target)
        {
            var rate = Parse.Decimal(AnnualRate);
            if (rate is < 0 or > 200) return "La tasa anual debe estar entre 0 y 200 %.";
            if (TermByPayments && Frequency == Frequency.SemiMonthly && Parse.Int(TermMonths) % 2 != 0)
                return "En pagos quincenales, el número de pagos debe ser par (dos por mes).";
            if (TermInMonths() is not { } term || term > 480)
                return TermByPayments ? "Indique el número de pagos (hasta 40 años)." : "El plazo debe ser de 1 a 480 meses.";
            target.AnnualRate = rate;
            target.TermMonths = term;
            return null;
        }

        if (IsLoan)
        {
            if (!Parse.TryDecimal(Principal, out var p) || p <= 0) return "Indique el monto del préstamo.";
            commitment.Principal = p;
            commitment.PrincipalToAccount = PrincipalToAccount;
            return Financing(commitment);
        }

        if (IsProperty)
        {
            if (!Parse.TryDecimal(PropertyValue, out var value) || value <= 0) return "Indique el valor de la propiedad o terreno.";
            if (!Parse.TryDecimal(DownPaymentPercent, out var pct) || pct is < 0 or > 100) return "El inicial debe ser de 0 a 100 % del valor.";
            commitment.PropertyValue = value;
            commitment.DownPaymentPercent = pct;
            if (DownPaymentInInstallments)
            {
                if (!int.TryParse(DownPaymentCount, out var n) || n is < 1 or > 120) return "Indique en cuántas cuotas mensuales paga el inicial (de 1 a 120).";
                commitment.DownPaymentInstallments = n;
            }
            if (!string.IsNullOrWhiteSpace(ClosingCosts) && (!Parse.TryDecimal(ClosingCosts, out var cc) || cc < 0 || (!ClosingAsAmount && cc > 100)))
                return ClosingAsAmount ? "El monto de los gastos de cierre no es válido." : "Los gastos de cierre deben ser de 0 a 100 % del valor.";
            commitment.ClosingCosts = ClosingAmount(value);
            if (FinancingStartDate.Date < StartDate.Date)
                return DownPaymentInInstallments
                    ? "El financiamiento debe empezar el día de la primera cuota del inicial o después."
                    : "El financiamiento debe empezar el día del inicial o después.";
            commitment.FinancingStartDate = FinancingStartDate.Date;
            return commitment.Financed > 0 ? Financing(commitment) : null;
        }

        if (!Parse.TryDecimal(Amount, out var amount) || amount <= 0) return "Indique el monto del gasto.";
        commitment.Amount = amount;
        if (commitment.End == CommitmentEnd.UntilDate)
        {
            if (EndDate.Date < StartDate.Date) return "La fecha de fin debe ser igual o posterior al primer pago.";
            commitment.EndDate = EndDate.Date;
        }
        else if (commitment.End == CommitmentEnd.Count)
        {
            if (!int.TryParse(Count, out var n) || n is < 1 or > 600) return "Indique el número de pagos (de 1 a 600).";
            commitment.Count = n;
        }
        return null;
    }

    [RelayCommand]
    private async Task AddCommitment()
    {
        HasFormError = false;
        if (_commitments.Count >= MaxCommitments)
        {
            SetFormError($"Puede simular hasta {MaxCommitments} compromisos a la vez.");
            return;
        }
        if (TryBuild(out var commitment) is { } error)
        {
            SetFormError(error);
            return;
        }
        _commitments.Add(commitment);
        Name = string.Empty;
        Amount = string.Empty;
        Principal = string.Empty;
        PropertyValue = string.Empty;
        await SimulateAsync();
        if (_result?.Commitments.LastOrDefault() is { Payments.Count: 0 })
            Toast.Show("Ese compromiso no tiene pagos en el período indicado.");
    }

    [RelayCommand]
    private async Task RemoveCommitment(CommitmentRow? row)
    {
        if (row is null) return;
        _commitments.Remove(row.Summary.Commitment);
        await SimulateAsync();
    }

    [RelayCommand]
    private async Task ClearAll()
    {
        _commitments.Clear();
        await SimulateAsync();
    }

    [RelayCommand]
    private void SelectChartCurrency(ChipOption? chip)
    {
        if (chip is null || _result is null) return;
        _chartCurrency = (Currency)chip.Value;
        ShowChart(_result);
    }

    private async Task SimulateAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            HasCommitments = _commitments.Count > 0;
            if (!HasCommitments)
            {
                _result = null;
                Rows.Clear();
                Insights.Clear();
                HasResult = false;
                return;
            }

            var r = await simulator.SimulateAsync(_commitments);
            _result = r;
            Rows.Clear();
            foreach (var s in r.Commitments) Rows.Add(new CommitmentRow(s));
            ShowResult(r);
            HasResult = true;
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowResult(ExpenseSimulationResult r)
    {
        static string F(decimal a) => Money.Format(a, Currency.DOP);
        static string Pct(decimal? p) => p is { } v ? (v * 100).ToString("0.#") + " %" : "—";
        static string Months(decimal? m) => m is { } v ? $"{v:0.#} {(Math.Round(v, 1) == 1 ? "mes" : "meses")}" : "—";

        Verdict = r.Verdict;
        VerdictColor = HealthColors.For(r.Level);
        VerdictIcon = r.Level switch { HealthLevel.Good => "✅", HealthLevel.Warning => "⚠️", _ => "🔴" };

        var b = r.Baseline;
        SurplusBefore = b.HasData ? F(r.SurplusBefore) : "—";
        SurplusAfter = b.HasData ? F(r.SurplusAfter) : "—";
        SurplusAfterNegative = b.HasData && r.SurplusAfter < 0;
        RateBefore = Pct(r.SavingsRateBefore);
        RateAfter = Pct(r.SavingsRateAfter);
        CommittedBefore = Pct(r.CommittedBefore);
        CommittedAfter = Pct(r.CommittedAfter);
        EmergencyBefore = Months(r.EmergencyMonthsBefore);
        EmergencyAfter = Months(r.EmergencyMonthsAfter);

        var parts = new List<string>();
        if (r.NewMonthly > 0)
            parts.Add($"Nuevos pagos: {F(r.NewMonthly)}/mes"
                      + (r.PeakMonth is { } m && Rows.Count(x => !x.Summary.Commitment.IsOnce) > 1
                          ? $" (en {m.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-DO"))}, el mes de mayor carga)" : ""));
        if (r.OneTimeTotal > 0) parts.Add($"Pagos de una sola vez: {F(r.OneTimeTotal)}");
        NewPaymentsText = string.Join("\n", parts);
        BasisText = b.HasData
            ? $"Ingresos {F(b.AvgIncome)}/mes y gastos {F(b.AvgExpenses)}/mes ({b.Basis})"
              + (b.DebtInstallments > 0 ? $"; cuotas de deudas personales {F(b.DebtInstallments)}/mes" : "") + "."
            : "Aún no hay ingresos ni gastos registrados para comparar.";

        Insights.Clear();
        foreach (var i in r.Insights.OrderBy(i => i.Level)) Insights.Add(new InsightView(i));

        if (r.CashFlow.All(c => c.Currency != _chartCurrency) && r.CashFlow.Count > 0)
            _chartCurrency = r.CashFlow.FirstOrDefault(c => c.Currency == r.Commitments[^1].Commitment.Currency)?.Currency ?? r.CashFlow[0].Currency;
        ShowChart(r);
    }

    private void ShowChart(ExpenseSimulationResult r)
    {
        ChartCurrencies.Clear();
        foreach (var cf in r.CashFlow)
            ChartCurrencies.Add(new ChipOption((int)cf.Currency, Money.Symbol(cf.Currency)) { IsSelected = cf.Currency == _chartCurrency });
        HasManyChartCurrencies = r.CashFlow.Count > 1;

        var series = r.CashFlow.FirstOrDefault(c => c.Currency == _chartCurrency);
        if (series is null) return;
        var c = series.Currency;
        ChartTitle = $"Saldo de sus cuentas ({Money.Symbol(c)}) en los próximos {r.HorizonDays} días";
        Chart.Points = series.After.Points;
        Chart.BaselinePoints = series.Before?.Points ?? [];
        Chart.Minimum = series.After.Minimum;
        string Low(CashFlowSeries s) => $"{Money.Format(s.Lowest.Balance, c)} el {Money.ShortDate(s.Lowest.Date)}";
        LowestBefore = series.Before is { } bs ? Low(bs) : "—";
        LowestAfter = Low(series.After);
        EndBefore = series.Before is { } be ? Money.Format(be.End.Balance, c) : "—";
        EndAfter = Money.Format(series.After.End.Balance, c);
        ChartVersion++;
    }
}
