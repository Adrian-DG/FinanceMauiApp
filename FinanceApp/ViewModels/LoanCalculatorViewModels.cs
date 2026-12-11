using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Tramo de tasa editable.</summary>
public partial class LoanTierRow : ObservableObject
{
    [ObservableProperty] public partial string FromMonth { get; set; } = "1";
    [ObservableProperty] public partial string ToMonth { get; set; } = string.Empty;
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string Label { get; set; } = string.Empty;
}

/// <summary>Seguro o cargo editable.</summary>
public partial class LoanChargeRow : ObservableObject
{
    public static IReadOnlyList<PickerOption> KindOptions { get; } =
    [
        new((int)LoanChargeKind.LifeInsurance, "Seguro de vida"),
        new((int)LoanChargeKind.VehicleInsurance, "Seguro vehicular"),
        new((int)LoanChargeKind.PropertyInsurance, "Seguro de incendio / propiedad"),
        new((int)LoanChargeKind.UnemploymentInsurance, "Seguro de desempleo"),
        new((int)LoanChargeKind.Fee, "Cargo fijo")
    ];
    public static IReadOnlyList<PickerOption> MethodOptions { get; } =
    [
        new((int)LoanChargeMethod.FixedAmount, "Monto fijo mensual"),
        new((int)LoanChargeMethod.PercentInitialPrincipal, "% mensual sobre el monto inicial"),
        new((int)LoanChargeMethod.PercentCurrentBalance, "% mensual sobre el saldo"),
        new((int)LoanChargeMethod.AnnualInsuranceMonthlySplit, "Prima anual")
    ];
    public static IReadOnlyList<PickerOption> BillingOptions { get; } =
    [
        new((int)LoanChargeBilling.InPayment, "Prorrateada en la cuota"),
        new((int)LoanChargeBilling.Premium, "Prima aparte (anual o fraccionada)"),
        new((int)LoanChargeBilling.Financed, "Financiada en el capital (1er año)")
    ];
    public static IReadOnlyList<PickerOption> PremiumsOptions { get; } =
    [
        new(1, "1 pago al año"), new(2, "2 pagos al año"), new(4, "4 pagos al año"), new(12, "12 pagos al año")
    ];

    public IReadOnlyList<PickerOption> Kinds => KindOptions;
    public IReadOnlyList<PickerOption> Methods => MethodOptions;
    public IReadOnlyList<PickerOption> Billings => BillingOptions;
    public IReadOnlyList<PickerOption> Premiums => PremiumsOptions;

    [ObservableProperty] public partial PickerOption? Kind { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnnual), nameof(AmountLabel), nameof(ShowRate), nameof(RateLabel))]
    public partial PickerOption? Method { get; set; }
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial string Rate { get; set; } = string.Empty;
    [ObservableProperty] public partial string InsuredValue { get; set; } = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPremium))]
    public partial PickerOption? Billing { get; set; }
    [ObservableProperty] public partial PickerOption? PremiumsPerYear { get; set; }

    private LoanChargeMethod MethodValue => (LoanChargeMethod)(Method?.Value ?? 0);
    public bool IsAnnual => MethodValue == LoanChargeMethod.AnnualInsuranceMonthlySplit;
    public bool IsPremium => IsAnnual && (LoanChargeBilling)(Billing?.Value ?? 0) == LoanChargeBilling.Premium;
    public bool ShowRate => MethodValue != LoanChargeMethod.FixedAmount;
    public string AmountLabel => IsAnnual ? "Prima anual (opcional)" : MethodValue == LoanChargeMethod.FixedAmount ? "Monto mensual" : string.Empty;
    public bool ShowAmount => !string.IsNullOrEmpty(AmountLabel);
    public string RateLabel => IsAnnual ? "% anual del valor asegurado" : "% mensual";

    partial void OnMethodChanged(PickerOption? value) => OnPropertyChanged(nameof(ShowAmount));

    public static LoanChargeRow From(LoanCharge c) => new()
    {
        Kind = Options.Find(KindOptions, (int)c.Kind),
        Method = Options.Find(MethodOptions, (int)c.Method),
        Amount = c.Amount > 0 ? Parse.Text(c.Amount) : string.Empty,
        Rate = c.Rate > 0 ? LoanCalculatorViewModel.RateText(c.Rate) : string.Empty,
        InsuredValue = c.InsuredValue is { } v ? Parse.Text(v) : string.Empty,
        Billing = Options.Find(BillingOptions, (int)c.Billing),
        PremiumsPerYear = Options.Find(PremiumsOptions, c.PremiumsPerYear)
    };

    public LoanCharge ToCharge() => new()
    {
        Name = Kind?.Name ?? string.Empty,
        Kind = (LoanChargeKind)(Kind?.Value ?? 0),
        Method = MethodValue,
        Amount = Parse.Decimal(Amount),
        Rate = Parse.Decimal(Rate),
        InsuredValue = Parse.TryDecimal(InsuredValue, out var v) && v > 0 ? v : null,
        Billing = (LoanChargeBilling)(Billing?.Value ?? 0),
        PremiumsPerYear = PremiumsPerYear?.Value ?? 1
    };
}

