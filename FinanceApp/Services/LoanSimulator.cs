using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>Tipo de abono extraordinario.</summary>
public enum ExtraPaymentType
{
    /// <summary>Reduce el capital: baja los intereses futuros y acorta el plazo o la cuota.</summary>
    Capital = 0,
    /// <summary>Cubre por adelantado los intereses de las próximas cuotas: no reduce la deuda, solo adelanta pagos.</summary>
    Interest = 1
}

/// <summary>Qué hacer con la deuda tras un abono a capital.</summary>
public enum ExtraPaymentStrategy
{
    /// <summary>Mantener la cuota y terminar antes.</summary>
    ReduceTerm = 0,
    /// <summary>Mantener el plazo y pagar una cuota menor.</summary>
    ReducePayment = 1
}

/// <summary>
/// Abono extraordinario: se paga junto con la cuota <see cref="AtInstallment"/> y se aplica después de ella.
/// Si <see cref="EveryInstallments"/> &gt; 0 se repite cada esa cantidad de cuotas hasta saldar.
/// </summary>
public record ExtraPayment(ExtraPaymentType Type, decimal Amount, int AtInstallment, int EveryInstallments = 0)
{
    public bool AppliesAt(int installment) =>
        installment == AtInstallment
        || (EveryInstallments > 0 && installment > AtInstallment && (installment - AtInstallment) % EveryInstallments == 0);
}

public record SimulatedRow(int Number, DateTime Date, decimal Payment, decimal Interest, decimal Principal, decimal Balance)
{
    public decimal AnnualRate { get; init; }
    public bool IsPaid { get; init; }
    /// <summary>Abono a capital aplicado después de esta cuota.</summary>
    public decimal ExtraCapital { get; init; }
    /// <summary>Abono a intereses aplicado después de esta cuota.</summary>
    public decimal ExtraInterest { get; init; }
    /// <summary>Intereses de esta cuota cubiertos por abonos a intereses anteriores (se restan de lo que se paga).</summary>
    public decimal InterestCovered { get; init; }
    /// <summary>Lo que se paga en la fecha de la cuota.</summary>
    public decimal AmountDue => Payment - InterestCovered;
}

public class SimulationResult
{
    public List<SimulatedRow> Rows { get; init; } = [];
    /// <summary>Primera cuota pendiente (desde donde se mide el efecto); 0 si el préstamo está saldado.</summary>
    public int FirstPending { get; init; }

    private IEnumerable<SimulatedRow> Pending => Rows.Where(r => r.Number >= FirstPending && FirstPending > 0);

    public int RemainingInstallments => Pending.Count();
    public DateTime? EndDate => Rows.LastOrDefault()?.Date;
    /// <summary>Intereses que faltan por pagar desde la primera cuota pendiente.</summary>
    public decimal RemainingInterest => Pending.Sum(r => r.Interest);
    /// <summary>Todo lo que falta por desembolsar (cuotas + abonos).</summary>
    public decimal RemainingOutlay => Pending.Sum(r => r.AmountDue + r.ExtraCapital + r.ExtraInterest);
    public decimal TotalExtra => Rows.Sum(r => r.ExtraCapital + r.ExtraInterest);
    public decimal NextPayment => Pending.FirstOrDefault()?.Payment ?? 0;
    /// <summary>Cuota regular después del último abono a capital (la que quedaría pagando).</summary>
    public decimal PaymentAfterExtras
    {
        get
        {
            var lastExtra = Rows.LastOrDefault(r => r.ExtraCapital > 0);
            if (lastExtra is null) return NextPayment;
            // Primera cuota después del último abono (0 si el abono saldó el préstamo).
            return Rows.FirstOrDefault(r => r.Number > lastExtra.Number)?.Payment ?? 0;
        }
    }
}

