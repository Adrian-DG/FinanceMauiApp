namespace FinanceApp.Services;

// ======================================================================
// Motor de préstamos (consumo, vehicular, hipotecario).
// Sistema francés con tramos de tasa, convenciones de días, seguros/cargos
// recurrentes, abonos extraordinarios y conciliación contra la cuota del banco.
//
// No depende de MAUI ni de la base de datos: se prueba en FinanceApp.Tests.
// Todos los importes son decimal. Por defecto se calcula a precisión completa
// (como una hoja de cálculo); con RoundEachPeriod se redondea a centavos cada mes.
// ======================================================================

public enum LoanType
{
    /// <summary>Personal o de consumo (por defecto): seguro de vida de deudor en la cuota.</summary>
    Consumer = 0,
    /// <summary>Vehicular: seguro vehicular (prorrateado, prima o financiado) y seguro de vida.</summary>
    Auto = 1,
    /// <summary>Hipotecario: plazo largo, tasa fija inicial y variable después; seguro de vida e incendio.</summary>
    Mortgage = 2
}

/// <summary>Convención de cálculo de intereses.</summary>
public enum DayCountConvention
{
    /// <summary>30/360: tasa mensual = tasa anual / 12.</summary>
    Thirty360 = 0,
    /// <summary>365/360 (estándar bancario en RD): tasa mensual = tasa anual × 365/360 / 12; con fecha de inicio, días reales / 360.</summary>
    Days365Over360 = 1,
    /// <summary>Actual/365: tasa diaria = tasa anual / 365 (con fecha de inicio); sin fechas equivale a tasa anual / 12.</summary>
    Actual365 = 2
}

/// <summary>Tramo de tasa: meses <see cref="FromMonth"/> a <see cref="ToMonth"/> (inclusive) con una tasa anual en %.</summary>
public record LoanRateTier(int FromMonth, int ToMonth, decimal AnnualRate);

public enum LoanChargeKind
{
    LifeInsurance = 0,          // Seguro de vida de deudor
    VehicleInsurance = 1,       // Seguro vehicular
    PropertyInsurance = 2,      // Seguro de incendio / propiedad
    UnemploymentInsurance = 3,  // Seguro de desempleo
    Fee = 4                     // Cargo fijo (comisión, mantenimiento)
}

public enum LoanChargeMethod
{
    /// <summary>Monto fijo mensual (<see cref="LoanCharge.Amount"/>).</summary>
    FixedAmount = 0,
    /// <summary><see cref="LoanCharge.Rate"/> % mensual sobre el monto desembolsado (principal).</summary>
    PercentInitialPrincipal = 1,
    /// <summary><see cref="LoanCharge.Rate"/> % mensual sobre el saldo insoluto del mes.</summary>
    PercentCurrentBalance = 2,
    /// <summary>
    /// Prima anual: <see cref="LoanCharge.Amount"/> si es &gt; 0; si no, <see cref="LoanCharge.Rate"/> % anual sobre
    /// <see cref="LoanCharge.InsuredValue"/> (o sobre el saldo insoluto si no hay valor asegurado).
    /// </summary>
    AnnualInsuranceMonthlySplit = 3
}

/// <summary>Cómo se cobra una prima anual (solo aplica a <see cref="LoanChargeMethod.AnnualInsuranceMonthlySplit"/>).</summary>
public enum LoanChargeBilling
{
    /// <summary>Prorrateada en la cuota mensual (prima / 12).</summary>
    InPayment = 0,
    /// <summary>Se paga aparte como prima anual o fraccionada (<see cref="LoanCharge.PremiumsPerYear"/>).</summary>
    Premium = 1,
    /// <summary>La prima del primer año se suma al capital; desde el mes 13 se prorratea en la cuota.</summary>
    Financed = 2
}

