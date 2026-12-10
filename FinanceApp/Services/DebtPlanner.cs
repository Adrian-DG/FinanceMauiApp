using FinanceApp.Models;

namespace FinanceApp.Services;

public enum DebtKind { Loan, Card, Debt }

public enum PayoffMethod
{
    Avalanche = 0, // Mayor tasa primero (paga menos intereses)
    Snowball = 1   // Menor saldo primero (victorias rápidas)
}

/// <summary>Una deuda a incluir en el plan, con montos en RD$.</summary>
public class DebtInput
{
    public DebtKind Kind { get; init; }
    public int Id { get; init; }
    /// <summary>Moneda de la tarjeta (las de doble saldo aparecen dos veces).</summary>
    public Currency Currency { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Balance { get; init; }
    /// <summary>Tasa anual en %.</summary>
    public decimal AnnualRate { get; set; }
    /// <summary>Pago mínimo mensual.</summary>
    public decimal MinPayment { get; set; }
    /// <summary>El pago mínimo es una estimación (no se conoce el real).</summary>
    public bool MinIsEstimated { get; init; }
    public bool RateIsMissing => AnnualRate <= 0 && Kind == DebtKind.Card;
}

public record DebtPayoff(DebtInput Debt, int? Month, decimal Interest, int Order);

public record DebtPlan(PayoffMethod? Method, decimal Extra, int? Months, decimal TotalInterest, decimal TotalPaid, IReadOnlyList<DebtPayoff> Payoffs)
{
    /// <summary>Todas las deudas se terminan de pagar dentro del límite de la simulación.</summary>
    public bool PaysOff => Months is not null;
}

/// <summary>Simulación mes a mes del pago de deudas por avalancha o bola de nieve.</summary>
public static class DebtPlanner
{
    public const int MaxMonths = 600;

    /// <summary>
    /// Cada mes: se cobran intereses, se paga el mínimo de cada deuda y lo que sobra del presupuesto
    /// (mínimos + <paramref name="extra"/>) va a la deuda prioritaria. Al saldar una deuda, su mínimo
    /// pasa a la siguiente. Con <paramref name="method"/> null se pagan solo los mínimos, sin pasar nada.
    /// </summary>
    public static DebtPlan Simulate(IReadOnlyList<DebtInput> debts, PayoffMethod? method, decimal extra)
    {
        var n = debts.Count;
        var balance = debts.Select(d => Math.Max(0, d.Balance)).ToArray();
        var rate = debts.Select(d => d.AnnualRate / 100m / 12m).ToArray();
        var interest = new decimal[n];
        var paidOff = new int?[n];
        var order = new List<int>();
        decimal totalPaid = 0;
        var budget = debts.Where((d, i) => balance[i] > 0).Sum(d => d.MinPayment) + (method is null ? 0 : extra);

        for (var i = 0; i < n; i++)
            if (balance[i] <= 0) paidOff[i] = 0;

        var month = 0;
        while (month < MaxMonths && balance.Any(b => b > 0.005m))
        {
            month++;
            for (var i = 0; i < n; i++)
            {
                if (balance[i] <= 0) continue;
                var it = Math.Round(balance[i] * rate[i], 2);
                balance[i] += it;
                interest[i] += it;
            }

            var available = budget;
            for (var i = 0; i < n; i++)
            {
                if (balance[i] <= 0) continue;
                var p = Math.Min(debts[i].MinPayment, balance[i]);
                balance[i] -= p;
                available -= p;
                totalPaid += p;
            }

            if (method is not null)
            {
                foreach (var i in Priority(debts, balance, method.Value))
                {
                    if (available <= 0) break;
                    var p = Math.Min(available, balance[i]);
                    balance[i] -= p;
                    available -= p;
                    totalPaid += p;
                }
            }

            for (var i = 0; i < n; i++)
                if (paidOff[i] is null && balance[i] <= 0.005m)
                {
                    balance[i] = 0;
                    paidOff[i] = month;
                    order.Add(i);
                }
        }

        var payoffs = debts.Select((d, i) => new DebtPayoff(d, paidOff[i], interest[i], order.IndexOf(i) + 1)).ToList();
        // Orden de prioridad para mostrar: las saldadas por orden de pago y luego las que no se terminan.
        var ordered = payoffs.OrderBy(p => p.Month ?? int.MaxValue).ThenBy(p => p.Debt.Name).ToList();
        var months = paidOff.All(p => p is not null) ? paidOff.Max() ?? 0 : (int?)null;
        return new DebtPlan(method, method is null ? 0 : extra, months, interest.Sum(), totalPaid, ordered);
    }