/// <summary>Simula abonos extraordinarios sobre un préstamo (sistema francés, con tasa variable).</summary>
public static class LoanSimulator
{
    /// <param name="isPaid">Cuotas ya pagadas (número, fecha), como en <see cref="LoanCalculator.Schedule"/>.</param>
    /// <param name="actual">Abonos ya realizados (se aplican antes de su cuota, con su propia estrategia).</param>
    public static SimulationResult Simulate(Loan loan, BusinessCalendar cal, IEnumerable<ExtraPayment> extras,
        ExtraPaymentStrategy strategy, Func<int, DateTime, bool>? isPaid = null, IEnumerable<LoanPrepayment>? actual = null)
    {
        isPaid ??= loan.PaidInstallments is { } k ? (n, _) => n <= k : (_, d) => d.Date < DateTime.Today;
        var extraList = extras.Where(e => e.Amount > 0).ToList();
        var done = (actual ?? []).Where(p => p.LoanId == loan.Id && p.Amount > 0).ToList();
        var dates = LoanCalculator.PaymentDates(loan, cal).ToList();
        var n = dates.Count;
        var plan = new LoanPlan(loan);

        var rows = new List<SimulatedRow>();
        var balance = loan.Principal;
        var remaining = n;          // cuotas que faltan en el plan vigente
        decimal payment = 0;
        decimal? currentAnnual = null;
        decimal interestCredit = 0; // abonos a intereses aún no consumidos

        for (var i = 1; i <= n && balance > 0; i++)
        {
            var annual = LoanCalculator.AnnualRateAt(loan, i);
            if (currentAnnual != annual)
            {
                payment = plan.PaymentFor(i, balance, annual, remaining);
                currentAnnual = annual;
            }

            // Abonos ya realizados antes de esta cuota (forman parte del plan actual).
            foreach (var p in done.Where(p => p.BeforeInstallment == i))
            {
                balance -= Math.Min(p.Amount, balance);
                if (balance <= 0 || remaining <= 0) continue;
                if (p.Strategy == ExtraPaymentStrategy.ReducePayment)
                    payment = plan.PaymentFor(i, balance, annual, remaining);
                else
                    remaining = Math.Max(1, Math.Min(remaining, plan.Nper(i, balance, annual, payment)));
            }
            if (balance <= 0) break;

            var interest = plan.Interest(i, balance, annual);
            var principal = payment - interest;
            if (remaining <= 1 || principal >= balance) principal = balance;
            var pay = principal + interest;
            balance -= principal;
            remaining--;

            var covered = Math.Min(interestCredit, interest);
            interestCredit -= covered;

            // Abonos pagados junto con esta cuota.
            decimal extraCapital = 0, extraInterest = 0;
            foreach (var e in extraList.Where(e => e.AppliesAt(i)))
            {
                if (e.Type == ExtraPaymentType.Capital)
                {
                    var applied = Math.Min(e.Amount, balance - extraCapital);
                    extraCapital += Math.Max(0, applied);
                }
                else
                    extraInterest += e.Amount;
            }
            balance -= extraCapital;
            interestCredit += extraInterest;

            if (extraCapital > 0 && balance > 0 && remaining > 0)
            {
                // El abono se paga junto con la cuota i: el nuevo plan empieza en la siguiente.
                if (strategy == ExtraPaymentStrategy.ReducePayment)
                    payment = plan.PaymentFor(i + 1, balance, annual, remaining);
                else
                    remaining = Math.Max(1, Math.Min(remaining, plan.Nper(i + 1, balance, annual, payment)));
            }

            rows.Add(new SimulatedRow(i, dates[i - 1], pay, interest, principal, Math.Max(0, balance))
            {
                AnnualRate = annual,
                IsPaid = isPaid(i, dates[i - 1]),
                ExtraCapital = extraCapital,
                ExtraInterest = extraInterest,
                InterestCovered = covered
            });
        }

        var firstPending = rows.FirstOrDefault(r => !r.IsPaid)?.Number ?? 0;
        return new SimulationResult { Rows = rows, FirstPending = firstPending };
    }

    /// <summary>Número de cuotas necesarias para saldar <paramref name="balance"/> con una cuota fija.</summary>
    public static int Nper(decimal balance, decimal periodRate, decimal payment)
    {
        if (balance <= 0) return 0;
        if (payment <= 0) return int.MaxValue;
        if (periodRate == 0) return (int)Math.Ceiling(balance / payment);
        var r = (double)periodRate;
        var x = 1 - (double)balance * r / (double)payment;
        if (x <= 0) return int.MaxValue; // la cuota no cubre los intereses
        var periods = -Math.Log(x) / Math.Log(1 + r);
        var k = (int)Math.Ceiling(periods - 1e-9);
        // La cuota está redondeada a centavos: si con una cuota menos la diferencia es de un centavo, alcanza.
        if (k > 1 && LoanCalculator.Pmt(balance, periodRate, k - 1) <= payment + 0.01m)
            k--;
        return k;
    }
}