/// <summary>Seguro o cargo recurrente asociado al préstamo.</summary>
public class LoanCharge
{
    public string Name { get; set; } = string.Empty;
    public LoanChargeKind Kind { get; set; }
    public LoanChargeMethod Method { get; set; }
    /// <summary>Monto fijo mensual, o prima anual en <see cref="LoanChargeMethod.AnnualInsuranceMonthlySplit"/>.</summary>
    public decimal Amount { get; set; }
    /// <summary>Porcentaje (mensual en los métodos Percent*, anual en la prima anual). Ej. 0.01575 = 0.01575 %.</summary>
    public decimal Rate { get; set; }
    /// <summary>Valor asegurado (vehículo o inmueble) para la prima anual por porcentaje.</summary>
    public decimal? InsuredValue { get; set; }
    public LoanChargeBilling Billing { get; set; } = LoanChargeBilling.InPayment;
    /// <summary>Pagos de la prima por año cuando <see cref="Billing"/> es Premium: 1, 2, 3, 4, 6 o 12.</summary>
    public int PremiumsPerYear { get; set; } = 1;

    public bool IsLifeInsurance => Kind == LoanChargeKind.LifeInsurance;
    public bool IsInsurance => Kind != LoanChargeKind.Fee;
    private bool IsAnnual => Method == LoanChargeMethod.AnnualInsuranceMonthlySplit;

    /// <summary>Prima anual sobre una base (valor asegurado o saldo).</summary>
    internal decimal AnnualPremium(decimal balance) =>
        Amount > 0 ? Amount : (InsuredValue ?? balance) * Rate / 100m;

    /// <summary>Monto que se suma al capital inicial (prima financiada del primer año).</summary>
    internal decimal FinancedAmount(decimal principal) =>
        IsAnnual && Billing == LoanChargeBilling.Financed ? AnnualPremium(principal) : 0;

    /// <summary>Cargo del mes <paramref name="month"/> (1..n) con el saldo al inicio del mes.</summary>
    internal decimal ChargeFor(int month, decimal principal, decimal openingBalance) => Method switch
    {
        LoanChargeMethod.FixedAmount => Amount,
        LoanChargeMethod.PercentInitialPrincipal => principal * Rate / 100m,
        LoanChargeMethod.PercentCurrentBalance => openingBalance * Rate / 100m,
        LoanChargeMethod.AnnualInsuranceMonthlySplit => Billing switch
        {
            LoanChargeBilling.Premium => PremiumDue(month, openingBalance),
            LoanChargeBilling.Financed => month <= 12 ? 0 : AnnualPremium(openingBalance) / 12m,
            _ => AnnualPremium(openingBalance) / 12m
        },
        _ => 0
    };

    private decimal PremiumDue(int month, decimal openingBalance)
    {
        var perYear = PremiumsPerYear is 1 or 2 or 3 or 4 or 6 or 12 ? PremiumsPerYear : 1;
        var every = 12 / perYear;
        return (month - 1) % every == 0 ? AnnualPremium(openingBalance) / perYear : 0;
    }

    public LoanCharge Clone() => (LoanCharge)MemberwiseClone();
}

/// <summary>Qué hacer con la deuda tras un abono extraordinario a capital.</summary>
public enum ExtraPaymentMode
{
    /// <summary>Mantener la cuota programada y terminar antes.</summary>
    ReduceTerm = 0,
    /// <summary>Mantener el plazo y recalcular una cuota menor sobre el nuevo saldo.</summary>
    ReducePayment = 1
}

/// <summary>Cuándo se recalcula la cuota en <see cref="ExtraPaymentMode.ReducePayment"/>.</summary>
public enum ReducePaymentTiming
{
    /// <summary>El mes siguiente a cada abono.</summary>
    NextMonth = 0,
    /// <summary>Al inicio del siguiente tramo de tasa (si no hay otro tramo, el mes siguiente).</summary>
    NextRatePeriod = 1
}

