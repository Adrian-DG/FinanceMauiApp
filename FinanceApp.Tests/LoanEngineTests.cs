using FinanceApp.Services;

namespace FinanceApp.Tests;

/// <summary>
/// Escenario real de referencia: préstamo de consumo de RD$500,000 a 60 meses,
/// 18.20 % fijo meses 1–36 y variable meses 37–60, cuota del banco RD$12,829.94.
/// </summary>
public class LoanEngineTests
{
    private const decimal BankPayment = 12829.94m;

    private static decimal C(decimal x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);

    private static void Near(decimal expected, decimal actual, decimal tolerance = 0.01m) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Esperado {expected:N2} ± {tolerance}, obtenido {actual:N4}");

    private static LoanEngineInput Reference(DayCountConvention convention, decimal lifeInsurance, decimal variableRate = 18.20m) => new()
    {
        Principal = 500_000m,
        TermMonths = 60,
        DayCountConvention = convention,
        RateSchedule = [new(1, 36, 18.20m), new(37, 60, variableRate)],
        Charges =
        [
            new LoanCharge { Name = "Seguro de vida", Kind = LoanChargeKind.LifeInsurance, Method = LoanChargeMethod.FixedAmount, Amount = lifeInsurance }
        ],
        ActualBankPayment = BankPayment
    };

    private static LoanEngineInput WithExtras(LoanEngineInput input, ExtraPaymentMode mode,
        ReducePaymentTiming timing = ReducePaymentTiming.NextMonth)
    {
        input.ExtraPayments = [new LoanExtraPayment(5_000m, 1, 36)];
        input.ExtraPaymentMode = mode;
        input.ReducePaymentTiming = timing;
        return input;
    }

    private static void AssertFullyAmortized(LoanEngineResult r)
    {
        Assert.Equal(0m, r.Rows[^1].ClosingBalance);
        Near(r.InitialCapital, r.TotalPrincipal);
        Assert.All(r.Rows, row => Assert.True(row.PrincipalPaid >= 0 && row.InterestPaid >= 0));
    }

    // ------------------------------------------------------------ Caso 1: 30/360 + vida $78.76

