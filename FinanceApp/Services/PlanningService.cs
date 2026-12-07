using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>
/// Algo programado que aún no se ha confirmado: ocurrencia de un ingreso/gasto recurrente,
/// cuota de préstamo, pago de tarjeta o movimiento registrado como pendiente.
/// </summary>
public class ScheduledItem
{
    public RecurringKind Kind { get; init; }
    public int ItemId { get; init; }
    /// <summary>Id del movimiento pendiente (solo para movimientos manuales).</summary>
    public int MovementId { get; init; }
    public DateTime Date { get; init; }
    public string Concept { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public Currency Currency { get; init; }
    /// <summary>Positivo = entrada, negativo = salida.</summary>
    public decimal Amount { get; set; }
    public int AccountId { get; init; }
    public int CategoryId { get; init; }
    public int ReminderDaysBefore { get; init; } = -1;

    public bool IsOverdue => Date.Date < DateTime.Today;
    public bool IsIncome => Amount >= 0;
    public bool IsManual => Kind == RecurringKind.None;
    public string DateText => Money.Date(Date);
    public string AmountText => (Amount >= 0 ? "+" : "−") + Money.Format(Math.Abs(Amount), Currency);
    public string KindText => Kind switch
    {
        RecurringKind.Income => "Ingreso",
        RecurringKind.Expense => "Gasto",
        RecurringKind.Loan => "Préstamo",
        RecurringKind.Card => "Tarjeta",
        _ => "Pendiente"
    };

    public string WhenText
    {
        get
        {
            var days = (Date.Date - DateTime.Today).Days;
            return days switch
            {
                < -1 => $"Vencido hace {-days} días",
                -1 => "Venció ayer",
                0 => "Hoy",
                1 => "Mañana",
                _ => $"En {days} días · {Money.ShortDate(Date)}"
            };
        }
    }
}

public class CurrencyProjection
{
    public Currency Currency { get; init; }
    public decimal Balance { get; set; }
    public decimal Incomes { get; set; }
    public decimal Expenses { get; set; }
    public decimal Loans { get; set; }
    public decimal Cards { get; set; }
    public decimal Available => Balance + Incomes - Expenses - Loans - Cards;
}

public class Projection
{
    public DateTime Horizon { get; init; }
    public CurrencyProjection Dop { get; } = new() { Currency = Currency.DOP };
    public CurrencyProjection Usd { get; } = new() { Currency = Currency.USD };
    public List<ScheduledItem> Items { get; } = [];

    public CurrencyProjection For(Currency c) => c == Currency.USD ? Usd : Dop;

    public decimal AvailableDop => Dop.Available + Money.ToDop(Usd.Available, Currency.USD);
    public decimal BalanceDop => Dop.Balance + Money.ToDop(Usd.Balance, Currency.USD);
}

/// <summary>Saldos de cuentas, ocurrencias pendientes, proyección del disponible y confirmaciones.</summary>
public class PlanningService(Database db)
{
    /// <summary>Días hacia atrás en que se buscan ocurrencias no confirmadas.</summary>
    public const int LookbackDays = 31;

    public static DateTime PendingSince => DateTime.Today.AddDays(-LookbackDays);

    public async Task<BusinessCalendar> GetCalendarAsync() => new(await db.GetAllAsync<Holiday>());

    // ---------------------------------------------------------------- Saldos

    /// <summary>Efecto de un movimiento sobre cada cuenta.</summary>
    public static IEnumerable<(int AccountId, decimal Delta)> Effects(AccountMovement m)
    {
        switch (m.Type)
        {
            case MovementType.Income:
                yield return (m.AccountId, m.Amount);
                break;
            case MovementType.Expense:
            case MovementType.CardPayment:
                yield return (m.AccountId, -m.Amount);
                break;
            case MovementType.Withdrawal:
            case MovementType.Transfer:
                yield return (m.AccountId, -(m.Amount + m.Fee));
                if (m.ToAccountId != 0)
                    yield return (m.ToAccountId, m.ToAmount != 0 ? m.ToAmount : m.Amount);
                break;
        }
    }