/// <summary>Abono a capital pagado junto con la cuota del mes: puntual (<see cref="ToMonth"/> null) o todos los meses del rango.</summary>
public record LoanExtraPayment(decimal Amount, int FromMonth, int? ToMonth = null)
{
    public bool AppliesAt(int month) => month >= FromMonth && month <= (ToMonth ?? FromMonth);
}

/// <summary>Datos del préstamo a simular.</summary>
public class LoanEngineInput
{
    public LoanType LoanType { get; set; } = LoanType.Consumer;
    /// <summary>Monto neto solicitado o financiado.</summary>
    public decimal Principal { get; set; }
    /// <summary>Gastos de cierre, legales, traspaso, tasación o seguros sumados al capital.</summary>
    public decimal FinancedFees { get; set; }
    public int TermMonths { get; set; }
    /// <summary>Fecha de desembolso: da fechas a las cuotas y, en 365/360 y Actual/365, intereses por días reales.</summary>
    public DateTime? StartDate { get; set; }
    public DayCountConvention DayCountConvention { get; set; } = DayCountConvention.Days365Over360;
    /// <summary>Tramos de tasa en orden cronológico. Un mes sin tramo usa el último tramo iniciado.</summary>
    public List<LoanRateTier> RateSchedule { get; set; } = [];
    public List<LoanCharge> Charges { get; set; } = [];
    public List<LoanExtraPayment> ExtraPayments { get; set; } = [];
    public ExtraPaymentMode ExtraPaymentMode { get; set; } = ExtraPaymentMode.ReduceTerm;
    public ReducePaymentTiming ReducePaymentTiming { get; set; } = ReducePaymentTiming.NextMonth;
    /// <summary>Cuota real que cobra el banco (modo conciliación).</summary>
    public decimal? ActualBankPayment { get; set; }
    /// <summary>Redondear cuota, intereses y cargos a centavos cada mes (como un banco). Por defecto, precisión completa.</summary>
    public bool RoundEachPeriod { get; set; }
    /// <summary>
    /// Cuota como la calcula el banco con intereses por días reales (365/360 o Actual/365 con fecha de inicio):
    /// la menor cuota en centavos cuya última cuota no la supera. Implica redondear cada mes.
    /// Sin esta opción la cuota es la fórmula francesa con la tasa mensual equivalente.
    /// </summary>
    public bool SolvePaymentByDates { get; set; }

    /// <summary>La cuota se resuelve por fechas (hay fecha de inicio y la convención cuenta días).</summary>
    internal bool SolvesByDates => SolvePaymentByDates && StartDate is not null && DayCountConvention != DayCountConvention.Thirty360;

    public LoanEngineInput Clone() => new()
    {
        LoanType = LoanType, Principal = Principal, FinancedFees = FinancedFees, TermMonths = TermMonths,
        StartDate = StartDate, DayCountConvention = DayCountConvention,
        RateSchedule = [.. RateSchedule], Charges = Charges.Select(c => c.Clone()).ToList(),
        ExtraPayments = [.. ExtraPayments], ExtraPaymentMode = ExtraPaymentMode,
        ReducePaymentTiming = ReducePaymentTiming, ActualBankPayment = ActualBankPayment,
        RoundEachPeriod = RoundEachPeriod, SolvePaymentByDates = SolvePaymentByDates
    };

