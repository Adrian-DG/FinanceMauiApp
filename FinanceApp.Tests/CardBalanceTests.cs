using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.Tests;

/// <summary>
/// Saldo actual y saldo al corte de una tarjeta con consumos y pagos antes y después del corte.
/// Tarjeta que corta el día 10 y vence 20 días después: corte 10/12/2026 → pago 30/12/2026;
/// próximo corte 10/01/2027 (domingo: el corte no se mueve) → pago 30/01/2027 (sábado) → lunes 01/02/2027.
/// </summary>
public class CardBalanceTests
{
    private static readonly BusinessCalendar Calendar = new([]);
    private static readonly DateTime Today = new(2026, 12, 15);
    private static readonly DateTime LastCutoff = new(2026, 12, 10);

    private static CreditCard Card() => new() { Id = 1, CutoffDay = 10, PaymentDueDays = 20, LimitDop = 50_000, LimitUsd = 1_000 };

    private static CardTransaction Charge(int month, int day, decimal amount, Currency cur = Currency.DOP) =>
        new() { CreditCardId = 1, Date = new DateTime(month == 1 ? 2027 : 2026, month, day), Amount = amount, Currency = cur, Type = TransactionType.Charge };

    private static CardTransaction Payment(int month, int day, decimal amount, Currency cur = Currency.DOP) =>
        new() { CreditCardId = 1, Date = new DateTime(month == 1 ? 2027 : 2026, month, day), Amount = amount, Currency = cur, Type = TransactionType.Payment };

    private static CardStatus Status(params CardTransaction[] txs) => CardCalculator.Status(Card(), txs, Calendar, Today);

    private static decimal NextPayment(CardStatus st, IEnumerable<CardTransaction> txs, Currency cur = Currency.DOP) =>
        CardCalculator.PaymentForCycle(st.NextCycle, st, cur, txs);

    [Fact]
    public void Cycles_AreTheExpectedDates()
    {
        var st = Status();
        Assert.Equal(LastCutoff, st.LastCycle.Cutoff);
        Assert.Equal(new DateTime(2026, 12, 30), st.LastCycle.PaymentDue);
        Assert.Equal(new DateTime(2027, 1, 10), st.NextCycle.Cutoff);
        Assert.Equal(new DateTime(2027, 2, 1), st.NextCycle.PaymentDue);
    }

    [Fact]
    public void ChargeAfterCutoff_GoesToCurrentButNotToCutoff()
    {
        var st = Status(Charge(12, 1, 1_000), Charge(12, 12, 300));
        Assert.Equal(1_300, st.Dop.Current);
        Assert.Equal(1_000, st.Dop.AtCutoff);
        Assert.Equal(1_000, st.Dop.PendingFromCutoff);
    }

    [Fact]
    public void ChargeOnCutoffDay_IsBilledInThatCutoff()
    {
        var st = Status(Charge(12, 10, 500));
        Assert.Equal(500, st.Dop.AtCutoff);
        Assert.Equal(500, st.Dop.PendingFromCutoff);
    }

    [Fact]
    public void PartialPaymentAfterCutoff_ReducesCurrentAndPending()
    {
        var st = Status(Charge(12, 1, 1_000), Charge(12, 12, 300), Payment(12, 14, 400));
        Assert.Equal(900, st.Dop.Current);
        Assert.Equal(1_000, st.Dop.AtCutoff); // lo facturado no cambia
        Assert.Equal(600, st.Dop.PendingFromCutoff);
        Assert.True(st.IsPaymentDue);
    }

    [Fact]
    public void PaymentLargerThanCutoff_ClearsPendingAndRestGoesToNextStatement()
    {
        CardTransaction[] txs = [Charge(12, 1, 1_000), Charge(12, 12, 300), Payment(12, 14, 1_100)];
        var st = Status(txs);
        Assert.Equal(200, st.Dop.Current);
        Assert.Equal(0, st.Dop.PendingFromCutoff);
        Assert.Equal(200, NextPayment(st, txs)); // 300 nuevos − 100 pagados de más
        Assert.False(st.HasPendingStatement);
    }

    [Fact]
    public void PaymentBeforeCutoff_ReducesTheCutoffBalance()
    {
        var st = Status(Charge(11, 20, 1_000), Payment(12, 5, 400), Charge(12, 12, 300));
        Assert.Equal(600, st.Dop.AtCutoff);
        Assert.Equal(600, st.Dop.PendingFromCutoff);
        Assert.Equal(900, st.Dop.Current);
    }

    [Fact]
    public void UnpaidPreviousStatement_IsCarriedIntoTheCutoff()
    {
        // Corte de noviembre: 1,000; se pagaron 600 en noviembre y se consumieron 500 antes del corte de diciembre.
        var st = Status(Charge(11, 5, 1_000), Payment(11, 25, 600), Charge(11, 28, 500));
        Assert.Equal(900, st.Dop.AtCutoff);
        Assert.Equal(900, st.Dop.PendingFromCutoff);
    }

