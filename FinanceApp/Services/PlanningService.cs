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
    /// <summary>Fecha esperada (la nueva fecha si la ocurrencia fue pospuesta).</summary>
    public DateTime Date { get; init; }

    private DateTime? _occurrenceDate;
    /// <summary>Fecha programada original: identifica la ocurrencia (igual a <see cref="Date"/> si no se pospuso).</summary>
    public DateTime OccurrenceDate
    {
        get => _occurrenceDate ?? Date;
        init => _occurrenceDate = value;
    }

    public string Concept { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public Currency Currency { get; init; }
    /// <summary>Positivo = entrada, negativo = salida.</summary>
    public decimal Amount { get; set; }
    public int AccountId { get; init; }
    public int CategoryId { get; init; }
    public int ReminderDaysBefore { get; init; } = -1;
    /// <summary>Tarjeta a la que se carga (suscripciones / gastos con tarjeta).</summary>
    public int CreditCardId { get; init; }
    public bool AutoConfirm { get; init; }
    /// <summary>Monto variable: <see cref="Amount"/> es una estimación y el real se pide al confirmar.</summary>
    public bool IsVariable { get; init; }

    public bool IsCardCharge => CreditCardId != 0 && Kind == RecurringKind.Expense;

    /// <summary>Copia con otra fecha esperada (conserva la ocurrencia original).</summary>
    public ScheduledItem WithDate(DateTime date) => new()
    {
        Kind = Kind, ItemId = ItemId, MovementId = MovementId, Date = date, OccurrenceDate = OccurrenceDate,
        Concept = Concept, Detail = Detail, Currency = Currency, Amount = Amount, AccountId = AccountId,
        CategoryId = CategoryId, ReminderDaysBefore = ReminderDaysBefore, CreditCardId = CreditCardId,
        AutoConfirm = AutoConfirm, IsVariable = IsVariable
    };

    public bool IsOverdue => Date.Date < DateTime.Today;
    public bool IsIncome => Amount >= 0;
    public bool IsManual => Kind == RecurringKind.None;

    /// <summary>Ocurrencia recurrente movida a otra fecha.</summary>
    public bool IsPostponed => MovementId == 0 && OccurrenceDate.Date != Date.Date;
    /// <summary>Los ingresos recurrentes pueden posponerse.</summary>
    public bool CanPostpone => Kind == RecurringKind.Income && MovementId == 0;
    /// <summary>Ingreso futuro que puede registrarse hoy como adelantado.</summary>
    public bool CanReceiveEarly => CanPostpone && Date.Date > DateTime.Today;
    public bool HasActions => CanPostpone;

    /// <summary>Estatus respecto a la fecha programada: atrasado si se pospuso o ya pasó su fecha.</summary>
    public string TimingText =>
        IsPostponed && Date.Date > OccurrenceDate.Date ? $"Atrasado · programado el {Money.ShortDate(OccurrenceDate)}"
        : IsPostponed ? $"Adelantado · programado el {Money.ShortDate(OccurrenceDate)}"
        : string.Empty;
    public bool HasTimingText => !string.IsNullOrEmpty(TimingText);

    public string DateText => Money.Date(Date);
    public string AmountText => (IsVariable ? "≈ " : "") + (Amount >= 0 ? "+" : "−") + Money.Format(Math.Abs(Amount), Currency);
    public string KindText => Kind switch
    {
        RecurringKind.Income => "Ingreso",
        RecurringKind.Expense => "Gasto",
        RecurringKind.Loan => "Préstamo",
        RecurringKind.Card => "Tarjeta",
        RecurringKind.Debt => "Deuda",
        RecurringKind.Investment => "Inversión",
        _ => "Pendiente"
    };

    public string WhenText
    {
        get
        {
            var days = (Date.Date - DateTime.Today).Days;
            return days switch
            {
                // Un ingreso no "vence": se espera y llega tarde.
                < -1 when IsIncome => $"Atrasado {-days} días",
                -1 when IsIncome => "Atrasado desde ayer",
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
    /// <summary>Cuotas de préstamos y abonos a deudas.</summary>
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

    /// <summary>Saldos, movimientos (con las cuotas facturadas), línea de cuotas y puntos de una tarjeta.</summary>
    public async Task<CardLedger> GetCardLedgerAsync(CreditCard card, BusinessCalendar? cal = null) =>
        CardLedger.Build(card, await db.GetCardTransactionsAsync(card.Id), await db.GetCardInstallmentsAsync(card.Id),
            cal ?? await GetCalendarAsync());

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
            case MovementType.InvestmentContribution:
                yield return (m.AccountId, -m.Amount);
                break;
            case MovementType.InvestmentWithdrawal:
                yield return (m.AccountId, m.Amount);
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
        foreach (var t in await db.GetAllAsync<CardTransaction>())
            if (t.RecurringKind != RecurringKind.None && t.OccurrenceDate.HasValue)
                handled.Add(Key(t.RecurringKind, t.RecurringId, t.OccurrenceDate.Value.Date));
        foreach (var s in await db.GetAllAsync<SkippedOccurrence>())
            handled.Add(Key(s.Kind, s.ItemId, s.Date.Date));
        return handled;
    }

    /// <summary>
    /// Cuotas de préstamo consideradas pagadas: confirmadas u omitidas, más las primeras
    /// <see cref="Loan.PaidInstallments"/> si se indicaron al registrarlo (si no, las anteriores al seguimiento).
    /// </summary>
    public async Task<Func<int, DateTime, bool>> GetLoanPaidPredicateAsync(Loan loan)
    {
        var handled = await GetHandledAsync(await db.GetAllAsync<AccountMovement>());
        var since = PendingSince;
        var loanId = loan.Id;
        return loan.PaidInstallments is { } k
            ? (n, d) => n <= k || handled.Contains(Key(RecurringKind.Loan, loanId, d.Date))
            : (_, d) => d.Date < since || handled.Contains(Key(RecurringKind.Loan, loanId, d.Date));
    }

    /// <summary>Tabla de amortización de un préstamo con sus cuotas pagadas y los abonos realizados.</summary>
    public async Task<List<AmortizationRow>> GetLoanScheduleAsync(Loan loan, BusinessCalendar? cal = null) =>
        LoanCalculator.Schedule(loan, cal ?? await GetCalendarAsync(), await GetLoanPaidPredicateAsync(loan),
            await db.GetLoanPrepaymentsAsync(loan.Id));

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

        var cards = (await db.GetAllAsync<CreditCard>()).ToDictionary(c => c.Id);
        string AccName(int id) => accounts.TryGetValue(id, out var a) ? a.Name : "Sin cuenta";
        string Detail(int accountId, int categoryId) =>
            categories.TryGetValue(categoryId, out var c) ? $"{AccName(accountId)} · {c}" : AccName(accountId);

        // Ocurrencias pospuestas: clave de la fecha original → nueva fecha.
        var postponed = (await db.GetAllAsync<PostponedOccurrence>())
            .GroupBy(p => Key(p.Kind, p.ItemId, p.Date.Date))
            .ToDictionary(g => g.Key, g => g.Last());

        // Montos registrados de cada recurrente (para estimar los de monto variable).
        var history = RecurringHistory(movements, await db.GetAllAsync<CardTransaction>());

        // Ingresos y gastos recurrentes
        void AddRecurring(RecurringItem item, int sign)
        {
            var estimate = item.IsVariable && item.EstimateFromHistory
                ? VariableEstimate(history.GetValueOrDefault((item.KindOf(), item.Id)))
                : null;
            var kind = item.KindOf();
            // Fechas originales en el rango que no se pospusieron + pospuestas cuya nueva fecha cae en el rango.
            var dates = RecurrenceCalculator.Occurrences(item, from, to)
                .Where(d => !postponed.ContainsKey(Key(kind, item.Id, d)))
                .Select(d => (Date: d, Original: d))
                .Concat(postponed.Values
                    .Where(p => item.IsActive && p.Kind == kind && p.ItemId == item.Id && p.NewDate.Date >= from && p.NewDate.Date <= to)
                    .Select(p => (Date: p.NewDate.Date, Original: p.Date.Date)));

            foreach (var (d, original) in dates)
            {
                if (handled.Contains(Key(kind, item.Id, original))) continue;
                var cardId = item is RecurringExpense { CreditCardId: > 0 } re && cards.ContainsKey(re.CreditCardId) ? re.CreditCardId : 0;
                var detail = cardId != 0
                    ? (categories.TryGetValue(item.CategoryId, out var cn) ? $"{cards[cardId]} · {cn}" : cards[cardId].ToString())
                    : Detail(item.AccountId, item.CategoryId);
                items.Add(new ScheduledItem
                {
                    Kind = kind, ItemId = item.Id, Date = d, OccurrenceDate = original, Concept = item.Name,
                    Detail = detail, Currency = item.Currency,
                    Amount = sign * (estimate ?? item.AmountOn(original)), AccountId = item.AccountId, CategoryId = item.CategoryId,
                    ReminderDaysBefore = item.ReminderDaysBefore, CreditCardId = cardId,
                    AutoConfirm = item.AutoConfirm && !item.IsVariable, IsVariable = item.IsVariable
                });
            }
        }
        foreach (var i in await db.GetAllAsync<Income>()) AddRecurring(i, 1);
        foreach (var e in await db.GetAllAsync<RecurringExpense>()) AddRecurring(e, -1);

        // Aportes automáticos a inversiones (ahorro complementario)
        foreach (var inv in await db.GetAllAsync<Investment>())
        {
            if (!inv.HasAutoContribution) continue;
            var schedule = new RecurringExpense
            {
                Frequency = inv.AutoFrequency,
                StartDate = inv.AutoStartDate ?? inv.StartDate,
                EndDate = inv.MaturityDate,
                Day1 = inv.AutoDay1,
                Day2 = inv.AutoDay2,
                IsActive = true
            };
            foreach (var d in RecurrenceCalculator.Occurrences(schedule, from, to))
            {
                if (d < PendingSince || handled.Contains(Key(RecurringKind.Investment, inv.Id, d))) continue;
                items.Add(new ScheduledItem
                {
                    Kind = RecurringKind.Investment, ItemId = inv.Id, Date = d, OccurrenceDate = d,
                    Concept = $"Aporte a {inv.Name}", Detail = AccName(inv.AutoAccountId), Currency = inv.Currency,
                    Amount = -inv.AutoAmount, AccountId = inv.AutoAccountId,
                    ReminderDaysBefore = inv.ReminderDaysBefore, AutoConfirm = inv.AutoConfirm
                });
            }
        }

        // Cuotas de préstamos
        var prepayments = await db.GetLoanPrepaymentsAsync();
        foreach (var loan in await db.GetAllAsync<Loan>())
        {
            foreach (var row in LoanCalculator.Schedule(loan, cal, prepayments: prepayments))
            {
                if (row.IsPayoff) continue;
                if (row.Date < from || row.Date > to || row.Date < PendingSince) continue;
                if (loan.PaidInstallments is { } paid && row.Number <= paid) continue; // pagada antes de registrarlo
                if (handled.Contains(Key(RecurringKind.Loan, loan.Id, row.Date))) continue;
                items.Add(new ScheduledItem
                {
                    Kind = RecurringKind.Loan, ItemId = loan.Id, Date = row.Date,
                    Concept = $"{loan.Name} (cuota {row.Number})", Detail = AccName(loan.AccountId),
                    Currency = loan.Currency, Amount = -row.TotalPayment, AccountId = loan.AccountId,
                    ReminderDaysBefore = loan.ReminderDaysBefore
                });
            }
        }

        // Deudas (cuotas acordadas o fecha límite)
        var debts = await db.GetAllAsync<Debt>();
        var debtPaid = DebtPaidAmounts(movements, debts);
        foreach (var debt in debts)
        {
            var remaining = debt.Amount - debtPaid.GetValueOrDefault(debt.Id);
            if (remaining <= 0) continue;
            var sign = debt.Direction == DebtDirection.IOwe ? -1 : 1;
            var who = debt.Direction == DebtDirection.IOwe ? $"Pago a {debt.Name}" : $"Cobro a {debt.Name}";
            foreach (var (date, amount) in DebtSchedule(debt, remaining, handled))
            {
                if (date > to) break;
                if (date < from) continue;
                items.Add(new ScheduledItem
                {
                    Kind = RecurringKind.Debt, ItemId = debt.Id, Date = date, Concept = who,
                    Detail = string.IsNullOrWhiteSpace(debt.Notes) ? AccName(debt.AccountId) : debt.Notes!,
                    Currency = debt.Currency, Amount = sign * amount, AccountId = debt.AccountId,
                    ReminderDaysBefore = debt.ReminderDaysBefore
                });
            }
        }

        // Pagos de tarjetas
        var pendingCardPayments = movements.Where(m => !m.IsConfirmed && m.Type == MovementType.CardPayment && m.CreditCardId != 0).ToList();
        foreach (var card in await db.GetAllAsync<CreditCard>())
        {
            var stored = await db.GetCardTransactionsAsync(card.Id);
            var plans = await db.GetCardInstallmentsAsync(card.Id);
            var status = CardCalculator.Status(card, InstallmentCalculator.WithInstallments(card, stored, plans, cal, DateTime.Today), cal);
            // Para estimar el próximo pago se incluye la cuota que se facturará en el próximo corte.
            var txs = InstallmentCalculator.WithInstallments(card, stored, plans, cal, status.NextCycle.Cutoff);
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
    /// Solo lee: los cargos automáticos se registran aparte con <see cref="AutoConfirmDueAsync"/>.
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
                case RecurringKind.Debt when i.Amount < 0: p.Loans -= i.Amount; break;
                case RecurringKind.Card: p.Cards -= i.Amount; break;
                case RecurringKind.Expense when i.IsCardCharge: p.Cards -= i.Amount; break;
                default:
                    if (i.Amount >= 0) p.Incomes += i.Amount; else p.Expenses -= i.Amount;
                    break;
            }
        }
        result.Items.AddRange(items);
        return result;
    }

    // ---------------------------------------------------------------- Deudas

    /// <summary>
    /// Monto abonado (si yo debo: gastos) o cobrado (si me deben: ingresos) por deuda.
    /// El movimiento opuesto (cuando se recibió o prestó el dinero) no reduce el saldo.
    /// </summary>
    public static Dictionary<int, decimal> DebtPaidAmounts(IEnumerable<AccountMovement> movements, IEnumerable<Debt> debts)
    {
        var dir = debts.ToDictionary(d => d.Id, d => d.Direction);
        return movements
            .Where(m => m.IsConfirmed && m.DebtId != 0 && dir.TryGetValue(m.DebtId, out var d)
                        && m.Type == (d == DebtDirection.IOwe ? MovementType.Expense : MovementType.Income))
            .GroupBy(m => m.DebtId)
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Amount));
    }

    public async Task<decimal> GetDebtBalanceAsync(Debt debt)
    {
        var paid = DebtPaidAmounts(await db.GetAllAsync<AccountMovement>(), [debt]);
        return Math.Max(0, debt.Amount - paid.GetValueOrDefault(debt.Id));
    }

    /// <summary>Fechas y montos pendientes de una deuda según su plan de pagos o fecha límite.</summary>
    private static IEnumerable<(DateTime Date, decimal Amount)> DebtSchedule(Debt debt, decimal remaining, HashSet<string> handled)
    {
        if (debt.InstallmentAmount > 0)
        {
            var month = new DateTime(debt.Date.Year, debt.Date.Month, 1);
            for (var i = 0; i < 600 && remaining > 0; i++, month = month.AddMonths(1))
            {
                var d = BusinessCalendar.DayInMonth(month.Year, month.Month, debt.PaymentDay);
                if (d <= debt.Date.Date || d < PendingSince) continue;
                if (handled.Contains(Key(RecurringKind.Debt, debt.Id, d))) continue;
                var amount = Math.Min(debt.InstallmentAmount, remaining);
                remaining -= amount;
                yield return (d, amount);
            }
        }
        else if (debt.DueDate is { } due && !handled.Contains(Key(RecurringKind.Debt, debt.Id, due.Date)))
        {
            yield return (due.Date, remaining);
        }
    }

    // ---------------------------------------------------------------- Cargos automáticos

    /// <summary>Confirma las ocurrencias vencidas de los ingresos/gastos marcados como automáticos.</summary>
    /// <remarks>
    /// Se serializa: si dos llamadas (inicio de la app e Inicio) corrieran a la vez,
    /// ambas verían la misma ocurrencia pendiente y la registrarían dos veces.
    /// Las ocurrencias sin cuenta asociada se omiten y quedan visibles como pendientes.
    /// </remarks>
    public async Task AutoConfirmDueAsync()
    {
        await _autoConfirmLock.WaitAsync();
        try
        {
            var due = (await GetScheduledAsync(PendingSince, DateTime.Today))
                .Where(i => i.AutoConfirm && i.MovementId == 0)
                .ToList();
            foreach (var item in due)
                await ConfirmAsync(item);
        }
        finally
        {
            _autoConfirmLock.Release();
        }
    }

    private readonly SemaphoreSlim _autoConfirmLock = new(1, 1);

    // ---------------------------------------------------------------- Monto variable

    /// <summary>Cuántos registros recientes se promedian para estimar un monto variable.</summary>
    public const int VariableHistoryCount = 3;

    /// <summary>
    /// Montos confirmados de cada ingreso/gasto recurrente, del más reciente al más viejo
    /// (movimientos de cuenta y cargos a tarjeta).
    /// </summary>
    public static Dictionary<(RecurringKind Kind, int Id), List<decimal>> RecurringHistory(
        IEnumerable<AccountMovement> movements, IEnumerable<CardTransaction> cardTransactions) =>
        movements
            .Where(m => m.IsConfirmed && m.RecurringId != 0 && m.RecurringKind is RecurringKind.Income or RecurringKind.Expense)
            .Select(m => (m.RecurringKind, m.RecurringId, Date: m.OccurrenceDate ?? m.Date, m.Amount))
            .Concat(cardTransactions
                .Where(t => t.RecurringId != 0 && t.RecurringKind == RecurringKind.Expense && t.Type == TransactionType.Charge)
                .Select(t => (t.RecurringKind, t.RecurringId, Date: t.OccurrenceDate ?? t.Date, t.Amount)))
            .GroupBy(x => (x.RecurringKind, x.RecurringId))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).Select(x => x.Amount).ToList());

    /// <summary>Promedio de los últimos registros, o null si no hay ninguno.</summary>
    public static decimal? VariableEstimate(IReadOnlyList<decimal>? recent) =>
        recent is { Count: > 0 }
            ? Math.Round(recent.Take(VariableHistoryCount).Average(), 2, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>Estimación actual de un recurrente de monto variable (para mostrar en el formulario y la lista).</summary>
    public async Task<(decimal? Estimate, int Count)> GetVariableEstimateAsync(RecurringItem item)
    {
        var history = RecurringHistory(await db.GetAllAsync<AccountMovement>(), await db.GetAllAsync<CardTransaction>());
        var recent = history.GetValueOrDefault((item.KindOf(), item.Id));
        return (VariableEstimate(recent), Math.Min(recent?.Count ?? 0, VariableHistoryCount));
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
            OccurrenceDate = item.OccurrenceDate.Date
        };
        switch (item.Kind)
        {
            case RecurringKind.Income:
                m.Type = MovementType.Income;
                break;
            case RecurringKind.Debt:
                m.Type = item.Amount >= 0 ? MovementType.Income : MovementType.Expense;
                m.DebtId = item.ItemId;
                break;
            case RecurringKind.Investment:
                m.Type = MovementType.InvestmentContribution;
                m.InvestmentId = item.ItemId;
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
        if (item.IsCardCharge && item.MovementId == 0)
        {
            await db.SaveAsync(BuildCardCharge(item));
            return null;
        }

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

    /// <summary>Cargo a tarjeta correspondiente a una ocurrencia (suscripción o gasto con tarjeta).</summary>
    public static CardTransaction BuildCardCharge(ScheduledItem item) => new()
    {
        CreditCardId = item.CreditCardId,
        Date = item.Date.Date <= DateTime.Today ? item.Date.Date : DateTime.Today,
        Amount = Math.Abs(item.Amount),
        Currency = item.Currency,
        Type = TransactionType.Charge,
        Description = item.Concept,
        CategoryId = item.CategoryId,
        RecurringKind = item.Kind,
        RecurringId = item.ItemId,
        OccurrenceDate = item.OccurrenceDate.Date
    };

    public async Task SkipAsync(ScheduledItem item)
    {
        if (item.MovementId != 0)
        {
            var m = await db.GetAsync<AccountMovement>(item.MovementId);
            if (m is not null) await db.DeleteMovementAsync(m);
            return;
        }
        await db.SaveAsync(new SkippedOccurrence { Kind = item.Kind, ItemId = item.ItemId, Date = item.OccurrenceDate.Date });
    }

    /// <summary>
    /// Mueve una ocurrencia recurrente a <paramref name="newDate"/>. Si la nueva fecha es la
    /// programada originalmente, se quita la posposición.
    /// </summary>
    public async Task PostponeAsync(ScheduledItem item, DateTime newDate)
    {
        if (item.MovementId != 0 || item.Kind is not (RecurringKind.Income or RecurringKind.Expense))
            throw new UserMessageException("Solo se pueden posponer ingresos o gastos recurrentes.");

        var original = item.OccurrenceDate.Date;
        var existing = (await db.GetAllAsync<PostponedOccurrence>())
            .Where(p => p.Kind == item.Kind && p.ItemId == item.ItemId && p.Date.Date == original)
            .ToList();
        var record = existing.FirstOrDefault();
        foreach (var dup in existing.Skip(1))
            await db.DeleteAsync(dup);

        if (newDate.Date == original)
        {
            if (record is not null) await db.DeleteAsync(record);
            return;
        }
        record ??= new PostponedOccurrence { Kind = item.Kind, ItemId = item.ItemId, Date = original };
        record.NewDate = newDate.Date;
        await db.SaveAsync(record);
    }
}