    /// <summary>Capital amortizable inicial: principal + gastos financiados + primas financiadas.</summary>
    public decimal InitialCapital => Principal + FinancedFees + Charges.Sum(c => c.FinancedAmount(Principal));

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (Principal <= 0) errors.Add("El monto debe ser mayor que cero.");
        if (FinancedFees < 0) errors.Add("Los gastos financiados no pueden ser negativos.");
        if (TermMonths <= 0) errors.Add("El plazo debe ser de al menos un mes.");
        if (RateSchedule.Count == 0) errors.Add("Indique al menos un tramo de tasa.");
        if (RateSchedule.Any(t => t.AnnualRate < 0)) errors.Add("La tasa no puede ser negativa.");
        if (RateSchedule.Any(t => t.FromMonth < 1 || t.ToMonth < t.FromMonth)) errors.Add("Hay un tramo de tasa con meses inválidos.");
        if (RateSchedule.Count > 0 && RateSchedule.Min(t => t.FromMonth) != 1) errors.Add("El primer tramo de tasa debe iniciar en el mes 1.");
        if (Charges.Any(c => c.Amount < 0 || c.Rate < 0)) errors.Add("Los seguros y cargos no pueden ser negativos.");
        if (ExtraPayments.Any(e => e.Amount < 0 || e.FromMonth < 1 || e.ToMonth < e.FromMonth)) errors.Add("Hay un abono extraordinario inválido.");
        if (ActualBankPayment is <= 0) errors.Add("La cuota del banco debe ser mayor que cero.");
        return errors;
    }
}

/// <summary>Una fila del cronograma.</summary>
public class LoanScheduleRow
{
    public int Month { get; init; }
    public DateTime? Date { get; init; }
    /// <summary>Días del período (con fecha de inicio); 30 si no hay fechas.</summary>
    public int Days { get; init; }
    public decimal AnnualRate { get; init; }
    public decimal OpeningBalance { get; init; }
    /// <summary>Cuota financiera programada (capital + interés) del mes.</summary>
    public decimal BasePayment { get; init; }
    public decimal PrincipalPaid { get; init; }
    public decimal InterestPaid { get; init; }
    public decimal LifeInsurancePaid { get; init; }
    /// <summary>Otros seguros (vehicular, propiedad, desempleo).</summary>
    public decimal OtherInsurancePaid { get; init; }
    /// <summary>Cargos que no son seguros.</summary>
    public decimal OtherChargesPaid { get; init; }
    public decimal ExtraPrincipalPaid { get; init; }
    public decimal ClosingBalance { get; init; }

    public decimal ChargesPaid => LifeInsurancePaid + OtherInsurancePaid + OtherChargesPaid;
    /// <summary>Cuota del mes sin abono extraordinario (lo que cobra el banco).</summary>
    public decimal ScheduledPayment => PrincipalPaid + InterestPaid + ChargesPaid;
    /// <summary>Todo lo que se paga en el mes (cuota + abono).</summary>
    public decimal TotalPayment => ScheduledPayment + ExtraPrincipalPaid;
}

/// <summary>Diferencia entre la cuota del banco y la cuota teórica, desglosada por causa.</summary>
public record LoanReconciliation(
    decimal ActualBankPayment,
    // Cuota financiera pura: 30/360, solo principal, sin seguros.
    decimal PurePayment,
    // Efecto de la convención de días elegida frente a 30/360.
    decimal DayCountEffect,
    // Efecto de financiar gastos y primas dentro del capital.
    decimal FinancedFeesEffect,
    decimal ModeledBasePayment,
    decimal LifeInsurance,
    decimal OtherInsurance,
    decimal OtherCharges,
    decimal ModeledTotalPayment,
    // Cuota del banco − cuota modelada. Cerca de cero: la cuota queda explicada.
    decimal Unexplained,
    // Por convención: cuánto cargo mensual explicaría la diferencia (cuota del banco − cuota financiera).
    IReadOnlyDictionary<DayCountConvention, decimal> ImpliedChargesByConvention)
{
    public bool IsExplained => Math.Abs(Unexplained) < 0.01m;
}

public class LoanEngineResult
{
    public required LoanEngineInput Input { get; init; }
    public decimal InitialCapital { get; init; }
    public required IReadOnlyList<LoanScheduleRow> Rows { get; init; }
    /// <summary>El mismo préstamo sin abonos extraordinarios (para medir el ahorro).</summary>
    public required IReadOnlyList<LoanScheduleRow> Baseline { get; init; }
    public LoanReconciliation? Reconciliation { get; init; }