    /// <summary>Saldo actual (saldo inicial + movimientos confirmados) por cuenta.</summary>
    public async Task<Dictionary<int, decimal>> GetBalancesAsync()
    {
        var accounts = await db.GetAllAsync<SavingsAccount>();
        var result = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);
        foreach (var m in (await db.GetAllAsync<AccountMovement>()).Where(m => m.IsConfirmed))
            foreach (var (acc, delta) in Effects(m))
                if (result.ContainsKey(acc))
                    result[acc] += delta;
        return result;
    }

    // ---------------------------------------------------------------- Ocurrencias

    private static string Key(RecurringKind k, int id, DateTime d) => $"{(int)k}:{id}:{d:yyyyMMdd}";

    /// <summary>Ocurrencias ya confirmadas, registradas como pendientes u omitidas.</summary>
    private async Task<HashSet<string>> GetHandledAsync(List<AccountMovement> movements)
    {
        var handled = movements
            .Where(m => m.RecurringKind != RecurringKind.None && m.OccurrenceDate.HasValue)
            .Select(m => Key(m.RecurringKind, m.RecurringId, m.OccurrenceDate!.Value.Date))
            .ToHashSet();
        foreach (var s in await db.GetAllAsync<SkippedOccurrence>())
            handled.Add(Key(s.Kind, s.ItemId, s.Date.Date));
        return handled;
    }

    /// <summary>Fechas de cuotas de préstamo consideradas pagadas (confirmadas, omitidas o anteriores al seguimiento).</summary>
    public async Task<Func<DateTime, bool>> GetLoanPaidPredicateAsync(int loanId)
    {
        var handled = await GetHandledAsync(await db.GetAllAsync<AccountMovement>());
        var since = PendingSince;
        return d => d.Date < since || handled.Contains(Key(RecurringKind.Loan, loanId, d.Date));
    }

    /// <summary>Todo lo programado y no confirmado entre <paramref name="from"/> y <paramref name="to"/>.</summary>
    public async Task<List<ScheduledItem>> GetScheduledAsync(DateTime from, DateTime to)
    {
        from = from.Date;
        to = to.Date;
        var cal = await GetCalendarAsync();
        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id);
        var categories = await db.GetCategoryNamesAsync();
        var movements = await db.GetAllAsync<AccountMovement>();
        var handled = await GetHandledAsync(movements);
        var items = new List<ScheduledItem>();

        string AccName(int id) => accounts.TryGetValue(id, out var a) ? a.Name : "Sin cuenta";
        string Detail(int accountId, int categoryId) =>
            categories.TryGetValue(categoryId, out var c) ? $"{AccName(accountId)} · {c}" : AccName(accountId);

        // Ingresos y gastos recurrentes
        void AddRecurring(RecurringItem item, int sign)
        {
            foreach (var d in RecurrenceCalculator.Occurrences(item, from, to))
            {
                if (handled.Contains(Key(item.Kind, item.Id, d))) continue;
                items.Add(new ScheduledItem
                {
                    Kind = item.Kind, ItemId = item.Id, Date = d, Concept = item.Name,
                    Detail = Detail(item.AccountId, item.CategoryId), Currency = item.Currency,
                    Amount = sign * item.Amount, AccountId = item.AccountId, CategoryId = item.CategoryId,
                    ReminderDaysBefore = item.ReminderDaysBefore
                });
            }
        }
        foreach (var i in await db.GetAllAsync<Income>()) AddRecurring(i, 1);
        foreach (var e in await db.GetAllAsync<RecurringExpense>()) AddRecurring(e, -1);

        // Cuotas de préstamos
        foreach (var loan in await db.GetAllAsync<Loan>())
        {
            foreach (var row in LoanCalculator.Schedule(loan, cal))
            {
                if (row.Date < from || row.Date > to || row.Date < PendingSince) continue;
                if (handled.Contains(Key(RecurringKind.Loan, loan.Id, row.Date))) continue;
                items.Add(new ScheduledItem
                {
                    Kind = RecurringKind.Loan, ItemId = loan.Id, Date = row.Date,
                    Concept = $"{loan.Name} (cuota {row.Number})", Detail = AccName(loan.AccountId),
                    Currency = loan.Currency, Amount = -row.Payment, AccountId = loan.AccountId,
                    ReminderDaysBefore = loan.ReminderDaysBefore
                });
            }
        }