/// <summary>Abono extraordinario agregado.</summary>
public class LoanExtraRow(LoanExtraPayment extra, string text)
{
    public LoanExtraPayment Extra { get; } = extra;
    public string Text { get; } = text;
}

/// <summary>Fila del cronograma para mostrar.</summary>
public class LoanEngineRowView(LoanScheduleRow row, Currency c)
{
    public string Month => row.Date is { } d ? $"Mes {row.Month} · {Money.ShortDate(d)}" : $"Mes {row.Month}";
    public string Total => Money.Format(row.TotalPayment, c);
    public string Detail => $"Capital {Money.Format(row.PrincipalPaid, c)}  ·  Interés {Money.Format(row.InterestPaid, c)}  ·  Tasa {row.AnnualRate:0.##} %";
    public string Charges => string.Join("  ·  ", new[]
    {
        row.LifeInsurancePaid > 0 ? $"Vida {Money.Format(row.LifeInsurancePaid, c)}" : null,
        row.OtherInsurancePaid > 0 ? $"Otros seguros {Money.Format(row.OtherInsurancePaid, c)}" : null,
        row.OtherChargesPaid > 0 ? $"Cargos {Money.Format(row.OtherChargesPaid, c)}" : null
    }.Where(x => x is not null));
    public bool HasCharges => !string.IsNullOrEmpty(Charges);
    public string Extra => $"+ Abono a capital {Money.Format(row.ExtraPrincipalPaid, c)}";
    public bool HasExtra => row.ExtraPrincipalPaid > 0;
    public string Balance => $"Saldo {Money.Format(row.ClosingBalance, c)}";
}

/// <summary>
/// Calculadora de préstamos (consumo, vehicular, hipotecario) sobre <see cref="LoanEngine"/>: tramos de tasa,
/// convención de días, seguros, abonos extraordinarios y conciliación con la cuota del banco.
/// No guarda nada; opcionalmente toma los datos de un préstamo registrado.
/// </summary>
public partial class LoanCalculatorViewModel(Database db) : BaseViewModel
{
    private bool _loaded;

    public ObservableCollection<ChipOption> LoanTypes { get; } =
    [
        new((int)LoanType.Consumer, "Consumo"),
        new((int)LoanType.Auto, "Vehicular"),
        new((int)LoanType.Mortgage, "Hipotecario")
    ];
    public ObservableCollection<ChipOption> Modes { get; } =
    [
        new((int)ExtraPaymentMode.ReduceTerm, "Reducir plazo"),
        new((int)ExtraPaymentMode.ReducePayment, "Reducir cuota")
    ];
    public IReadOnlyList<PickerOption> Conventions { get; } =
    [
        new((int)DayCountConvention.Days365Over360, "365/360 (estándar bancario RD)"),
        new((int)DayCountConvention.Thirty360, "30/360"),
        new((int)DayCountConvention.Actual365, "Actual/365")
    ];
    public IReadOnlyList<PickerOption> Timings { get; } =
    [
        new((int)ReducePaymentTiming.NextMonth, "El mes siguiente a cada abono"),
        new((int)ReducePaymentTiming.NextRatePeriod, "Al iniciar el siguiente tramo de tasa")
    ];
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;