    [Fact]
    public void FullPayment_LeavesOnlyChargesAfterCutoff()
    {
        CardTransaction[] txs = [Charge(12, 1, 1_000), Charge(12, 12, 300), Payment(12, 14, 1_000)];
        var st = Status(txs);
        Assert.Equal(300, st.Dop.Current);
        Assert.Equal(0, st.Dop.PendingFromCutoff);
        Assert.Equal(0, CardCalculator.PaymentForCycle(st.LastCycle, st, Currency.DOP, txs));
        Assert.Equal(300, NextPayment(st, txs));
    }

    [Fact]
    public void NextPayment_DiscountsCreditBalanceFromBeforeCutoff()
    {
        // Pagó de más antes del corte (saldo a favor de 200) y luego consumió 300: el próximo pago es 100.
        CardTransaction[] txs = [Charge(11, 20, 500), Payment(12, 1, 700), Charge(12, 12, 300)];
        var st = Status(txs);
        Assert.Equal(-200, st.Dop.AtCutoff);
        Assert.Equal(0, st.Dop.PendingFromCutoff);
        Assert.Equal(100, st.Dop.Current);
        Assert.Equal(100, NextPayment(st, txs));
    }

    [Fact]
    public void NextPayment_IgnoresChargesAfterTheNextCutoff()
    {
        CardTransaction[] txs = [Charge(12, 12, 300), Charge(1, 15, 900)];
        var st = Status(txs);
        Assert.Equal(300, NextPayment(st, txs));
    }

    [Fact]
    public void PaymentAfterCutoff_PaysTheStatementFirst()
    {
        // Paga 1,200 con 1,000 al corte pendientes y 500 consumidos después: quedan 300 para el próximo corte.
        CardTransaction[] txs = [Charge(12, 1, 1_000), Charge(12, 12, 500), Payment(12, 14, 1_200)];
        var st = Status(txs);
        Assert.Equal(0, st.Dop.PendingFromCutoff);
        Assert.Equal(300, st.Dop.Current);
        Assert.Equal(300, NextPayment(st, txs));
    }

    [Fact]
    public void Currencies_AreIndependent()
    {
        CardTransaction[] txs = [Charge(12, 1, 1_000), Charge(12, 2, 50, Currency.USD), Charge(12, 12, 20, Currency.USD), Payment(12, 14, 50, Currency.USD)];
        var st = Status(txs);
        Assert.Equal(1_000, st.Dop.PendingFromCutoff);
        Assert.Equal(50, st.Usd.AtCutoff);
        Assert.Equal(0, st.Usd.PendingFromCutoff);
        Assert.Equal(20, st.Usd.Current);
        Assert.Equal(980, st.Usd.Available);
        Assert.Equal(20, NextPayment(st, txs, Currency.USD));
    }

    [Fact]
    public void InstallmentBilledAtCutoff_CountsInCutoffBalance()
    {
        var plan = new CardInstallment { Id = 7, CreditCardId = 1, Amount = 1_200, Installments = 12, PurchaseDate = new DateTime(2026, 11, 1), Currency = Currency.DOP };
        var ledger = CardLedger.Build(Card(), [Charge(12, 12, 100)], [plan], Calendar, Today);
        // Cuotas facturadas en los cortes del 10/11 y 10/12.
        Assert.Equal(200, ledger.Status.Dop.AtCutoff);
        Assert.Equal(300, ledger.Status.Dop.Current);
        // El próximo pago incluye el consumo nuevo y la cuota del próximo corte.
        var txs = InstallmentCalculator.WithInstallments(Card(), [Charge(12, 12, 100)], [plan], Calendar, ledger.Status.NextCycle.Cutoff);
        Assert.Equal(200, NextPayment(ledger.Status, txs));
    }

    [Fact]
    public void UpcomingPayment_MovesToNextCycleOncePaid()
    {
        var pending = Status(Charge(12, 1, 1_000));
        Assert.Equal(new DateTime(2026, 12, 30), pending.UpcomingPayment);

        var paid = Status(Charge(12, 1, 1_000), Payment(12, 14, 1_000));
        Assert.Equal(new DateTime(2027, 2, 1), paid.UpcomingPayment);
        Assert.False(paid.IsPaymentDue);
    }

    [Fact]
    public void Overdue_WhenStatementIsUnpaidAfterDueDate()
    {
        var txs = new[] { Charge(12, 1, 1_000) };
        var st = CardCalculator.Status(Card(), txs, Calendar, new DateTime(2027, 1, 4));
        Assert.True(st.IsOverdue);
        Assert.False(st.IsPaymentDue);
        Assert.Equal(new DateTime(2026, 12, 30), st.UpcomingPayment);

        var paid = CardCalculator.Status(Card(), [.. txs, Payment(12, 29, 1_000)], Calendar, new DateTime(2027, 1, 4));
        Assert.False(paid.IsOverdue);
    }

    // ------------------------------------------------------------ Saldo inicial al registrar la tarjeta