    public decimal InitialBasePayment => Rows.Count > 0 ? Rows[0].BasePayment : 0;
    public decimal InitialScheduledPayment => Rows.Count > 0 ? Rows[0].ScheduledPayment : 0;
    /// <summary>Mes en que queda saldado.</summary>
    public int PayoffMonth => Rows.Count > 0 ? Rows[^1].Month : 0;
    public DateTime? PayoffDate => Rows.Count > 0 ? Rows[^1].Date : null;
    public int MonthsSaved => Baseline.Count - Rows.Count;

    public decimal TotalInterest => Rows.Sum(r => r.InterestPaid);
    public decimal TotalPrincipal => Rows.Sum(r => r.PrincipalPaid + r.ExtraPrincipalPaid);
    public decimal TotalExtraPrincipal => Rows.Sum(r => r.ExtraPrincipalPaid);
    public decimal TotalLifeInsurance => Rows.Sum(r => r.LifeInsurancePaid);
    public decimal TotalOtherInsurance => Rows.Sum(r => r.OtherInsurancePaid);
    public decimal TotalCharges => Rows.Sum(r => r.ChargesPaid);
    public decimal TotalPaid => Rows.Sum(r => r.TotalPayment);

    public decimal InterestSaved => Baseline.Sum(r => r.InterestPaid) - TotalInterest;
    public decimal LifeInsuranceSaved => Baseline.Sum(r => r.LifeInsurancePaid) - TotalLifeInsurance;
    public decimal InsuranceSaved => Baseline.Sum(r => r.LifeInsurancePaid + r.OtherInsurancePaid) - TotalLifeInsurance - TotalOtherInsurance;
    /// <summary>Seguros y cargos que ya no se cobran por saldar antes.</summary>
    public decimal ChargesSaved => Baseline.Sum(r => r.ChargesPaid) - TotalCharges;
    public decimal TotalSaved => InterestSaved + ChargesSaved;

    public LoanScheduleRow? Row(int month) => month >= 1 && month <= Rows.Count ? Rows[month - 1] : null;
    /// <summary>Saldo insoluto al final de un mes (0 si ya se saldó).</summary>
    public decimal BalanceAfter(int month) => month <= 0 ? InitialCapital : Row(month)?.ClosingBalance ?? 0;
    /// <summary>Capital pagado (incluye abonos) hasta un mes inclusive.</summary>
    public decimal PrincipalPaidThrough(int month) => Rows.Where(r => r.Month <= month).Sum(r => r.PrincipalPaid + r.ExtraPrincipalPaid);
    public decimal InterestPaidThrough(int month) => Rows.Where(r => r.Month <= month).Sum(r => r.InterestPaid);
}

public static class LoanEngine
{
    public static LoanEngineResult Calculate(LoanEngineInput input)
    {
        var errors = input.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(input));

        var baseline = BuildRows(input, withExtras: false, programmed: null);
        var rows = input.ExtraPayments.Any(e => e.Amount > 0)
            ? BuildRows(input, withExtras: true, programmed: baseline)
            : baseline;