        // Pagos de tarjetas
        var pendingCardPayments = movements.Where(m => !m.IsConfirmed && m.Type == MovementType.CardPayment && m.CreditCardId != 0).ToList();
        foreach (var card in await db.GetAllAsync<CreditCard>())
        {
            var txs = await db.GetCardTransactionsAsync(card.Id);
            var status = CardCalculator.Status(card, txs, cal);
            foreach (var cycle in CardCalculator.CyclesWithPaymentIn(card, from, to, cal))
            {
                if (handled.Contains(Key(RecurringKind.Card, card.Id, cycle.PaymentDue))) continue;
                foreach (var cur in new[] { Currency.DOP, Currency.USD })
                {
                    var amount = CardPaymentFor(cycle, status, cur, txs);
                    // Descontar pagos ya programados desde una cuenta para no contarlos dos veces.
                    foreach (var p in pendingCardPayments.Where(p => p.CreditCardId == card.Id && accounts.TryGetValue(p.AccountId, out var a) && a.Currency == cur))
                    {
                        var used = Math.Min(amount, p.Amount);
                        amount -= used;
                        p.Amount -= used; // copia local, no se guarda
                    }
                    if (amount <= 0) continue;
                    items.Add(new ScheduledItem
                    {
                        Kind = RecurringKind.Card, ItemId = card.Id, Date = cycle.PaymentDue,
                        Concept = $"Pago {card}" + (cycle.Cutoff > DateTime.Today ? " (estimado)" : ""),
                        Detail = $"Corte {Money.ShortDate(cycle.Cutoff)}", Currency = cur, Amount = -amount,
                        ReminderDaysBefore = card.ReminderDaysBefore
                    });
                }
            }
        }

        // Movimientos registrados como pendientes (no confirmados)
        foreach (var m in await db.GetAllAsync<AccountMovement>())
        {
            if (m.IsConfirmed || m.Date.Date > to || m.Date.Date < from) continue;
            var byCurrency = Effects(m)
                .Where(e => accounts.ContainsKey(e.AccountId))
                .GroupBy(e => accounts[e.AccountId].Currency)
                .Select(g => (Currency: g.Key, Net: g.Sum(x => x.Delta)))
                .Where(x => x.Net != 0);
            foreach (var (cur, net) in byCurrency)
            {
                items.Add(new ScheduledItem
                {
                    Kind = m.RecurringKind == RecurringKind.None ? RecurringKind.None : m.RecurringKind,
                    ItemId = m.RecurringId, MovementId = m.Id, Date = m.Date,
                    Concept = string.IsNullOrWhiteSpace(m.Description) ? Options.MovementName(m.Type) : m.Description,
                    Detail = Detail(m.AccountId, m.CategoryId), Currency = cur, Amount = net,
                    AccountId = m.AccountId, CategoryId = m.CategoryId, ReminderDaysBefore = 0
                });
            }
        }