    [Fact]
    public void Opening_OnCutoffDay_ChargesSinceCutoffDoNotJoinTheCutoff()
    {
        var txs = CardCalculator.OpeningTransactions(1, LastCutoff, LastCutoff, (1_000, 1_200), (0, 0));
        var st = CardCalculator.Status(Card(), txs, Calendar, LastCutoff);
        Assert.Equal(1_000, st.Dop.AtCutoff);
        Assert.Equal(1_000, st.Dop.PendingFromCutoff);
        Assert.Equal(1_200, st.Dop.Current);
    }

    [Fact]
    public void Opening_OnCutoffDay_PaymentsSinceCutoffReducePendingNotCutoff()
    {
        var txs = CardCalculator.OpeningTransactions(1, LastCutoff, LastCutoff, (1_000, 700), (0, 0));
        var st = CardCalculator.Status(Card(), txs, Calendar, LastCutoff);
        Assert.Equal(1_000, st.Dop.AtCutoff);
        Assert.Equal(700, st.Dop.PendingFromCutoff);
        Assert.Equal(700, st.Dop.Current);
    }

    [Fact]
    public void Opening_AfterCutoff_KeepsBothBalances()
    {
        var txs = CardCalculator.OpeningTransactions(1, LastCutoff, Today, (1_000, 1_500), (40, 10));
        var st = CardCalculator.Status(Card(), txs, Calendar, Today);
        Assert.Equal(1_000, st.Dop.AtCutoff);
        Assert.Equal(1_500, st.Dop.Current);
        Assert.Equal(40, st.Usd.AtCutoff);
        Assert.Equal(10, st.Usd.PendingFromCutoff);
        Assert.Equal(10, st.Usd.Current);
    }

    // ------------------------------------------------------------ El corte no se mueve; el pago sí

    [Fact]
    public void Cutoff_OnWeekend_DoesNotMove_OnlyPaymentDoes()
    {
        // Corte día 31: el 31/01/2026 es sábado y se mantiene. Pago a 21 días: 21/02 (sábado) → lunes 23/02.
        var card = new CreditCard { CutoffDay = 31, PaymentDueDays = 21 };
        var (last, next) = CardCalculator.Cycles(card, new DateTime(2026, 2, 1), Calendar);
        Assert.Equal(new DateTime(2026, 1, 31), last.Cutoff);
        Assert.Equal(new DateTime(2026, 2, 23), last.PaymentDue);
        Assert.Equal(new DateTime(2026, 2, 28), next.Cutoff); // febrero: último día del mes
    }

    [Fact]
    public void Cutoff_IgnoresStoredCutoffAdjustment()
    {
        // Tarjetas guardadas antes con "ajuste del corte": el corte se queda en su día.
        var card = new CreditCard { CutoffDay = 1, PaymentDueDays = 20, CutoffAdjustment = DateAdjustment.PreviousBusinessDay };
        var (last, next) = CardCalculator.Cycles(card, new DateTime(2026, 1, 31), Calendar);
        Assert.Equal(new DateTime(2026, 1, 1), last.Cutoff);
        Assert.Equal(new DateTime(2026, 2, 1), next.Cutoff); // domingo, no se corre al viernes 30/01
    }

    [Fact]
    public void Cutoff_OnHoliday_DoesNotMove()
    {
        var cal = new BusinessCalendar([new Holiday { Date = new DateTime(2026, 12, 10) }]);
        var st = CardCalculator.Status(Card(), [Charge(12, 10, 500)], cal, Today);
        Assert.Equal(LastCutoff, st.LastCycle.Cutoff);
        Assert.Equal(500, st.Dop.AtCutoff);
    }

    [Fact]
    public void PaymentDueFor_UsesTheFixedCutoff()
    {
        var card = new CreditCard { CutoffDay = 1, PaymentDueDays = 20 };
        // Consumo del 31/01/2026 → corte del 01/02 (domingo) → pago 21/02 (sábado) → lunes 23/02.
        Assert.Equal(new DateTime(2026, 2, 23), CardCalculator.PaymentDueFor(card, new DateTime(2026, 1, 31), Calendar));
        // Consumo del mismo día del corte: entra en ese corte.
        Assert.Equal(new DateTime(2026, 2, 23), CardCalculator.PaymentDueFor(card, new DateTime(2026, 2, 1), Calendar));
    }

    [Fact]
    public void Cycles_AreConsistentEveryDayOfTheYear()
    {
        foreach (var day in new[] { 1, 15, 28, 30, 31 })
        {
            var card = new CreditCard { CutoffDay = day, PaymentDueDays = 20 };
            for (var d = new DateTime(2026, 1, 1); d < new DateTime(2027, 1, 1); d = d.AddDays(1))
            {
                var (last, next) = CardCalculator.Cycles(card, d, Calendar);
                Assert.True(last.Cutoff <= d, $"día {day}: último corte {last.Cutoff:d} > {d:d}");
                Assert.True(next.Cutoff > d, $"día {day}: próximo corte {next.Cutoff:d} ≤ {d:d}");
                Assert.Equal(Math.Min(day, DateTime.DaysInMonth(last.Cutoff.Year, last.Cutoff.Month)), last.Cutoff.Day);
                Assert.True(last.PaymentDue.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
            }
        }
    }
}