        return new LoanEngineResult
        {
            Input = input,
            InitialCapital = input.InitialCapital,
            Rows = rows,
            Baseline = baseline,
            Reconciliation = input.ActualBankPayment is { } actual ? Reconcile(input, baseline, actual) : null
        };
    }

    // ------------------------------------------------------------ Tasas

    /// <summary>Tramo vigente en un mes: el que lo contiene o, si no hay, el último iniciado.</summary>
    public static LoanRateTier TierAt(IReadOnlyList<LoanRateTier> tiers, int month) =>
        tiers.FirstOrDefault(t => month >= t.FromMonth && month <= t.ToMonth)
        ?? tiers.Where(t => t.FromMonth <= month).OrderBy(t => t.FromMonth).LastOrDefault()
        ?? tiers.OrderBy(t => t.FromMonth).First();

    /// <summary>Tasa mensual nominal (fracción) para una tasa anual en %.</summary>
    public static decimal MonthlyRate(decimal annualRatePercent, DayCountConvention convention)
    {
        var annual = annualRatePercent / 100m;
        return convention == DayCountConvention.Days365Over360 ? annual * 365m / 360m / 12m : annual / 12m;
    }

    /// <summary>Tasa del período: por días reales si hay fechas (365/360 y Actual/365); si no, la mensual.</summary>
    private static decimal PeriodRate(decimal annualRatePercent, DayCountConvention convention, int? days) =>
        (convention, days) switch
        {
            (DayCountConvention.Days365Over360, { } d) => annualRatePercent / 100m * d / 360m,
            (DayCountConvention.Actual365, { } d) => annualRatePercent / 100m * d / 365m,
            _ => MonthlyRate(annualRatePercent, convention)
        };

    // ------------------------------------------------------------ Cuota

    /// <summary>Cuota fija (sistema francés), a precisión completa en decimal.</summary>
    public static decimal Pmt(decimal balance, decimal monthlyRate, int months)
    {
        if (months <= 0 || balance <= 0) return 0;
        if (monthlyRate == 0) return balance / months;
        var factor = 1m;
        for (var i = 0; i < months; i++) factor *= 1 + monthlyRate;
        return balance * monthlyRate * factor / (factor - 1);
    }

    private static decimal R(decimal x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);

    // ------------------------------------------------------------ Cronograma

    /// <param name="programmed">Cronograma sin abonos: da la cuota programada en <see cref="ExtraPaymentMode.ReduceTerm"/>.</param>
    private static List<LoanScheduleRow> BuildRows(LoanEngineInput input, bool withExtras, IReadOnlyList<LoanScheduleRow>? programmed)
    {
        var byDates = input.SolvesByDates;
        var round = input.RoundEachPeriod || byDates;
        decimal Rd(decimal x) => round ? R(x) : x;

        var tiers = input.RateSchedule.OrderBy(t => t.FromMonth).ToList();
        var n = input.TermMonths;
        var extras = withExtras ? input.ExtraPayments.Where(e => e.Amount > 0).ToList() : [];
        var keepProgrammed = withExtras && input.ExtraPaymentMode == ExtraPaymentMode.ReduceTerm && programmed is not null;

        var rows = new List<LoanScheduleRow>();
        var balance = input.InitialCapital;
        decimal payment = 0;
        LoanRateTier? currentTier = null;
        var recalcNext = false;
        var prevDate = input.StartDate?.Date;

        for (var i = 1; i <= n && balance > 0; i++)
        {
            var tier = TierAt(tiers, i);
            var monthly = MonthlyRate(tier.AnnualRate, input.DayCountConvention);
            var date = input.StartDate?.Date.AddMonths(i);
            int? days = date is { } d && prevDate is { } p ? (d - p).Days : null;
            prevDate = date;

            if (keepProgrammed && i <= programmed!.Count)
                payment = programmed[i - 1].BasePayment;            // Reducir plazo: se mantiene la cuota programada
            else if (!ReferenceEquals(tier, currentTier) || recalcNext)
                payment = byDates                                    // Inicio de tramo (o tras abono): saldo, tasa nueva, meses restantes
                    ? SolvePayment(balance, tier.AnnualRate, input.DayCountConvention, input.StartDate!.Value.Date, i, n)
                    : Rd(Pmt(balance, monthly, n - i + 1));
            currentTier = tier;
            recalcNext = false;

            var opening = balance;
            var interest = Rd(balance * PeriodRate(tier.AnnualRate, input.DayCountConvention, days));
            var principal = payment - interest;
            if (i == n || principal >= balance) principal = balance;
            balance -= principal;

            decimal life = 0, otherIns = 0, fees = 0;
            foreach (var c in input.Charges)
            {
                var amount = Rd(c.ChargeFor(i, input.Principal, opening));
                if (c.IsLifeInsurance) life += amount;
                else if (c.IsInsurance) otherIns += amount;
                else fees += amount;
            }

            var extra = Math.Min(balance, extras.Where(e => e.AppliesAt(i)).Sum(e => e.Amount));
            balance -= extra;

            if (extra > 0 && input.ExtraPaymentMode == ExtraPaymentMode.ReducePayment)
                recalcNext = input.ReducePaymentTiming == ReducePaymentTiming.NextMonth || !tiers.Any(t => t.FromMonth > i);

            rows.Add(new LoanScheduleRow
            {
                Month = i, Date = date, Days = days ?? 30, AnnualRate = tier.AnnualRate,
                OpeningBalance = opening, BasePayment = payment,
                PrincipalPaid = principal, InterestPaid = interest,
                LifeInsurancePaid = life, OtherInsurancePaid = otherIns, OtherChargesPaid = fees,
                ExtraPrincipalPaid = extra, ClosingBalance = balance
            });
        }
        return rows;
    }

    /// <summary>
    /// Cuota fija como la del banco con intereses por días reales: la menor en centavos que salda
    /// <paramref name="balance"/> entre los meses <paramref name="from"/> y <paramref name="to"/> con la última cuota menor o igual.
    /// </summary>
    public static decimal SolvePayment(decimal balance, decimal annualRatePercent, DayCountConvention convention, DateTime start, int from, int to)
    {
        var count = to - from + 1;
        if (count <= 0 || balance <= 0) return 0;
        var rates = Enumerable.Range(from, count)
            .Select(k => PeriodRate(annualRatePercent, convention, (start.AddMonths(k) - start.AddMonths(k - 1)).Days)).ToArray();

        decimal Last(decimal payment)
        {
            var b = balance;
            for (var k = 0; k < count - 1; k++) b -= payment - R(b * rates[k]);
            return b + R(b * rates[^1]);
        }

        var guess = R(Pmt(balance, MonthlyRate(annualRatePercent, convention), count));
        long lo = Math.Max(0, (long)(guess * 90)), hi = Math.Max(1, (long)(guess * 110) + 1);
        while (lo > 0 && Last(lo / 100m) <= lo / 100m) lo /= 2;
        while (Last(hi / 100m) > hi / 100m) hi *= 2;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (Last(mid / 100m) <= mid / 100m) hi = mid; else lo = mid;
        }
        return hi / 100m;
    }

    // ------------------------------------------------------------ Conciliación

    private static LoanReconciliation Reconcile(LoanEngineInput input, IReadOnlyList<LoanScheduleRow> schedule, decimal actual)
    {
        var n = input.TermMonths;
        var rate = TierAt(input.RateSchedule.OrderBy(t => t.FromMonth).ToList(), 1).AnnualRate;
        var pure = Pmt(input.Principal, MonthlyRate(rate, DayCountConvention.Thirty360), n);
        var withConvention = Pmt(input.Principal, MonthlyRate(rate, input.DayCountConvention), n);
        var first = schedule[0];
        var modeledTotal = first.BasePayment + first.ChargesPaid;

        var implied = Enum.GetValues<DayCountConvention>().ToDictionary(
            c => c,
            c => actual - Pmt(input.InitialCapital, MonthlyRate(rate, c), n));

        return new LoanReconciliation(
            actual, pure,
            DayCountEffect: withConvention - pure,
            FinancedFeesEffect: first.BasePayment - withConvention,
            ModeledBasePayment: first.BasePayment,
            LifeInsurance: first.LifeInsurancePaid,
            OtherInsurance: first.OtherInsurancePaid,
            OtherCharges: first.OtherChargesPaid,
            ModeledTotalPayment: modeledTotal,
            Unexplained: actual - modeledTotal,
            ImpliedChargesByConvention: implied);
    }
}