    private static IEnumerable<int> Priority(IReadOnlyList<DebtInput> debts, decimal[] balance, PayoffMethod method)
    {
        var active = Enumerable.Range(0, debts.Count).Where(i => balance[i] > 0);
        return method == PayoffMethod.Avalanche
            ? active.OrderByDescending(i => debts[i].AnnualRate).ThenBy(i => balance[i])
            : active.OrderBy(i => balance[i]).ThenByDescending(i => debts[i].AnnualRate);
    }

    /// <summary>Pago mínimo estimado de una tarjeta cuando no se conoce: 5 % del saldo (mínimo RD$ 500 o US$ 10).</summary>
    public static decimal EstimatedCardMinimum(decimal balance, Currency c) =>
        Math.Min(balance, Math.Max(Math.Round(balance * 0.05m, 2), c == Currency.USD ? 10 : 500));
}

/// <summary>Reúne préstamos, tarjetas y deudas "yo debo" para la estrategia de pago.</summary>
public class DebtPlannerService(Database db, PlanningService planning)
{
    /// <summary>Deudas con saldo pendiente, en su moneda original.</summary>
    public async Task<List<DebtInput>> GetDebtsAsync()
    {
        var result = new List<DebtInput>();
        var cal = await planning.GetCalendarAsync();

        foreach (var loan in await db.GetAllAsync<Loan>())
        {
            var schedule = LoanCalculator.Schedule(loan, cal, await planning.GetLoanPaidPredicateAsync(loan));
            var balance = LoanCalculator.CurrentBalance(schedule, loan);
            if (balance <= 0) continue;
            var payment = LoanCalculator.CurrentPayment(schedule, loan) * (loan.Frequency == LoanFrequency.SemiMonthly ? 2 : 1);
            // Tasa vigente: la de la próxima cuota pendiente (cambia en préstamos de tasa variable).
            var rate = schedule.FirstOrDefault(r => !r.IsPaid)?.AnnualRate ?? loan.AnnualRate;
            result.Add(new DebtInput
            {
                Kind = DebtKind.Loan, Id = loan.Id, Currency = loan.Currency, Name = loan.Name,
                Balance = balance, AnnualRate = rate, MinPayment = payment
            });
        }

        foreach (var card in await db.GetAllAsync<CreditCard>())
        {
            var ledger = await planning.GetCardLedgerAsync(card, cal);
            foreach (var (cur, bal, min) in new[]
                     {
                         (Currency.DOP, ledger.Status.Dop.Current, card.MinimumPaymentDop),
                         (Currency.USD, ledger.Status.Usd.Current, card.MinimumPaymentUsd)
                     })
            {
                if (bal <= 0) continue;
                result.Add(new DebtInput
                {
                    Kind = DebtKind.Card, Id = card.Id, Currency = cur,
                    Name = card + (card.IsDualCurrency ? $" ({Money.Symbol(cur)})" : ""),
                    Balance = bal, AnnualRate = card.AnnualRate,
                    MinPayment = min > 0 ? Math.Min(min, bal) : DebtPlanner.EstimatedCardMinimum(bal, cur),
                    MinIsEstimated = min <= 0
                });
            }
        }

        foreach (var debt in (await db.GetAllAsync<Debt>()).Where(d => d.Direction == DebtDirection.IOwe))
        {
            var balance = await planning.GetDebtBalanceAsync(debt);
            if (balance <= 0) continue;
            var min = debt.InstallmentAmount > 0 ? debt.InstallmentAmount
                : debt.DueDate is { } due ? Math.Ceiling(balance / GoalCalculator.MonthsLeft(DateTime.Today, due))
                : 0;
            result.Add(new DebtInput
            {
                Kind = DebtKind.Debt, Id = debt.Id, Currency = debt.Currency, Name = debt.Name,
                Balance = balance, AnnualRate = debt.AnnualRate, MinPayment = Math.Min(min, balance),
                MinIsEstimated = debt.InstallmentAmount <= 0
            });
        }
        return result;
    }

    /// <summary>Guarda la tasa indicada en las tarjetas y deudas (los préstamos tienen la suya).</summary>
    public async Task SaveRatesAsync(IEnumerable<DebtInput> debts)
    {
        foreach (var d in debts)
        {
            if (d.Kind == DebtKind.Card && await db.GetAsync<CreditCard>(d.Id) is { } card && card.AnnualRate != d.AnnualRate)
            {
                card.AnnualRate = d.AnnualRate;
                await db.SaveAsync(card);
            }
            else if (d.Kind == DebtKind.Debt && await db.GetAsync<Debt>(d.Id) is { } debt && debt.AnnualRate != d.AnnualRate)
            {
                debt.AnnualRate = d.AnnualRate;
                await db.SaveAsync(debt);
            }
        }
    }
}
