using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.Tests;

/// <summary>
/// Ejemplo del usuario: corte el día 1, pago el 26 (corrido si cae feriado o fin de semana).
/// Saldo al corte RD$16,000 y RD$10,000 consumidos después del corte → saldo actual RD$26,000.
/// Corte 01/12/2026 (martes) → pago 26/12/2026 (sábado) → lunes 28/12/2026. Hoy: 15/12/2026.
/// </summary>
public class CardPaymentExampleTests
{
    private static readonly BusinessCalendar Calendar = new([]);
    private static readonly DateTime Today = new(2026, 12, 15);

    private static CreditCard Card() => new() { Id = 1, CutoffDay = 1, PaymentDueDays = 25, LimitDop = 100_000 };

    private static CardTransaction Tx(DateTime date, decimal amount, TransactionType type) =>
        new() { CreditCardId = 1, Date = date, Amount = amount, Currency = Currency.DOP, Type = type };

    private static readonly CardTransaction[] Base =
    [
        Tx(new DateTime(2026, 11, 20), 16_000, TransactionType.Charge), // facturado en el corte del 01/12
        Tx(new DateTime(2026, 12, 5), 10_000, TransactionType.Charge)   // después del corte
    ];

    private static CurrencyBalance Dop(params CardTransaction[] payments) =>
        CardCalculator.Status(Card(), [.. Base, .. payments], Calendar, Today).Dop;

    private static CardTransaction Pay(int day, decimal amount) => Tx(new DateTime(2026, 12, day), amount, TransactionType.Payment);

    [Fact]
    public void Starting_Point()
    {
        var st = CardCalculator.Status(Card(), Base, Calendar, Today);
        Assert.Equal(new DateTime(2026, 12, 1), st.LastCycle.Cutoff);
        Assert.Equal(new DateTime(2026, 12, 28), st.LastCycle.PaymentDue);
        Assert.Equal(16_000, st.Dop.CutoffToShow);
        Assert.Equal(16_000, st.Dop.PendingFromCutoff);
        Assert.Equal(26_000, st.Dop.Current);
        Assert.Equal(CutoffPaymentState.Pending, st.Dop.CutoffState);
    }

    [Fact]
    public void Case1_PayingTheCutoff_LeavesCutoffAtZeroAndCurrentAt10000()
    {
        var b = Dop(Pay(15, 16_000));
        Assert.Equal(CutoffPaymentState.Paid, b.CutoffState);
        Assert.Equal(0, b.CutoffToShow);
        Assert.Equal(0, b.PendingFromCutoff);
        Assert.Equal(10_000, b.Current);
    }

    [Fact]
    public void Case2_PartialPayment_KeepsCutoffAt16000WithIndicator()
    {
        var b = Dop(Pay(10, 6_000));
        Assert.Equal(20_000, b.Current);
        Assert.Equal(16_000, b.CutoffToShow);
        Assert.Equal(CutoffPaymentState.Partial, b.CutoffState);
        Assert.Equal(6_000, b.PaidToCutoff);
        Assert.Equal(10_000, b.PendingFromCutoff);

        var st = CardCalculator.Status(Card(), [.. Base, Pay(10, 6_000)], Calendar, Today);
        Assert.True(st.IsPaymentDue); // el pago del corte sigue pendiente
    }

    [Fact]
    public void Case2_SeveralPartialPayments_AddUp()
    {
        var b = Dop(Pay(10, 6_000), Pay(14, 4_000));
        Assert.Equal(10_000, b.PaidToCutoff);
        Assert.Equal(6_000, b.PendingFromCutoff);
        Assert.Equal(16_000, b.Current);
    }

    [Fact]
    public void Case3_CannotPayMoreThanCurrentBalance()
    {
        var b = Dop();
        Assert.Equal(26_000, b.MaxPayment);
        Assert.Null(CardCalculator.PaymentLimitError(b, 16_000));
        Assert.Null(CardCalculator.PaymentLimitError(b, 26_000));
        Assert.NotNull(CardCalculator.PaymentLimitError(b, 26_000.01m));
    }

    [Fact]
    public void Case3_AfterPartialPayment_LimitIsTheRemainingDebt()
    {
        var b = Dop(Pay(10, 6_000));
        Assert.Null(CardCalculator.PaymentLimitError(b, 20_000));
        Assert.NotNull(CardCalculator.PaymentLimitError(b, 20_001));
    }

    [Fact]
    public void Case3_NothingOwed_RejectsAnyPayment()
    {
        var b = Dop(Pay(15, 26_000));
        Assert.Equal(0, b.Current);
        Assert.NotNull(CardCalculator.PaymentLimitError(b, 1));
    }

    [Fact]
    public void Case3_MinimumCannotExceedCutoffBalance()
    {
        var b = Dop();
        Assert.Null(CardCalculator.PaymentLimitError(b, 1_500, minimum: 1_500));
        Assert.NotNull(CardCalculator.PaymentLimitError(b, 17_000, minimum: 17_000));
    }
}