    [Fact]
    public void Caso1_Cuota30_360ConSeguroDeVida()
    {
        var r = LoanEngine.Calculate(Reference(DayCountConvention.Thirty360, 78.76m));

        Assert.Equal(LoanType.Consumer, r.Input.LoanType);
        Assert.Equal(12751.18m, C(r.InitialBasePayment));
        Assert.Equal(78.76m, r.Rows[0].LifeInsurancePaid);
        Assert.Equal(BankPayment, C(r.InitialScheduledPayment));
        Assert.True(r.Reconciliation!.IsExplained);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso1_SaldoCapitalEInteresesAlMes36()
    {
        var r = LoanEngine.Calculate(Reference(DayCountConvention.Thirty360, 78.76m));

        Assert.Equal(254917.52m, C(r.BalanceAfter(36)));
        Assert.Equal(245082.48m, C(r.PrincipalPaidThrough(36)));
        Assert.Equal(213959.87m, C(r.InterestPaidThrough(36)));
    }

    [Theory]
    [InlineData(15.00, 12360.10)]
    [InlineData(18.20, 12751.18)]
    [InlineData(21.00, 13099.10)]
    [InlineData(24.00, 13477.77)]
    public void Caso1_RecalculoEnMes37ConTasaVariable(decimal variableRate, decimal expectedBase)
    {
        var r = LoanEngine.Calculate(Reference(DayCountConvention.Thirty360, 78.76m, variableRate));
        var m37 = r.Row(37)!;

        Assert.Equal(variableRate, m37.AnnualRate);
        Assert.Equal(expectedBase, C(m37.BasePayment));
        Assert.Equal(expectedBase + 78.76m, C(m37.ScheduledPayment));
        // Cuota constante dentro del tramo y saldo en cero al mes 60.
        Assert.All(r.Rows.Where(x => x.Month is > 37 and < 60), x => Assert.Equal(m37.BasePayment, x.BasePayment));
        Assert.Equal(60, r.PayoffMonth);
        AssertFullyAmortized(r);
    }

    // ------------------------------------------------------------ Caso 2: 365/360 + vida $9.75

    [Fact]
    public void Caso2_Cuota365_360ConSeguroDeVida()
    {
        var r = LoanEngine.Calculate(Reference(DayCountConvention.Days365Over360, 9.75m));

        Assert.Equal(12820.19m, C(r.InitialBasePayment));
        Assert.Equal(BankPayment, C(r.InitialScheduledPayment));
        Assert.True(r.Reconciliation!.IsExplained);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Conciliacion_AtribuyeLaDiferenciaPorConvencion()
    {
        // Sin seguros: el motor dice qué cargo mensual explicaría la cuota del banco en cada convención.
        var input = Reference(DayCountConvention.Thirty360, 0m);
        input.Charges.Clear();
        var rec = LoanEngine.Calculate(input).Reconciliation!;

        Assert.Equal(12751.18m, C(rec.PurePayment));
        Assert.Equal(78.76m, C(rec.ImpliedChargesByConvention[DayCountConvention.Thirty360]));
        Assert.Equal(9.75m, C(rec.ImpliedChargesByConvention[DayCountConvention.Days365Over360]));
        Assert.Equal(78.76m, C(rec.Unexplained));
        Assert.False(rec.IsExplained);
    }

    [Fact]
    public void Conciliacion_DesglosaConvencionYGastosFinanciados()
    {
        var input = Reference(DayCountConvention.Days365Over360, 9.75m);
        input.FinancedFees = 10_000m;
        var rec = LoanEngine.Calculate(input).Reconciliation!;

        Assert.Equal(12820.19m - 12751.18m, C(rec.DayCountEffect));
        Assert.True(rec.FinancedFeesEffect > 0);
        Near(rec.PurePayment + rec.DayCountEffect + rec.FinancedFeesEffect, rec.ModeledBasePayment, 0.000001m);
        Near(rec.ActualBankPayment - rec.ModeledTotalPayment, rec.Unexplained, 0m);
    }

    // ------------------------------------------------------------ Caso 3: +$5,000/mes (1–36), reducir plazo

    [Fact]
    public void Caso3_ReducirPlazo30_360()
    {
        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Thirty360, 78.76m), ExtraPaymentMode.ReduceTerm));