// ====================================================================== Valores por tipo de préstamo

/// <summary>Valores por defecto de un tipo de préstamo (editables por el usuario).</summary>
public record LoanTypeProfile(
    LoanType Type,
    int DefaultTermMonths,
    int MinTermMonths,
    int MaxTermMonths,
    // Meses de tasa fija inicial; null = un solo tramo.
    int? FixedRateMonths,
    DayCountConvention DefaultConvention);

public static class LoanTypeDefaults
{
    /// <summary>Tasas de referencia de seguros (editables). Vida: 0.01575 % mensual sobre el desembolso.</summary>
    public const decimal LifeInsuranceMonthlyRate = 0.01575m;
    /// <summary>Vida en hipotecario: % mensual sobre saldo insoluto.</summary>
    public const decimal MortgageLifeInsuranceMonthlyRate = 0.0225m;
    /// <summary>Seguro vehicular: % anual sobre el valor del vehículo.</summary>
    public const decimal VehicleInsuranceAnnualRate = 3.5m;
    /// <summary>Seguro de incendio/propiedad: % anual sobre el valor del inmueble.</summary>
    public const decimal PropertyInsuranceAnnualRate = 0.12m;

    public static LoanTypeProfile Profile(LoanType type) => type switch
    {
        LoanType.Auto => new(type, 60, 12, 72, null, DayCountConvention.Days365Over360),
        LoanType.Mortgage => new(type, 240, 120, 360, 60, DayCountConvention.Days365Over360),
        _ => new(LoanType.Consumer, 60, 6, 84, null, DayCountConvention.Days365Over360)
    };

