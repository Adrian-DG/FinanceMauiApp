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
        _ => "Gasto"
    };

    private string Every => C.Frequency == Frequency.SemiMonthly ? "quincenal" : "mensual";

    public string Title => string.IsNullOrWhiteSpace(C.Name) ? KindName(C.Kind) : $"{C.Name.Trim()} · {KindName(C.Kind)}";

    public string Amount => C.IsOnce ? F(Summary.PaymentAmount) : $"≈ {F(Summary.MonthlyEquivalent)}/mes";

    public string Detail
    {
        get
        {
            var s = Summary;
            if (C.IsOnce)
                return $"Una sola vez, el {Money.ShortDate(C.StartDate)}";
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
        new((int)CommitmentKind.Other, "Otro gasto")
    ];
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
    [NotifyPropertyChangedFor(nameof(IsLoan), nameof(IsOnce), nameof(ShowFrequency), nameof(ShowAmount), nameof(ShowRepeat), nameof(ShowEndDate),
        nameof(ShowCount), nameof(ShowDays), nameof(StartDateLabel), nameof(AmountLabel))]
    public partial CommitmentKind Kind { get; set; }

    [ObservableProperty] public partial Currency Currency { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDays), nameof(AmountLabel))]
    public partial Frequency Frequency { get; set; } = Frequency.Monthly;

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
    public bool ShowFrequency => !IsOnce;
    public bool ShowAmount => !IsLoan;
    /// <summary>Frecuencia y fin: no aplican a un pago único ni a un préstamo (tiene plazo).</summary>
    public bool ShowRepeat => !IsLoan && !IsOnce;
    public bool ShowEndDate => ShowRepeat && End == CommitmentEnd.UntilDate;
    public bool ShowCount => ShowRepeat && End == CommitmentEnd.Count;
    public bool ShowDays => !IsOnce && Frequency == Frequency.SemiMonthly;
    public string StartDateLabel => IsLoan ? "Fecha del desembolso" : IsOnce ? "Fecha del pago" : "Primer pago";
    public string AmountLabel => IsOnce ? "Monto" : Frequency == Frequency.SemiMonthly ? "Monto de cada quincena" : "Monto mensual";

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

    partial void OnPrincipalChanged(string value) => UpdateLoanPreview();
    partial void OnAnnualRateChanged(string value) => UpdateLoanPreview();
    partial void OnTermMonthsChanged(string value) => UpdateLoanPreview();
    partial void OnFrequencyChanged(Frequency value) => UpdateLoanPreview();
    partial void OnCurrencyChanged(Currency value) => UpdateLoanPreview();

    private void UpdateLoanPreview()
    {
        if (!Parse.TryDecimal(Principal, out var p) || p <= 0 || !int.TryParse(TermMonths, out var term) || term <= 0)
        {
            LoanPreview = string.Empty;
            return;
        }
        var rate = Parse.Decimal(AnnualRate);
        var loan = new Loan
        {
            Principal = p, AnnualRate = rate, TermMonths = term,
            Frequency = Frequency == Frequency.SemiMonthly ? LoanFrequency.SemiMonthly : LoanFrequency.Monthly
        };
        LoanPreview = $"Cuota {(Frequency == Frequency.SemiMonthly ? "quincenal" : "mensual")} estimada: {Money.Format(LoanCalculator.Payment(loan), Currency)}";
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
            return IsLoan ? "La fecha del desembolso debe ser hoy o posterior." : "La fecha del pago debe ser hoy o posterior.";

        // Mensual: el día de la fecha indicada. Quincenal: los dos días del mes.
        commitment.Day1 = StartDate.Day;
        commitment.Day2 = StartDate.Day;
        if (ShowDays)
        {
            if (!int.TryParse(Day1, out var d1) || !int.TryParse(Day2, out var d2) || d1 is < 1 or > 31 || d2 is < 1 or > 31)
                return "Indique los dos días de pago de la quincena (del 1 al 31).";
            if (d1 == d2) return "Los dos días de pago de la quincena deben ser distintos.";
            commitment.Day1 = Math.Min(d1, d2);
            commitment.Day2 = Math.Max(d1, d2);
        }

        if (IsLoan)
        {
            if (!Parse.TryDecimal(Principal, out var p) || p <= 0) return "Indique el monto del préstamo.";
            var rate = Parse.Decimal(AnnualRate);
            if (rate is < 0 or > 200) return "La tasa anual debe estar entre 0 y 200 %.";
            if (!int.TryParse(TermMonths, out var term) || term is < 1 or > 480) return "El plazo debe ser de 1 a 480 meses.";
            commitment.Principal = p;
            commitment.AnnualRate = rate;
            commitment.TermMonths = term;
            commitment.PrincipalToAccount = PrincipalToAccount;
            return null;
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
        if (r.OneTimeTotal > 0) parts.Add($"Pagos únicos: {F(r.OneTimeTotal)}");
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