        Near(17794.92m, r.BalanceAfter(36));
        Assert.Equal(38, r.PayoffMonth);
        Assert.Equal(22, r.MonthsSaved);
        Near(107882.83m, r.InterestSaved, 0.05m);
        Assert.Equal(22 * 78.76m, r.LifeInsuranceSaved);           // 1,732.72
        Assert.Equal(r.InterestSaved + r.LifeInsuranceSaved, r.TotalSaved);
        // Reducir plazo mantiene la cuota programada.
        Assert.All(r.Rows.Take(37), x => Assert.Equal(12751.18m, C(x.BasePayment)));
        Assert.Equal(180_000m, r.TotalExtraPrincipal);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso3_SeguroImplicitoDelBancoDa1732_80DeAhorro()
    {
        // El seguro implícito en la cuota del banco (12,829.94 − cuota exacta) es 78.7636…/mes:
        // con él, los 22 meses ahorrados suman 1,732.80 y el ahorro total ~109,615.63.
        var probe = Reference(DayCountConvention.Thirty360, 0m);
        probe.Charges.Clear();
        var implied = LoanEngine.Calculate(probe).Reconciliation!.ImpliedChargesByConvention[DayCountConvention.Thirty360];

        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Thirty360, implied), ExtraPaymentMode.ReduceTerm));

        Assert.Equal(1732.80m, C(r.LifeInsuranceSaved));
        Near(109615.63m, r.TotalSaved, 0.05m);
    }

    [Fact]
    public void Caso3_ReducirPlazo365_360()
    {
        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Days365Over360, 9.75m), ExtraPaymentMode.ReduceTerm));

        Near(17606.30m, r.BalanceAfter(36));
        Assert.Equal(38, r.PayoffMonth);
        Assert.Equal(22 * 9.75m, r.LifeInsuranceSaved);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso3_ConTasaVariableMayorMantieneLaCuotaProgramadaDelTramo()
    {
        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Thirty360, 78.76m, 24m), ExtraPaymentMode.ReduceTerm));

        Assert.Equal(13477.77m, C(r.Row(37)!.BasePayment));
        Assert.Equal(38, r.PayoffMonth);
        AssertFullyAmortized(r);
    }

    // ------------------------------------------------------------ Caso 4: +$5,000/mes (1–36), reducir cuota en mes 37

    [Theory]
    [InlineData(18.20, 968.88)]
    [InlineData(21.00, 993.17)]
    [InlineData(24.00, 1019.60)]
    public void Caso4_ReducirCuotaRecalculaEnMes37(decimal variableRate, decimal expectedWithInsurance)
    {
        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Thirty360, 78.76m, variableRate),
            ExtraPaymentMode.ReducePayment, ReducePaymentTiming.NextRatePeriod));

        Near(17794.92m, r.BalanceAfter(36));
        // Hasta el mes 36 se mantiene la cuota programada.
        Assert.All(r.Rows.Take(36), x => Assert.Equal(12751.18m, C(x.BasePayment)));
        var m37 = r.Row(37)!;
        Near(expectedWithInsurance, m37.ScheduledPayment);
        Assert.True(m37.BasePayment < 1_000m);
        Assert.Equal(60, r.PayoffMonth);
        Assert.Equal(0, r.MonthsSaved);
        Assert.True(r.InterestSaved > 0);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso4_ReducirCuotaMesSiguienteBajaLaCuotaTrasCadaAbono()
    {
        var r = LoanEngine.Calculate(WithExtras(Reference(DayCountConvention.Thirty360, 78.76m),
            ExtraPaymentMode.ReducePayment, ReducePaymentTiming.NextMonth));

        Assert.True(r.Row(2)!.BasePayment < r.Row(1)!.BasePayment);
        Assert.True(r.Row(36)!.BasePayment < r.Row(2)!.BasePayment);
        Assert.Equal(60, r.PayoffMonth);
        AssertFullyAmortized(r);
    }

    // ------------------------------------------------------------ Caso 5: tipos de préstamo

    [Fact]
    public void Caso5_ConsumoEsElTipoPorDefectoConSeguroDeVida()
    {
        Assert.Equal(LoanType.Consumer, new LoanEngineInput().LoanType);

        var input = LoanTypeDefaults.CreateInput(LoanType.Consumer, 500_000m, 18.20m);
        Assert.Equal(60, input.TermMonths);
        Assert.Single(input.RateSchedule);
        var life = Assert.Single(input.Charges);
        Assert.Equal(LoanChargeKind.LifeInsurance, life.Kind);

        var r = LoanEngine.Calculate(input);
        Assert.Equal(78.75m, C(r.Rows[0].LifeInsurancePaid));      // 0.01575 % × 500,000
        Assert.All(r.Rows, x => Assert.Equal(0m, x.OtherInsurancePaid));
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso5_VehicularConSeguroVehicular()
    {
        var profile = LoanTypeDefaults.Profile(LoanType.Auto);
        Assert.Equal((12, 72), (profile.MinTermMonths, profile.MaxTermMonths));

        var input = LoanTypeDefaults.CreateInput(LoanType.Auto, 1_200_000m, 12.5m, insuredValue: 1_500_000m);
        Assert.Contains(input.Charges, c => c.Kind == LoanChargeKind.VehicleInsurance);
        Assert.Contains(input.Charges, c => c.Kind == LoanChargeKind.LifeInsurance);

        var r = LoanEngine.Calculate(input);
        Assert.Equal(C(1_500_000m * 3.5m / 100m / 12m), C(r.Rows[0].OtherInsurancePaid));
        Assert.True(r.Rows[0].LifeInsurancePaid > 0);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Caso5_VehicularSeguroComoPrimaOFinanciado()
    {
        var prima = LoanTypeDefaults.CreateInput(LoanType.Auto, 1_200_000m, 12.5m, insuredValue: 1_500_000m);
        var vehicle = prima.Charges.Single(c => c.Kind == LoanChargeKind.VehicleInsurance);
        vehicle.Billing = LoanChargeBilling.Premium;
        vehicle.PremiumsPerYear = 1;
        var rp = LoanEngine.Calculate(prima);
        Assert.Equal(52_500m, rp.Row(1)!.OtherInsurancePaid);
        Assert.Equal(0m, rp.Row(2)!.OtherInsurancePaid);
        Assert.Equal(52_500m, rp.Row(13)!.OtherInsurancePaid);
        Assert.Equal(1_200_000m, rp.InitialCapital);

        var financed = LoanTypeDefaults.CreateInput(LoanType.Auto, 1_200_000m, 12.5m, insuredValue: 1_500_000m);
        financed.Charges.Single(c => c.Kind == LoanChargeKind.VehicleInsurance).Billing = LoanChargeBilling.Financed;
        var rf = LoanEngine.Calculate(financed);
        Assert.Equal(1_252_500m, rf.InitialCapital);
        Assert.Equal(0m, rf.Row(12)!.OtherInsurancePaid);
        Assert.Equal(4_375m, rf.Row(13)!.OtherInsurancePaid);
        AssertFullyAmortized(rf);
    }

    [Fact]
    public void Caso5_HipotecarioPlazoLargoTramosYSeguros()
    {
        var profile = LoanTypeDefaults.Profile(LoanType.Mortgage);
        Assert.True(profile.DefaultTermMonths >= 120);

        var input = LoanTypeDefaults.CreateInput(LoanType.Mortgage, 5_000_000m, 11m, insuredValue: 6_000_000m);
        Assert.Equal(240, input.TermMonths);
        Assert.Equal(2, input.RateSchedule.Count);
        Assert.Equal(new LoanRateTier(61, 240, 11m), input.RateSchedule[1]);
        Assert.Contains(input.Charges, c => c.Kind == LoanChargeKind.LifeInsurance && c.Method == LoanChargeMethod.PercentCurrentBalance);
        Assert.Contains(input.Charges, c => c.Kind == LoanChargeKind.PropertyInsurance);

        input.RateSchedule[1] = input.RateSchedule[1] with { AnnualRate = 14m };   // tasa variable estimada
        var r = LoanEngine.Calculate(input);
        Assert.Equal(240, r.PayoffMonth);
        Assert.True(r.Row(61)!.BasePayment > r.Row(60)!.BasePayment);
        Assert.True(r.Row(200)!.LifeInsurancePaid < r.Row(1)!.LifeInsurancePaid);   // vida sobre saldo
        Assert.Equal(C(6_000_000m * 0.12m / 100m / 12m), C(r.Row(1)!.OtherInsurancePaid));
        AssertFullyAmortized(r);
    }

    [Theory]
    [InlineData(LoanType.Consumer)]
    [InlineData(LoanType.Auto)]
    [InlineData(LoanType.Mortgage)]
    public void Caso5_ConciliacionFuncionaEnTodosLosTipos(LoanType type)
    {
        var input = LoanTypeDefaults.CreateInput(type, 800_000m, 14m);
        var expected = LoanEngine.Calculate(input).InitialScheduledPayment;
        input.ActualBankPayment = expected + 25m;

        var rec = LoanEngine.Calculate(input).Reconciliation!;
        Near(25m, rec.Unexplained, 0.000001m);
        Near(expected, rec.ModeledTotalPayment, 0.000001m);
    }

    // ------------------------------------------------------------ Seguros y cargos

    [Fact]
    public void Cargos_PorcentajeSobreSaldoDisminuye()
    {
        var input = Reference(DayCountConvention.Thirty360, 0m);
        input.Charges =
        [
            new LoanCharge { Kind = LoanChargeKind.LifeInsurance, Method = LoanChargeMethod.PercentCurrentBalance, Rate = 0.01575m },
            new LoanCharge { Kind = LoanChargeKind.Fee, Method = LoanChargeMethod.FixedAmount, Amount = 100m }
        ];
        var r = LoanEngine.Calculate(input);

        Assert.Equal(78.75m, C(r.Row(1)!.LifeInsurancePaid));
        Assert.Equal(C(r.Row(2)!.OpeningBalance * 0.0001575m), C(r.Row(2)!.LifeInsurancePaid));
        Assert.True(r.Row(60)!.LifeInsurancePaid < 3m);
        Assert.All(r.Rows, x => Assert.Equal(100m, x.OtherChargesPaid));
    }

    [Fact]
    public void Cargos_NoSeCobranDespuesDeSaldar()
    {
        var input = WithExtras(Reference(DayCountConvention.Thirty360, 78.76m), ExtraPaymentMode.ReduceTerm);
        input.Charges.Add(new LoanCharge { Kind = LoanChargeKind.Fee, Method = LoanChargeMethod.FixedAmount, Amount = 50m });
        var r = LoanEngine.Calculate(input);

        Assert.Equal(22 * (78.76m + 50m), r.ChargesSaved);
        Assert.Equal(22 * 78.76m, r.InsuranceSaved);
    }

    // ------------------------------------------------------------ Convenciones, fechas y redondeo

    [Fact]
    public void GastosFinanciadosSeSumanAlCapital()
    {
        var input = Reference(DayCountConvention.Thirty360, 0m);
        input.FinancedFees = 25_000m;
        var r = LoanEngine.Calculate(input);

        Assert.Equal(525_000m, r.InitialCapital);
        Assert.True(r.InitialBasePayment > 12751.18m);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void ConFechaDeInicioCalculaInteresesPorDiasReales()
    {
        var input = Reference(DayCountConvention.Days365Over360, 0m);
        input.StartDate = new DateTime(2026, 1, 15);
        var r = LoanEngine.Calculate(input);

        Assert.Equal(new DateTime(2026, 2, 15), r.Row(1)!.Date);
        Assert.Equal(31, r.Row(1)!.Days);
        Assert.Equal(28, r.Row(2)!.Days);
        Assert.Equal(C(500_000m * 0.182m * 31 / 360), C(r.Row(1)!.InterestPaid));
        Assert.True(r.Row(2)!.InterestPaid < r.Row(1)!.InterestPaid);
        Assert.Equal(new DateTime(2031, 1, 15), r.PayoffDate);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void Actual365SinFechasEquivaleA30_360()
    {
        var a = LoanEngine.Calculate(Reference(DayCountConvention.Actual365, 0m));
        var b = LoanEngine.Calculate(Reference(DayCountConvention.Thirty360, 0m));
        Assert.Equal(b.InitialBasePayment, a.InitialBasePayment);

        var dated = Reference(DayCountConvention.Actual365, 0m);
        dated.StartDate = new DateTime(2026, 1, 15);
        Assert.Equal(C(500_000m * 0.182m * 31 / 365), C(LoanEngine.Calculate(dated).Row(1)!.InterestPaid));
    }

    [Fact]
    public void RedondeoPorPeriodoDejaTodoEnCentavos()
    {
        var input = Reference(DayCountConvention.Thirty360, 78.76m);
        input.RoundEachPeriod = true;
        var r = LoanEngine.Calculate(input);

        Assert.All(r.Rows, x =>
        {
            Assert.Equal(C(x.InterestPaid), x.InterestPaid);
            Assert.Equal(C(x.PrincipalPaid), x.PrincipalPaid);
        });
        Assert.Equal(12751.18m, r.InitialBasePayment);
        // A centavos el saldo al mes 36 difiere unos centavos del cálculo exacto (254,917.52).
        Near(254917.52m, r.BalanceAfter(36), 0.50m);
        AssertFullyAmortized(r);
    }

    [Fact]
    public void DatosInvalidosLanzanError()
    {
        var input = Reference(DayCountConvention.Thirty360, 0m);
        input.Principal = 0;
        Assert.Throws<ArgumentException>(() => LoanEngine.Calculate(input));

        var noTiers = Reference(DayCountConvention.Thirty360, 0m);
        noTiers.RateSchedule.Clear();
        Assert.Throws<ArgumentException>(() => LoanEngine.Calculate(noTiers));
    }
}