    public static List<LoanCharge> DefaultCharges(LoanType type, decimal principal, decimal? insuredValue = null) => type switch
    {
        LoanType.Auto =>
        [
            Life(LoanChargeMethod.PercentInitialPrincipal, LifeInsuranceMonthlyRate),
            new LoanCharge
            {
                Name = "Seguro vehicular", Kind = LoanChargeKind.VehicleInsurance,
                Method = LoanChargeMethod.AnnualInsuranceMonthlySplit,
                Rate = VehicleInsuranceAnnualRate, InsuredValue = insuredValue ?? principal,
                Billing = LoanChargeBilling.InPayment
            }
        ],
        LoanType.Mortgage =>
        [
            Life(LoanChargeMethod.PercentCurrentBalance, MortgageLifeInsuranceMonthlyRate),
            new LoanCharge
            {
                Name = "Seguro de incendio", Kind = LoanChargeKind.PropertyInsurance,
                Method = LoanChargeMethod.AnnualInsuranceMonthlySplit,
                Rate = PropertyInsuranceAnnualRate, InsuredValue = insuredValue ?? principal,
                Billing = LoanChargeBilling.InPayment
            }
        ],
        _ => [Life(LoanChargeMethod.PercentInitialPrincipal, LifeInsuranceMonthlyRate)]
    };

    private static LoanCharge Life(LoanChargeMethod method, decimal rate) => new()
    {
        Name = "Seguro de vida", Kind = LoanChargeKind.LifeInsurance, Method = method, Rate = rate
    };

    /// <summary>
    /// Préstamo con los valores por defecto del tipo. Con tasa fija inicial (hipotecario) crea dos tramos con
    /// la misma tasa: el segundo es la tasa variable estimada, que el usuario edita.
    /// </summary>
    public static LoanEngineInput CreateInput(LoanType type, decimal principal, decimal annualRate,
        int? termMonths = null, decimal? insuredValue = null)
    {
        var profile = Profile(type);
        var term = termMonths ?? profile.DefaultTermMonths;
        var tiers = profile.FixedRateMonths is { } fixedMonths && fixedMonths < term
            ? new List<LoanRateTier> { new(1, fixedMonths, annualRate), new(fixedMonths + 1, term, annualRate) }
            : [new(1, term, annualRate)];
        return new LoanEngineInput
        {
            LoanType = profile.Type,
            Principal = principal,
            TermMonths = term,
            DayCountConvention = profile.DefaultConvention,
            RateSchedule = tiers,
            Charges = DefaultCharges(profile.Type, principal, insuredValue)
        };
    }
}