    public ObservableCollection<Loan> SavedLoans { get; } = [];
    public ObservableCollection<LoanTierRow> Tiers { get; } = [];
    public ObservableCollection<LoanChargeRow> Charges { get; } = [];
    public ObservableCollection<LoanExtraRow> Extras { get; } = [];
    public ObservableCollection<LoanEngineRowView> Rows { get; } = [];

    [ObservableProperty] public partial LoanType LoanType { get; set; }
    [ObservableProperty] public partial string TypeHint { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasSavedLoans { get; set; }
    [ObservableProperty] public partial Loan? SavedLoan { get; set; }
    [ObservableProperty] public partial PickerOption? Currency { get; set; }
    [ObservableProperty] public partial string Principal { get; set; } = string.Empty;
    [ObservableProperty] public partial string FinancedFees { get; set; } = string.Empty;
    [ObservableProperty] public partial string TermMonths { get; set; } = string.Empty;
    [ObservableProperty] public partial string InsuredValue { get; set; } = string.Empty;
    [ObservableProperty] public partial bool UseStartDate { get; set; }
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial PickerOption? Convention { get; set; }
    [ObservableProperty] public partial string ActualBankPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial bool RoundEachPeriod { get; set; }
    /// <summary>Cuota resuelta por fechas, como la calcula el banco con intereses por días reales.</summary>
    [ObservableProperty] public partial bool SolvePaymentByDates { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReducePayment))]
    public partial ExtraPaymentMode Mode { get; set; }
    [ObservableProperty] public partial PickerOption? Timing { get; set; }
    [ObservableProperty] public partial string ExtraAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial string ExtraFrom { get; set; } = "1";
    [ObservableProperty] public partial string ExtraTo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasExtras { get; set; }

    [ObservableProperty] public partial bool HasResult { get; set; }
    [ObservableProperty] public partial string Verdict { get; set; } = string.Empty;
    [ObservableProperty] public partial string Capital { get; set; } = string.Empty;
    [ObservableProperty] public partial string BasePayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string FirstCharges { get; set; } = string.Empty;
    [ObservableProperty] public partial string FirstPayment { get; set; } = string.Empty;
    [ObservableProperty] public partial string RatePeriods { get; set; } = string.Empty;
    [ObservableProperty] public partial string Payoff { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalInterest { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalCharges { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalPaid { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasSavings { get; set; }
    [ObservableProperty] public partial string Savings { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasReconciliation { get; set; }
    [ObservableProperty] public partial string Reconciliation { get; set; } = string.Empty;

    public bool IsReducePayment => Mode == ExtraPaymentMode.ReducePayment;
    public bool UsesInsuredValue => LoanType != LoanType.Consumer;
    private Currency Cur => (Currency)(Currency?.Value ?? 0);

    /// <summary>Tasa como texto sin perder decimales (ej. 0.01575).</summary>
    public static string RateText(decimal rate) => rate.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    public override async Task LoadAsync()
    {
        Title = "Calculadora de préstamos";
        SavedLoans.Clear();
        foreach (var l in (await db.GetAllAsync<Loan>()).OrderBy(l => l.Name))
            SavedLoans.Add(l);
        HasSavedLoans = SavedLoans.Count > 0;
        if (_loaded) return;
        _loaded = true;
        Currency = Options.Currencies[0];
        Convention = Conventions[0];
        Timing = Timings[0];
        SelectChips();
        ApplyTypeDefaults(LoanType.Consumer);
    }

    // ------------------------------------------------------------ Tipo y valores por defecto

    [RelayCommand]
    private void SelectLoanType(ChipOption? chip)
    {
        if (chip is null) return;
        ApplyTypeDefaults((LoanType)chip.Value);
    }

    private void ApplyTypeDefaults(LoanType type)
    {
        LoanType = type;
        SelectChips();
        OnPropertyChanged(nameof(UsesInsuredValue));
        var profile = LoanTypeDefaults.Profile(type);
        var principal = Parse.Decimal(Principal);
        var rate = Tiers.Count > 0 ? Tiers[0].AnnualRate : string.Empty;
        var input = LoanTypeDefaults.CreateInput(type, principal > 0 ? principal : 1, Parse.Decimal(rate),
            insuredValue: Parse.TryDecimal(InsuredValue, out var iv) && iv > 0 ? iv : null);

        TermMonths = profile.DefaultTermMonths.ToString();
        Convention = Options.Find(Conventions, (int)profile.DefaultConvention);
        SetTiers(input.RateSchedule.Select(t => (t.FromMonth, t.ToMonth, rate)));
        Charges.Clear();
        foreach (var c in input.Charges)
        {
            var row = LoanChargeRow.From(c);
            row.InsuredValue = string.Empty; // se toma del valor asegurado general o del monto
            Charges.Add(row);
        }
        TypeHint = type switch
        {
            LoanType.Auto => $"Plazo típico de {profile.MinTermMonths} a {profile.MaxTermMonths} meses. Incluye seguro vehicular (prorrateado, como prima o financiado) y seguro de vida.",
            LoanType.Mortgage => $"Plazo típico de {profile.MinTermMonths} a {profile.MaxTermMonths} meses, con {profile.FixedRateMonths} meses de tasa fija y luego variable (edite la tasa estimada). Seguro de vida sobre saldo e incendio.",
            _ => $"Plazo típico de {profile.MinTermMonths} a {profile.MaxTermMonths} meses. Incluye seguro de vida de deudor en la cuota."
        };
        ClearResult();
    }

    private void SelectChips()
    {
        foreach (var c in LoanTypes) c.IsSelected = c.Value == (int)LoanType;
        foreach (var c in Modes) c.IsSelected = c.Value == (int)Mode;
    }

    private void SetTiers(IEnumerable<(int From, int To, string Rate)> tiers)
    {
        Tiers.Clear();
        foreach (var (from, to, rate) in tiers)
            Tiers.Add(new LoanTierRow { FromMonth = from.ToString(), ToMonth = to.ToString(), AnnualRate = rate });
        RenumberTiers();
    }

    private void RenumberTiers()
    {
        for (var i = 0; i < Tiers.Count; i++)
            Tiers[i].Label = Tiers.Count == 1 ? "Tasa" : i == 0 ? "Tramo 1 (fijo)" : $"Tramo {i + 1} (variable estimada)";
    }

    partial void OnSavedLoanChanged(Loan? value)
    {
        if (value is null) return;
        Principal = Parse.Text(value.Principal);
        TermMonths = value.TermMonths.ToString();
        Currency = Options.Find(Options.Currencies, (int)value.Currency);
        UseStartDate = true;
        StartDate = value.StartDate;
        var byDays = value.InterestMethod == LoanInterestMethod.ActualDays360;
        Convention = Options.Find(Conventions, (int)(byDays ? DayCountConvention.Days365Over360 : DayCountConvention.Thirty360));
        SolvePaymentByDates = byDays;
        RoundEachPeriod = true;
        var changes = LoanCalculator.RateChanges(value);
        var starts = changes.Select(c => (c.FromMonth, c.AnnualRate)).Prepend((1, value.AnnualRate)).ToList();
        SetTiers(starts.Select((s, i) => (s.Item1, i + 1 < starts.Count ? starts[i + 1].Item1 - 1 : value.TermMonths, RateText(s.Item2))));
        ClearResult();
    }

    [RelayCommand]
    private void AddTier()
    {
        var term = Parse.Int(TermMonths, 1);
        var last = Tiers.LastOrDefault();
        var lastTo = last is null ? 0 : Parse.Int(last.ToMonth, term);
        if (last is not null && lastTo >= term)
        {
            // Partir el último tramo por la mitad.
            var from = Parse.Int(last.FromMonth, 1);
            lastTo = Math.Max(from, from + (term - from) / 2);
            last.ToMonth = lastTo.ToString();
        }
        Tiers.Add(new LoanTierRow { FromMonth = (lastTo + 1).ToString(), ToMonth = term.ToString(), AnnualRate = last?.AnnualRate ?? string.Empty });
        RenumberTiers();
    }

    [RelayCommand]
    private void RemoveTier(LoanTierRow? row)
    {
        if (row is null || Tiers.Count <= 1) return;
        var i = Tiers.IndexOf(row);
        Tiers.Remove(row);
        // El tramo anterior cubre los meses del eliminado.
        if (i > 0 && i - 1 < Tiers.Count) Tiers[i - 1].ToMonth = row.ToMonth;
        else if (i == 0) Tiers[0].FromMonth = "1";
        RenumberTiers();
    }

    [RelayCommand]
    private void AddCharge() => Charges.Add(LoanChargeRow.From(new LoanCharge
    {
        Kind = LoanChargeKind.Fee, Method = LoanChargeMethod.FixedAmount
    }));

    [RelayCommand]
    private void RemoveCharge(LoanChargeRow? row)
    {
        if (row is not null) Charges.Remove(row);
    }

    // ------------------------------------------------------------ Abonos

    [RelayCommand]
    private async Task SelectMode(ChipOption? chip)
    {
        if (chip is null) return;
        Mode = (ExtraPaymentMode)chip.Value;
        SelectChips();
        if (HasResult) await Calculate();
    }

    [RelayCommand]
    private async Task AddExtra()
    {
        if (!Parse.TryDecimal(ExtraAmount, out var amount) || amount <= 0)
        {
            await AlertAsync("Indique el monto del abono.");
            return;
        }
        var term = Parse.Int(TermMonths, 0);
        var from = Parse.Int(ExtraFrom, 0);
        int? to = string.IsNullOrWhiteSpace(ExtraTo) ? null : Parse.Int(ExtraTo, 0);
        if (from < 1 || (term > 0 && from > term) || to < from || (term > 0 && to > term))
        {
            await AlertAsync($"Los meses del abono deben estar entre 1 y {(term > 0 ? term : "el plazo")}, y \"hasta\" no puede ser menor que \"desde\".");
            return;
        }
        var text = to is { } t && t != from
            ? $"{Money.Format(amount, Cur)} cada mes, del mes {from} al {t}"
            : $"{Money.Format(amount, Cur)} en el mes {from}";
        Extras.Add(new LoanExtraRow(new LoanExtraPayment(amount, from, to), text));
        HasExtras = true;
        ExtraAmount = string.Empty;
        if (HasResult) await Calculate();
    }

    [RelayCommand]
    private async Task RemoveExtra(LoanExtraRow? row)
    {
        if (row is null) return;
        Extras.Remove(row);
        HasExtras = Extras.Count > 0;
        if (HasResult) await Calculate();
    }

    // ------------------------------------------------------------ Cálculo

    private LoanEngineInput BuildInput()
    {
        var principal = Parse.Decimal(Principal);
        decimal? insured = Parse.TryDecimal(InsuredValue, out var iv) && iv > 0 ? iv : null;
        var charges = Charges.Select(r => r.ToCharge()).ToList();
        foreach (var c in charges.Where(c => c.Method == LoanChargeMethod.AnnualInsuranceMonthlySplit && c.InsuredValue is null && c.Amount <= 0))
            c.InsuredValue = insured ?? principal;

        return new LoanEngineInput
        {
            LoanType = LoanType,
            Principal = principal,
            FinancedFees = Parse.Decimal(FinancedFees),
            TermMonths = Parse.Int(TermMonths, 0),
            StartDate = UseStartDate ? StartDate.Date : null,
            DayCountConvention = (DayCountConvention)(Convention?.Value ?? 0),
            RateSchedule = Tiers.Select(t => new LoanRateTier(Parse.Int(t.FromMonth, 0), Parse.Int(t.ToMonth, 0), Parse.Decimal(t.AnnualRate))).ToList(),
            Charges = charges,
            ExtraPayments = Extras.Select(e => e.Extra).ToList(),
            ExtraPaymentMode = Mode,
            ReducePaymentTiming = (ReducePaymentTiming)(Timing?.Value ?? 0),
            ActualBankPayment = Parse.TryDecimal(ActualBankPayment, out var bank) && bank > 0 ? bank : null,
            RoundEachPeriod = RoundEachPeriod,
            SolvePaymentByDates = UseStartDate && SolvePaymentByDates
        };
    }

    [RelayCommand]
    private async Task Calculate()
    {
        var input = BuildInput();
        var errors = input.Validate();
        if (Tiers.Any(t => string.IsNullOrWhiteSpace(t.AnnualRate))) errors.Insert(0, "Indique la tasa de cada tramo.");
        if (errors.Count > 0)
        {
            ClearResult();
            await AlertAsync(string.Join("\n", errors.Distinct()));
            return;
        }
        try
        {
            Show(LoanEngine.Calculate(input));
        }
        catch (Exception ex)
        {
            ClearResult();
            await ErrorAsync(ex);
        }
    }

    private void ClearResult()
    {
        HasResult = false;
        Rows.Clear();
    }

    private void Show(LoanEngineResult r)
    {
        var c = Cur;
        var first = r.Rows[0];
        Capital = Money.Format(r.InitialCapital, c);
        BasePayment = Money.Format(first.BasePayment, c);
        FirstCharges = Money.Format(first.ChargesPaid, c);
        FirstPayment = Money.Format(first.ScheduledPayment, c);
        RatePeriods = string.Join("\n", r.Rows
            .GroupBy(x => (x.AnnualRate, Tier: LoanEngine.TierAt(r.Input.RateSchedule, x.Month)))
            .Select(g => $"Meses {g.First().Month}–{g.Last().Month} al {g.Key.AnnualRate:0.##} %: cuota {Money.Format(g.First().BasePayment, c)}"));
        Payoff = $"Mes {r.PayoffMonth}" + (r.PayoffDate is { } d ? $" ({Money.ShortDate(d)})" : string.Empty);
        TotalInterest = Money.Format(r.TotalInterest, c);
        TotalCharges = Money.Format(r.TotalCharges, c);
        TotalPaid = Money.Format(r.TotalPaid, c);

        HasSavings = r.TotalExtraPrincipal > 0;
        Savings = $"Abonos a capital: {Money.Format(r.TotalExtraPrincipal, c)}\n"
                + $"Intereses ahorrados: {Money.Format(r.InterestSaved, c)}\n"
                + $"Seguros y cargos ahorrados: {Money.Format(r.ChargesSaved, c)}\n"
                + $"Meses menos: {r.MonthsSaved}";
        Verdict = HasSavings && r.TotalSaved > 0
            ? $"Ahorra {Money.Format(r.TotalSaved, c)}" + (r.MonthsSaved > 0 ? $" y termina {r.MonthsSaved} meses antes (mes {r.PayoffMonth})." : ".")
            : $"Cuota de {Money.Format(first.ScheduledPayment, c)} con seguros; paga {Money.Format(r.TotalInterest, c)} de intereses en {r.PayoffMonth} meses.";

        HasReconciliation = r.Reconciliation is not null;
        if (r.Reconciliation is { } rec)
        {
            var implied = rec.ImpliedChargesByConvention;
            Reconciliation =
                $"Cuota del banco: {Money.Format(rec.ActualBankPayment, c)}\n"
                + $"Cuota financiera pura (30/360): {Money.Format(rec.PurePayment, c)}\n"
                + $"Efecto de la convención de días: {Money.Format(rec.DayCountEffect, c)}\n"
                + $"Efecto de gastos financiados: {Money.Format(rec.FinancedFeesEffect, c)}\n"
                + $"Seguro de vida: {Money.Format(rec.LifeInsurance, c)}\n"
                + $"Otros seguros y cargos: {Money.Format(rec.OtherInsurance + rec.OtherCharges, c)}\n"
                + $"Cuota calculada: {Money.Format(rec.ModeledTotalPayment, c)}\n"
                + (rec.IsExplained
                    ? "✔ La cuota del banco queda explicada."
                    : $"Diferencia sin explicar: {Money.Format(rec.Unexplained, c)}\n"
                      + $"Cargo mensual que la explicaría: {Money.Format(implied[DayCountConvention.Thirty360], c)} en 30/360, "
                      + $"{Money.Format(implied[DayCountConvention.Days365Over360], c)} en 365/360.");
        }

        Rows.Clear();
        foreach (var row in r.Rows) Rows.Add(new LoanEngineRowView(row, c));
        HasResult = true;
    }
}