        items.Sort((a, b) => a.Date.CompareTo(b.Date));
        return items;
    }

    /// <summary>
    /// Monto a pagar en un ciclo: si el corte ya pasó, lo pendiente de ese corte;
    /// si es el próximo corte, los consumos netos realizados después del último corte.
    /// </summary>
    private static decimal CardPaymentFor(CardCycle cycle, CardStatus status, Currency cur, List<CardTransaction> txs)
    {
        var bal = cur == Currency.USD ? status.Usd : status.Dop;
        if (cycle.Cutoff == status.LastCycle.Cutoff)
            return bal.PendingFromCutoff;
        if (cycle.Cutoff == status.NextCycle.Cutoff)
        {
            var newCharges = txs.Where(t => t.Currency == cur && t.Date.Date > status.LastCycle.Cutoff && t.Type == TransactionType.Charge).Sum(t => t.Amount);
            var paidAfter = txs.Where(t => t.Currency == cur && t.Date.Date > status.LastCycle.Cutoff && t.Type == TransactionType.Payment).Sum(t => t.Amount);
            var overpaid = Math.Max(0, paidAfter - Math.Max(0, bal.AtCutoff));
            return Math.Max(0, newCharges - overpaid);
        }
        return 0;
    }

    // ---------------------------------------------------------------- Proyección

    /// <summary>
    /// Disponible estimado al <paramref name="horizon"/>: saldo confirmado de las cuentas
    /// + ingresos por recibir − gastos por pagar (incluye vencidos sin confirmar) − cuotas − tarjetas.
    /// </summary>
    public async Task<Projection> ProjectAsync(DateTime horizon)
    {
        var result = new Projection { Horizon = horizon.Date };
        var balances = await GetBalancesAsync();
        foreach (var acc in await db.GetAllAsync<SavingsAccount>())
            result.For(acc.Currency).Balance += balances.GetValueOrDefault(acc.Id);

        var items = await GetScheduledAsync(PendingSince, horizon);
        foreach (var i in items)
        {
            var p = result.For(i.Currency);
            switch (i.Kind)
            {
                case RecurringKind.Loan: p.Loans -= i.Amount; break;
                case RecurringKind.Card: p.Cards -= i.Amount; break;
                default:
                    if (i.Amount >= 0) p.Incomes += i.Amount; else p.Expenses -= i.Amount;
                    break;
            }
        }
        result.Items.AddRange(items);
        return result;
    }

    // ---------------------------------------------------------------- Confirmar / omitir

    /// <summary>Crea el movimiento (sin guardar) que corresponde a una ocurrencia.</summary>
    public async Task<AccountMovement> BuildMovementAsync(ScheduledItem item)
    {
        if (item.MovementId != 0)
            return await db.GetAsync<AccountMovement>(item.MovementId) ?? new AccountMovement();

        var m = new AccountMovement
        {
            AccountId = item.AccountId,
            Date = item.Date.Date <= DateTime.Today ? item.Date.Date : DateTime.Today,
            Amount = Math.Abs(item.Amount),
            CategoryId = item.CategoryId,
            Description = item.Concept,
            IsConfirmed = true,
            RecurringKind = item.Kind,
            RecurringId = item.ItemId,
            OccurrenceDate = item.Date.Date
        };
        switch (item.Kind)
        {
            case RecurringKind.Income:
                m.Type = MovementType.Income;
                break;
            case RecurringKind.Card:
                m.Type = MovementType.CardPayment;
                m.CreditCardId = item.ItemId;
                m.RecurringKind = RecurringKind.None; // los pagos de tarjeta se reflejan en el saldo de la tarjeta
                m.RecurringId = 0;
                m.OccurrenceDate = null;
                break;
            default:
                m.Type = MovementType.Expense;
                break;
        }
        return m;
    }

    /// <summary>Confirma tal cual. Devuelve un mensaje si falta información (p. ej. la cuenta).</summary>
    public async Task<string?> ConfirmAsync(ScheduledItem item)
    {
        var m = await BuildMovementAsync(item);
        if (item.Kind == RecurringKind.Card && m.AccountId == 0)
            return "Indique desde qué cuenta pagará la tarjeta.";
        var account = await db.GetAsync<SavingsAccount>(m.AccountId);
        if (account is null)
            return "Este elemento no tiene una cuenta asociada. Edítelo y asigne una cuenta.";
        m.IsConfirmed = true;
        await db.SaveMovementAsync(m, account.Currency);
        return null;
    }

    public async Task SkipAsync(ScheduledItem item)
    {
        if (item.MovementId != 0)
        {
            var m = await db.GetAsync<AccountMovement>(item.MovementId);
            if (m is not null) await db.DeleteMovementAsync(m);
            return;
        }
        await db.SaveAsync(new SkippedOccurrence { Kind = item.Kind, ItemId = item.ItemId, Date = item.Date.Date });
    }
}
