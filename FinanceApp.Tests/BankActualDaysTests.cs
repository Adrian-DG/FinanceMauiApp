using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.Tests;

/// <summary>
/// Intereses por días reales / 360 con la cuota resuelta al centavo, comparados con la tabla de amortización
/// de un banco dominicano: RD$500,000 al 18.20 % a 60 meses, desembolso el 11/03/2026, pagos el día 11.
/// </summary>
public class BankActualDaysTests
{
    private static readonly BusinessCalendar Calendar = new([]);

    private static Loan BankLoan(int? paid = null) => new()
    {
        Id = 1, Principal = 500_000m, AnnualRate = 18.2m, TermMonths = 60,
        StartDate = new DateTime(2026, 3, 11), PaymentDay = 11, PaidInstallments = paid,
        InterestMethod = LoanInterestMethod.ActualDays360
    };

    // Cuota, interés, capital y saldo tal como aparecen en la tabla del banco.
    public static TheoryData<int, decimal, decimal, decimal> BankRows => new()
    {
        { 1, 7_836.11m, 4_993.83m, 495_006.17m },
        { 2, 7_507.59m, 5_322.35m, 489_683.82m },
        { 9, 6_931.35m, 5_898.59m, 451_113.44m },
        { 12, 6_221.41m, 6_608.53m, 432_894.66m },   // febrero: 28 días
        { 36, 3_748.63m, 9_081.31m, 255_735.81m },
        { 59, 393.17m, 12_436.77m, 12_650.46m },
        { 60, 179.07m, 12_650.46m, 0m }
    };

    [Fact]
    public void Payment_IsSolvedToTheCent_LikeTheBank() =>
        Assert.Equal(12_829.94m, LoanCalculator.Payment(BankLoan()));

    [Theory]
    [MemberData(nameof(BankRows))]
    public void Schedule_MatchesBankTable(int number, decimal interest, decimal principal, decimal balance)
    {
        var row = LoanCalculator.Schedule(BankLoan(), Calendar)[number - 1];
        Assert.Equal(interest, row.Interest);
        Assert.Equal(principal, row.Principal);
        Assert.Equal(balance, row.Balance);
    }

    [Fact]
    public void Schedule_TotalsAndLastInstallment_MatchBank()
    {
        var schedule = LoanCalculator.Schedule(BankLoan(), Calendar);
        Assert.Equal(60, schedule.Count);
        Assert.Equal(269_795.99m, schedule.Sum(r => r.Interest));
        Assert.Equal(12_829.53m, schedule[^1].Payment);
        Assert.All(schedule.Take(59), r => Assert.Equal(12_829.94m, r.Payment));
    }

    [Fact]
    public void CurrentBalance_AfterNineInstallments_MatchesStatement() =>
        Assert.Equal(451_113.44m, LoanCalculator.CurrentBalance(LoanCalculator.Schedule(BankLoan(9), Calendar), BankLoan(9)));

    [Fact]
    public void BankPayment_WithActualDays_HasNoOtherCharges()
    {
        var loan = BankLoan();
        loan.BankPayment = 12_829.94m;
        Assert.Equal(0m, LoanCalculator.ChargesPerPayment(loan));
    }

    [Fact]
    public void PeriodRateMethod_KeepsPreviousBehaviour()
    {
        var loan = BankLoan();
        loan.InterestMethod = LoanInterestMethod.PeriodRate;
        Assert.Equal(12_751.18m, LoanCalculator.Payment(loan));
        loan.BankPayment = 12_829.94m;
        Assert.Equal(78.76m, LoanCalculator.ChargesPerPayment(loan));
    }

    [Fact]
    public void AnnualRateForPayment_RecoversTheRate() =>
        Assert.Equal(18.2m, LoanCalculator.AnnualRateForPayment(BankLoan(), 12_829.94m));

    [Fact]
    public void Simulator_WithoutExtras_MatchesSchedule()
    {
        var sim = LoanSimulator.Simulate(BankLoan(), Calendar, [], ExtraPaymentStrategy.ReduceTerm);
        Assert.Equal(451_113.44m, sim.Rows[8].Balance);
        Assert.Equal(60, sim.Rows.Count);
    }

    [Fact]
    public void Prepayment_ReduceTerm_KeepsPaymentAndShortensLoan()
    {
        var prepayment = new LoanPrepayment { LoanId = 1, Amount = 100_000m, BeforeInstallment = 10, Strategy = ExtraPaymentStrategy.ReduceTerm };
        var schedule = LoanCalculator.Schedule(BankLoan(9), Calendar, prepayments: [prepayment]);
        Assert.Equal(351_113.44m, schedule[9].Balance + schedule[9].Principal);
        Assert.Equal(12_829.94m, schedule[9].Payment);
        Assert.True(schedule.Count < 60);
        Assert.True(schedule[^1].Payment <= 12_829.94m);
    }

    [Fact]
    public void Prepayment_ReducePayment_SolvesNewPaymentOverRemainingDates()
    {
        var prepayment = new LoanPrepayment { LoanId = 1, Amount = 100_000m, BeforeInstallment = 10, Strategy = ExtraPaymentStrategy.ReducePayment };
        var schedule = LoanCalculator.Schedule(BankLoan(9), Calendar, prepayments: [prepayment]);
        Assert.Equal(60, schedule.Count);
        Assert.True(schedule[9].Payment < 12_829.94m);
        Assert.Equal(0m, schedule[^1].Balance);
        Assert.True(schedule[^1].Payment <= schedule[9].Payment);
    }

    [Fact]
    public void Engine_SolvePaymentByDates_MatchesBank()
    {
        var result = LoanEngine.Calculate(new LoanEngineInput
        {
            Principal = 500_000m, TermMonths = 60, StartDate = new DateTime(2026, 3, 11),
            DayCountConvention = DayCountConvention.Days365Over360,
            RateSchedule = [new(1, 60, 18.2m)], SolvePaymentByDates = true
        });
        Assert.Equal(12_829.94m, result.Rows[0].BasePayment);
        Assert.Equal(451_113.44m, result.BalanceAfter(9));
        Assert.Equal(269_795.99m, result.Rows.Sum(r => r.InterestPaid));
    }

    // Estado de cuenta del 15/12/2026, con la cuota 9 pagada: "monto pendiente" RD$452,025.69.
    [Fact]
    public void PayoffAmount_FourDaysAfterInstallment9_MatchesBankApp()
    {
        var loan = BankLoan(9);
        var schedule = LoanCalculator.Schedule(loan, Calendar);
        var (interest, days, from) = LoanCalculator.AccruedInterest(loan, schedule, new DateTime(2026, 12, 15));
        Assert.Equal(new DateTime(2026, 12, 11), from);
        Assert.Equal(4, days);
        Assert.Equal(912.25m, interest);
        Assert.Equal(452_025.69m, LoanCalculator.PayoffAmount(loan, schedule, new DateTime(2026, 12, 15)));
    }

    [Fact]
    public void AccruedInterest_OnNextDueDate_EqualsInstallmentInterest()
    {
        var loan = BankLoan(9);
        var schedule = LoanCalculator.Schedule(loan, Calendar);
        Assert.Equal(7_069.95m, LoanCalculator.AccruedInterest(loan, schedule, new DateTime(2027, 1, 11)).Interest);
    }
}
