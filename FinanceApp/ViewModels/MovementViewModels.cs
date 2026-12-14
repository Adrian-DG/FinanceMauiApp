using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Opción de tipo de pago de tarjeta, con el monto que corresponde.</summary>
public partial class PaymentOption(CardPaymentKind kind, string name) : ObservableObject
{
    public CardPaymentKind Kind { get; } = kind;
    public string Name { get; } = name;
    [ObservableProperty] public partial string ValueText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>
/// Registro de movimientos de cuenta: gasto, ingreso, retiro de cajero, transferencia o pago de tarjeta.
/// Parámetros de navegación: "id" (editar), "item" (ScheduledItem a confirmar),
/// "accountId", "type", "cardId" (valores iniciales).
/// </summary>
public partial class MovementEditViewModel(Database db, PlanningService planning) : EditViewModelBase
{
    protected override string DeleteSubject => Named("el movimiento", Description);

    private AccountMovement _item = new();
    private ScheduledItem? _scheduled;
    private int _initAccountId, _initCardId, _initDebtId;
    private MovementType? _initType;
    private DateTime? _occurrenceDate;
    private string? _initAmount, _initDescription;

    public ObservableCollection<ChipOption> Types { get; } =
        new(Options.MovementTypes.Select(o => new ChipOption(o.Value, o.Name)));
    public ObservableCollection<AccountChoice> Accounts { get; } = [];
    public ObservableCollection<AccountChoice> ToAccounts { get; } = [];
    public ObservableCollection<CreditCard> Cards { get; } = [];
    public CategorySelector Categories { get; } = new();

    [ObservableProperty] public partial MovementType Type { get; set; }
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial string Fee { get; set; } = string.Empty;
    [ObservableProperty] public partial string ToAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial AccountChoice? SelectedToAccount { get; set; }
    [ObservableProperty] public partial CreditCard? SelectedCard { get; set; }
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool IsConfirmed { get; set; } = true;

    [ObservableProperty] public partial bool ShowCategory { get; set; } = true;
    [ObservableProperty] public partial bool ShowToAccount { get; set; }
    [ObservableProperty] public partial bool ShowFee { get; set; }
    [ObservableProperty] public partial bool ShowCard { get; set; }
    [ObservableProperty] public partial bool ShowMainAccount { get; set; } = true;
    [ObservableProperty] public partial bool ShowTypeChips { get; set; } = true;
    [ObservableProperty] public partial string InvestmentInfo { get; set; } = string.Empty;
    public bool HasInvestmentInfo => !string.IsNullOrEmpty(InvestmentInfo);
    partial void OnInvestmentInfoChanged(string value) => OnPropertyChanged(nameof(HasInvestmentInfo));
    [ObservableProperty] public partial bool ShowToAmount { get; set; }
    [ObservableProperty] public partial string AccountLabel { get; set; } = "Cuenta";
    [ObservableProperty] public partial string ToAccountLabel { get; set; } = "Cuenta destino";
    [ObservableProperty] public partial string CurrencySymbol { get; set; } = "RD$";
    [ObservableProperty] public partial string ToCurrencySymbol { get; set; } = "US$";
    [ObservableProperty] public partial string ScheduledInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasScheduledInfo { get; set; }
    [ObservableProperty] public partial bool IsIncome { get; set; }

    // ---- Pago de tarjeta
    public ObservableCollection<PaymentOption> PaymentOptions { get; } =
    [
        new(CardPaymentKind.StatementBalance, "Saldo al corte"),
        new(CardPaymentKind.CurrentBalance, "Saldo actual"),
        new(CardPaymentKind.Minimum, "Pago mínimo"),
        new(CardPaymentKind.Other, "Otro monto")
    ];
    [ObservableProperty] public partial CardPaymentKind PaymentKind { get; set; }
    [ObservableProperty] public partial string MinimumAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowMinimum { get; set; }
    [ObservableProperty] public partial bool IsAmountReadOnly { get; set; }
    [ObservableProperty] public partial string PaymentInfo { get; set; } = string.Empty;
    private CardLedger? _cardLedger;
    private bool _loading;

    // ---- Método de pago (gastos e ingresos): transferencia/débito, efectivo o tarjeta de crédito
    private List<AccountChoice> _allAccounts = [];
    public ObservableCollection<ChipOption> Methods { get; } = [];
    [ObservableProperty] public partial PaymentMethod Method { get; set; }
    [ObservableProperty] public partial bool ShowMethods { get; set; }
    [ObservableProperty] public partial bool IsCardExpense { get; set; }
    [ObservableProperty] public partial bool ShowConfirmed { get; set; } = true;
    [ObservableProperty] public partial string MethodInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasMethodInfo { get; set; }
    public ObservableCollection<PickerOption> ExpenseCurrencies { get; } = [];
    [ObservableProperty] public partial PickerOption? SelectedExpenseCurrency { get; set; }
    [ObservableProperty] public partial bool ShowExpenseCurrency { get; set; }

    /// <summary>La tarjeta como medio de pago solo al registrar un gasto nuevo (queda en la tarjeta, no en la cuenta).</summary>
    private bool CanPayWithCard => !IsExisting && _scheduled is null && _item.DebtId == 0 && Cards.Count > 0;

    partial void OnSelectedExpenseCurrencyChanged(PickerOption? value) => UpdateCurrencies();

    [RelayCommand]
    private void SelectMethod(ChipOption? chip)
    {
        if (chip is null) return;
        Method = (PaymentMethod)chip.Value;
        ApplyMethod();
    }

    private void BuildMethods()
    {
        Methods.Clear();
        Methods.Add(new ChipOption((int)PaymentMethod.Transfer, Type == MovementType.Income ? "🏦 Transferencia / depósito" : "🏦 Transferencia / débito"));
        Methods.Add(new ChipOption((int)PaymentMethod.Cash, "💵 Efectivo"));
        if (Type == MovementType.Expense && CanPayWithCard)
            Methods.Add(new ChipOption((int)PaymentMethod.CreditCard, "💳 Tarjeta de crédito"));
        if (Methods.All(m => m.Value != (int)Method)) Method = PaymentMethod.Transfer;
    }

    /// <summary>Aplica el método: filtra las cuentas (efectivo / bancarias) o muestra la tarjeta.</summary>
    private void ApplyMethod()
    {
        foreach (var m in Methods) m.IsSelected = m.Value == (int)Method;
        IsCardExpense = ShowMethods && Method == PaymentMethod.CreditCard;
        ShowMainAccount = !ShowCard && !IsCardExpense;
        ShowConfirmed = !IsCardExpense;
        MethodInfo = string.Empty;

        var list = _allAccounts;
        if (ShowMethods && !IsCardExpense)
        {
            var cash = Method == PaymentMethod.Cash;
            var filtered = _allAccounts.Where(a => (a.Account?.Type == AccountType.Cash) == cash).ToList();
            if (filtered.Count > 0) list = filtered;
            else if (_allAccounts.Count > 0)
                MethodInfo = cash
                    ? "No tiene una cuenta de efectivo (Cuentas › tipo Efectivo). Elija de qué cuenta salió el dinero."
                    : "Solo tiene cuentas de efectivo registradas.";
        }
        if (IsCardExpense)
        {
            UpdateExpenseCurrencies();
            if (SelectedCard is { } card && !card.IsDualCurrency)
                MethodInfo = $"Tarjeta sin doble saldo: el consumo se registra en {(card.MainCurrency == Currency.USD ? "dólares" : "pesos")}.";
        }
        if (!Accounts.SequenceEqual(list))
        {
            var keep = SelectedAccount?.Id;
            Accounts.Clear();
            foreach (var a in list) Accounts.Add(a);
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault();
        }
        HasMethodInfo = MethodInfo.Length > 0;
        UpdateCurrencies();
    }

    private void UpdateExpenseCurrencies()
    {
        var keep = SelectedExpenseCurrency?.Value;
        ExpenseCurrencies.Clear();
        foreach (var o in Options.CardCurrencies(SelectedCard)) ExpenseCurrencies.Add(o);
        SelectedExpenseCurrency = ExpenseCurrencies.FirstOrDefault(o => o.Value == keep) ?? ExpenseCurrencies.FirstOrDefault();
        ShowExpenseCurrency = ExpenseCurrencies.Count > 1;
    }

    public override void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        base.ApplyQueryAttributes(query);
        _scheduled = query.TryGetValue("item", out var it) ? it as ScheduledItem : null;
        _initAccountId = query.TryGetValue("accountId", out var a) && int.TryParse(a?.ToString(), out var ai) ? ai : 0;
        _initCardId = query.TryGetValue("cardId", out var c) && int.TryParse(c?.ToString(), out var ci) ? ci : 0;
        _initType = query.TryGetValue("type", out var t) && int.TryParse(t?.ToString(), out var ti) ? (MovementType)ti : null;
        _initDebtId = query.TryGetValue("debtId", out var dv) && int.TryParse(dv?.ToString(), out var di) ? di : 0;
        _initAmount = query.TryGetValue("amount", out var am) ? am?.ToString() : null;
        _initDescription = query.TryGetValue("description", out var de) ? de?.ToString() : null;
        if (_scheduled?.MovementId is > 0)
            Id = _scheduled.MovementId;
    }

    protected override async Task LoadItemAsync()
    {
        _loading = true;
        try { await LoadCoreAsync(); }
        finally { _loading = false; }
    }

    private async Task LoadCoreAsync()
    {
        if (_scheduled is not null && _scheduled.MovementId == 0)
            _item = await planning.BuildMovementAsync(_scheduled);
        else
            _item = IsExisting ? await db.GetAsync<AccountMovement>(Id) ?? new() : new();

        if (!IsExisting && _scheduled is null)
        {
            if (_initType is { } t) _item.Type = t;
            if (_initAccountId != 0) _item.AccountId = _initAccountId;
            if (_initCardId != 0) _item.CreditCardId = _initCardId;
            if (_initDebtId != 0) _item.DebtId = _initDebtId;
            if (Parse.TryDecimal(_initAmount, out var ia)) _item.Amount = ia;
            if (!string.IsNullOrWhiteSpace(_initDescription)) _item.Description = _initDescription!;
        }

        Title = IsExisting ? "Editar movimiento" : _scheduled is not null ? "Confirmar movimiento"
            : _item.DebtId != 0 ? "Abono / cobro de deuda" : "Nuevo movimiento";
        _occurrenceDate = _item.RecurringKind != RecurringKind.None ? _item.OccurrenceDate : null;

        _allAccounts = await AccountChoice.LoadAsync(db);
        Accounts.Clear();
        foreach (var acc in _allAccounts)
            Accounts.Add(acc);
        ToAccounts.Clear();
        foreach (var acc in await AccountChoice.LoadAsync(db, "(Ninguna)"))
            ToAccounts.Add(acc);
        Cards.Clear();
        foreach (var card in (await db.GetAllAsync<CreditCard>()).OrderBy(c => c.Name))
            Cards.Add(card);

        SelectedAccount = Accounts.FirstOrDefault(x => x.Id == _item.AccountId) ?? Accounts.FirstOrDefault();
        SelectedToAccount = ToAccounts.FirstOrDefault(x => x.Id == _item.ToAccountId) ?? ToAccounts[0];
        SelectedCard = Cards.FirstOrDefault(x => x.Id == _item.CreditCardId) ?? Cards.FirstOrDefault();

        Amount = _item.Amount == 0 ? string.Empty : Parse.Text(_item.Amount);
        Fee = _item.Fee == 0 ? string.Empty : Parse.Text(_item.Fee);
        ToAmount = _item.ToAmount == 0 ? string.Empty : Parse.Text(_item.ToAmount);
        Description = _item.Description;
        Date = _item.Date;
        IsConfirmed = _item.IsConfirmed || _scheduled is not null;
        UpdateScheduledInfo();

        await Categories.LoadAsync(db, _item.Type == MovementType.Income ? CategoryKind.Income : CategoryKind.Expense, _item.CategoryId);
        // Método guardado; los registros anteriores desde una cuenta de efectivo cuentan como efectivo.
        Method = _item.PaymentMethod == PaymentMethod.Transfer && SelectedAccount?.Account?.Type == AccountType.Cash
            ? PaymentMethod.Cash : _item.PaymentMethod;
        SetType(_item.Type);

        // Tipo de pago: el guardado; si es nuevo y sin monto indicado, el saldo al corte (o el actual si ya se pagó).
        var pickDefault = !IsExisting && _scheduled is null && _item.Amount == 0;
        _cardLedger = null;
        MinimumAmount = string.Empty;
        if (_item.Type == MovementType.CardPayment)
            await LoadCardLedgerAsync();
        var kind = pickDefault ? DefaultPaymentKind() : _item.CardPaymentKind;
        // Pago programado desde el inicio: si coincide con lo pendiente del corte, es "saldo al corte".
        if (_scheduled is { Kind: RecurringKind.Card } && _item.Amount > 0 && AmountFor(CardPaymentKind.StatementBalance) == _item.Amount)
            kind = CardPaymentKind.StatementBalance;
        SetPaymentKind(kind, recompute: pickDefault);
    }

    [RelayCommand]
    private void SelectType(ChipOption? chip)
    {
        if (chip is not null) SetType((MovementType)chip.Value);
    }

    private void SetType(MovementType type)
    {
        Type = type;
        foreach (var c in Types)
            c.IsSelected = c.Value == (int)type;

        IsIncome = type == MovementType.Income;
        ShowCategory = type is MovementType.Expense or MovementType.Income;
        ShowToAccount = type is MovementType.Transfer or MovementType.Withdrawal;
        ShowFee = type is MovementType.Transfer or MovementType.Withdrawal;
        ShowCard = type == MovementType.CardPayment;
        ShowMethods = type is MovementType.Expense or MovementType.Income;
        BuildMethods();
        ApplyMethod();
        IsAmountReadOnly = ShowCard && PaymentKind != CardPaymentKind.Other;
        if (ShowCard && _cardLedger is null && !_loading)
            _ = RefreshCardAsync(recompute: true);
        // Aportes/retiros de inversión: el tipo no se cambia aquí (se gestionan desde Inversiones).
        ShowTypeChips = type is not (MovementType.InvestmentContribution or MovementType.InvestmentWithdrawal);
        InvestmentInfo = ShowTypeChips ? string.Empty
            : $"{Options.MovementName(type)}. Para cambiar la inversión o el tipo, edítelo desde Más › Inversiones.";
        AccountLabel = type switch
        {
            MovementType.InvestmentContribution => "Cuenta de donde sale el aporte",
            MovementType.InvestmentWithdrawal => "Cuenta donde entra el dinero",
            MovementType.Income => "Cuenta donde entra el dinero",
            MovementType.Withdrawal => "Cuenta de la que retira",
            MovementType.Transfer => "Cuenta origen",
            MovementType.CardPayment => "Cuenta desde la que paga",
            _ => "Cuenta de donde sale el dinero"
        };
        ToAccountLabel = type == MovementType.Withdrawal
            ? "¿A dónde va el efectivo? (opcional, ej. cuenta Efectivo)"
            : "Cuenta destino";
        if (ShowCategory)
            Categories.SetKind(type == MovementType.Income ? CategoryKind.Income : CategoryKind.Expense);
        UpdateCurrencies();
    }

    partial void OnDateChanged(DateTime value) => UpdateScheduledInfo();

    /// <summary>Fecha programada de la ocurrencia y si se registra adelantada o atrasada según la fecha elegida.</summary>
    private void UpdateScheduledInfo()
    {
        if (_occurrenceDate is not { } scheduled)
        {
            ScheduledInfo = string.Empty;
            HasScheduledInfo = false;
            return;
        }
        var timing = Timing.Text(Date, scheduled);
        var status = timing switch
        {
            "Adelantado" => $" Con la fecha indicada quedará como adelantado ({Texts.Count((scheduled.Date - Date.Date).Days, "día", "días")} antes).",
            "Atrasado" => $" Con la fecha indicada quedará como atrasado ({Texts.Count((Date.Date - scheduled.Date).Days, "día", "días")} después).",
            _ => string.Empty
        };
        var hint = _scheduled is not null && _scheduled.MovementId == 0
            ? " Ajuste el monto o la fecha si fue distinto y guarde para confirmarlo."
            : string.Empty;
        ScheduledInfo = $"Programado para el {Money.Date(scheduled)}.{status}{hint}";
        HasScheduledInfo = true;
    }

    partial void OnSelectedAccountChanged(AccountChoice? value)
    {
        UpdateCurrencies();
        if (!_loading && ShowCard) _ = RefreshCardAsync(recompute: true); // el mínimo y los saldos dependen de la moneda
    }

    partial void OnSelectedCardChanged(CreditCard? value)
    {
        if (IsCardExpense) ApplyMethod();
        // Pago de tarjeta: proponer una cuenta en una moneda que la tarjeta acepte.
        if (!_loading && ShowCard && value is not null && SelectedAccount is { } acc && !value.Supports(acc.Currency)
            && Accounts.FirstOrDefault(a => value.Supports(a.Currency)) is { } match)
            SelectedAccount = match;
        if (!_loading && ShowCard)
        {
            MinimumAmount = string.Empty;
            _ = RefreshCardAsync(recompute: true);
        }
    }

    partial void OnMinimumAmountChanged(string value)
    {
        if (_loading || PaymentKind != CardPaymentKind.Minimum) return;
        Amount = value;
        UpdatePaymentOptions(recompute: false);
    }

    [RelayCommand]
    private void SelectPaymentKind(PaymentOption? option)
    {
        if (option is not null) SetPaymentKind(option.Kind, recompute: true);
    }

    private async Task RefreshCardAsync(bool recompute)
    {
        try
        {
            await LoadCardLedgerAsync();
            UpdatePaymentOptions(recompute);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    /// <summary>Saldos de la tarjeta sin contar este mismo pago (al editarlo) y el mínimo guardado del último corte.</summary>
    private async Task LoadCardLedgerAsync()
    {
        _cardLedger = null;
        if (SelectedCard is not { } selected) return;
        var card = await db.GetAsync<CreditCard>(selected.Id) ?? selected;
        var stored = (await db.GetCardTransactionsAsync(card.Id))
            .Where(t => _item.CardTransactionId == 0 || t.Id != _item.CardTransactionId).ToList();
        _cardLedger = CardLedger.Build(card, stored, await db.GetCardInstallmentsAsync(card.Id), await planning.GetCalendarAsync());
        var min = card.MinimumPaymentCutoff?.Date == _cardLedger.Status.LastCycle.Cutoff.Date
            ? (SelectedAccount?.Currency == Currency.USD ? card.MinimumPaymentUsd : card.MinimumPaymentDop)
            : 0;
        if (string.IsNullOrWhiteSpace(MinimumAmount) && min > 0)
        {
            var wasLoading = _loading;
            _loading = true; // no recalcular el monto todavía
            MinimumAmount = Parse.Text(min);
            _loading = wasLoading;
        }
    }

    private CurrencyBalance? PaymentBalance => _cardLedger is null ? null
        : SelectedAccount?.Currency == Currency.USD ? _cardLedger.Status.Usd : _cardLedger.Status.Dop;

    private CardPaymentKind DefaultPaymentKind() =>
        PaymentBalance is { PendingFromCutoff: > 0 } ? CardPaymentKind.StatementBalance
        : PaymentBalance is { Current: > 0 } ? CardPaymentKind.CurrentBalance
        : CardPaymentKind.Other;

    private decimal? AmountFor(CardPaymentKind kind) => kind switch
    {
        CardPaymentKind.StatementBalance => Math.Max(0, PaymentBalance?.PendingFromCutoff ?? 0),
        CardPaymentKind.CurrentBalance => Math.Max(0, PaymentBalance?.Current ?? 0),
        CardPaymentKind.Minimum => Parse.TryDecimal(MinimumAmount, out var m) ? m : null,
        _ => null
    };

    private void SetPaymentKind(CardPaymentKind kind, bool recompute)
    {
        PaymentKind = kind;
        ShowMinimum = kind == CardPaymentKind.Minimum;
        IsAmountReadOnly = ShowCard && kind != CardPaymentKind.Other;
        UpdatePaymentOptions(recompute);
    }

    /// <summary>Muestra el monto de cada opción (en la moneda de la cuenta) y aplica el elegido.</summary>
    private void UpdatePaymentOptions(bool recompute)
    {
        var cur = SelectedAccount?.Currency ?? Currency.DOP;
        var bal = PaymentBalance;
        foreach (var o in PaymentOptions)
        {
            o.IsSelected = o.Kind == PaymentKind;
            o.ValueText = o.Kind switch
            {
                CardPaymentKind.StatementBalance when bal is not null =>
                    bal.CutoffState switch
                    {
                        CutoffPaymentState.Partial => $"Faltan {Money.Format(bal.PendingFromCutoff, cur)} (abonado {Money.Format(bal.PaidToCutoff, cur)})",
                        CutoffPaymentState.Pending => Money.Format(bal.PendingFromCutoff, cur),
                        CutoffPaymentState.Paid => "Pagado ✓",
                        _ => Money.Format(0, cur)
                    },
                CardPaymentKind.CurrentBalance when bal is not null => Money.Format(Math.Max(0, bal.Current), cur),
                CardPaymentKind.Minimum => AmountFor(CardPaymentKind.Minimum) is { } m ? Money.Format(m, cur) : "Indíquelo",
                CardPaymentKind.Other => "Monto libre",
                _ => "—"
            };
        }

        if (_cardLedger is { } ledger)
        {
            var st = ledger.Status;
            var due = st.LastCycle.PaymentDue;
            PaymentInfo = $"Corte del {Money.ShortDate(st.LastCycle.Cutoff)} · fecha límite {Money.ShortDate(due)}"
                + (due < DateTime.Today && bal is { PendingFromCutoff: > 0 } ? " (vencida)" : "")
                + (!st.Card.Supports(cur) ? $"\n⚠ {Options.CurrencyNotSupported(st.Card)} Elija una cuenta en esa moneda." : "");
        }
        else PaymentInfo = SelectedCard is null ? "Seleccione la tarjeta a pagar." : string.Empty;

        if (recompute && ShowCard && PaymentKind != CardPaymentKind.Other)
            Amount = AmountFor(PaymentKind) is decimal amount && amount > 0 ? Parse.Text(amount) : string.Empty;
    }
    partial void OnSelectedToAccountChanged(AccountChoice? value) => UpdateCurrencies();

    private void UpdateCurrencies()
    {
        CurrencySymbol = IsCardExpense
            ? Money.Symbol((Currency)(SelectedExpenseCurrency?.Value ?? 0))
            : Money.Symbol(SelectedAccount?.Currency ?? Currency.DOP);
        var to = SelectedToAccount?.Account;
        ToCurrencySymbol = Money.Symbol(to?.Currency ?? Currency.DOP);
        ShowToAmount = ShowToAccount && to is not null && SelectedAccount?.Account is { } from && from.Currency != to.Currency;
    }

    protected override string? Validate()
    {
        if (IsCardExpense)
        {
            if (SelectedCard is null) return Fail(nameof(SelectedCard), "Seleccione la tarjeta con la que pagó.");
            if (!Parse.TryDecimal(Amount, out var ca) || ca <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
            if (SelectedExpenseCurrency is null || !SelectedCard.Supports((Currency)SelectedExpenseCurrency.Value)) return Fail(nameof(SelectedExpenseCurrency), Options.CurrencyNotSupported(SelectedCard));
            return null;
        }
        if (SelectedAccount?.Account is null) return Fail(nameof(SelectedAccount), "Seleccione la cuenta (regístrela primero en Cuentas).");
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
        if (Type == MovementType.CardPayment && SelectedCard is { } payCard && !payCard.Supports(SelectedAccount.Currency)) return Fail(nameof(SelectedCard), Options.CurrencyNotSupported(payCard) + " Pague desde una cuenta en esa moneda.");
        if (ShowFee && !string.IsNullOrWhiteSpace(Fee) && !Parse.TryDecimal(Fee, out _)) return Fail(nameof(Fee), "La comisión no es válida.");
        if (Type == MovementType.Transfer && SelectedToAccount?.Account is null) return Fail(nameof(SelectedToAccount), "Seleccione la cuenta destino.");
        if (ShowToAccount && SelectedToAccount?.Id == SelectedAccount.Id) return Fail(nameof(SelectedToAccount), "La cuenta destino debe ser distinta.");
        if (Type == MovementType.CardPayment && SelectedCard is null) return Fail(nameof(SelectedCard), "Seleccione la tarjeta a pagar.");
        if (Type == MovementType.CardPayment && PaymentKind == CardPaymentKind.Minimum && (!Parse.TryDecimal(MinimumAmount, out var min) || min <= 0)) return Fail(nameof(MinimumAmount), "Indique el pago mínimo que aparece en su estado de cuenta.");
        if (Type == MovementType.CardPayment && PaymentBalance is { } owed
            && CardCalculator.PaymentLimitError(owed, a, PaymentKind == CardPaymentKind.Minimum ? Parse.Decimal(MinimumAmount) : null) is { } limitError)
            return Fail(PaymentKind == CardPaymentKind.Minimum ? nameof(MinimumAmount) : nameof(Amount), limitError);
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        if (IsCardExpense)
        {
            // Consumo con tarjeta: se registra en la tarjeta (no mueve la cuenta hasta que se pague la tarjeta).
            await db.SaveAsync(new CardTransaction
            {
                CreditCardId = SelectedCard!.Id,
                Date = Date.Date,
                Description = Description.Trim(),
                Amount = Parse.Decimal(Amount),
                Currency = (Currency)SelectedExpenseCurrency!.Value,
                Type = TransactionType.Charge,
                CategoryId = Categories.SelectedId
            });
            return;
        }

        var from = SelectedAccount!.Account!;
        _item.PaymentMethod = ShowMethods ? Method : PaymentMethod.Transfer;
        var to = ShowToAccount ? SelectedToAccount?.Account : null;
        var amount = Parse.Decimal(Amount);

        _item.Type = Type;
        _item.AccountId = from.Id;
        _item.Amount = amount;
        _item.Fee = ShowFee ? Parse.Decimal(Fee) : 0;
        _item.ToAccountId = to?.Id ?? 0;
        _item.ToAmount = 0;
        if (to is not null && to.Currency != from.Currency)
        {
            // Conversión: usar el monto indicado o la tasa configurada.
            _item.ToAmount = Parse.TryDecimal(ToAmount, out var ta) && ta > 0
                ? ta
                : Math.Round(from.Currency == Currency.USD ? amount * Money.UsdRate : amount / Money.UsdRate, 2);
        }
        _item.CreditCardId = Type == MovementType.CardPayment ? SelectedCard!.Id : 0;
        _item.CardPaymentKind = Type == MovementType.CardPayment ? PaymentKind : CardPaymentKind.Other;
        _item.CategoryId = ShowCategory ? Categories.SelectedId : 0;
        _item.Description = Description.Trim();
        if (Type == MovementType.CardPayment && _item.Description.Length == 0 && PaymentKind != CardPaymentKind.Other)
            _item.Description = PaymentKind switch
            {
                CardPaymentKind.StatementBalance => "Pago saldo al corte",
                CardPaymentKind.CurrentBalance => "Pago saldo actual",
                _ => "Pago mínimo"
            };

        // Recordar el mínimo de este corte para los próximos pagos del mismo ciclo.
        if (Type == MovementType.CardPayment && PaymentKind == CardPaymentKind.Minimum && _cardLedger is not null
            && await db.GetAsync<CreditCard>(SelectedCard!.Id) is { } card)
        {
            var min = Parse.Decimal(MinimumAmount);
            var cutoff = _cardLedger.Status.LastCycle.Cutoff.Date;
            if (card.MinimumPaymentCutoff?.Date != cutoff)
            {
                card.MinimumPaymentDop = card.MinimumPaymentUsd = 0;
                card.MinimumPaymentCutoff = cutoff;
            }
            if (from.Currency == Currency.USD) card.MinimumPaymentUsd = min; else card.MinimumPaymentDop = min;
            await db.SaveAsync(card);
        }
        _item.Date = Date.Date;
        _item.IsConfirmed = IsConfirmed;
        await db.SaveMovementAsync(_item, from.Currency);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteMovementAsync(_item);
        return true;
    }
}

/// <summary>Lista de movimientos por mes, con filtro de cuenta.</summary>
public partial class MovementsViewModel(Database db) : BaseViewModel, IQueryAttributable
{
    private int _fixedAccountId;

    public ObservableCollection<ListRow> Items { get; } = [];
    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial DateTime Month { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] public partial string MonthText { get; set; } = string.Empty;
    [ObservableProperty] public partial string InText { get; set; } = string.Empty;
    [ObservableProperty] public partial string OutText { get; set; } = string.Empty;
    [ObservableProperty] public partial string PendingText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPending { get; set; }

    private bool _loadingAccounts;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _fixedAccountId = query.TryGetValue("accountId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    partial void OnSelectedAccountChanged(AccountChoice? value)
    {
        if (!_loadingAccounts) _ = LoadItemsAsync();
    }

    public override async Task LoadAsync()
    {
        _loadingAccounts = true;
        var keep = SelectedAccount?.Id ?? _fixedAccountId;
        Accounts.Clear();
        foreach (var a in await AccountChoice.LoadAsync(db, "Todas las cuentas"))
            Accounts.Add(a);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts[0];
        _loadingAccounts = false;
        Title = _fixedAccountId != 0 ? SelectedAccount?.Account?.Name ?? "Movimientos" : "Movimientos";
        await LoadItemsAsync();
    }

    private async Task LoadItemsAsync()
    {
        IsBusy = true;
        try
        {
            MonthText = Month.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-DO"));
            MonthText = char.ToUpper(MonthText[0]) + MonthText[1..];
            var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id);
            var cards = (await db.GetAllAsync<CreditCard>()).ToDictionary(c => c.Id);
            var cats = await db.GetCategoryNamesAsync();
            var filter = SelectedAccount?.Id ?? 0;
            var end = Month.AddMonths(1);

            var list = (await db.GetAllAsync<AccountMovement>())
                .Where(m => m.Date >= Month && m.Date < end)
                .Where(m => filter == 0 || m.AccountId == filter || m.ToAccountId == filter)
                .OrderByDescending(m => m.Date).ThenByDescending(m => m.Id)
                .ToList();

            decimal inDop = 0, outDop = 0;
            var pending = 0;
            Items.Clear();
            foreach (var m in list)
            {
                var acc = accounts.GetValueOrDefault(m.AccountId);
                var cur = acc?.Currency ?? Currency.DOP;
                // Signo visto desde la cuenta filtrada (o la de origen).
                var delta = PlanningService.Effects(m)
                    .Where(e => filter == 0 ? e.AccountId == m.AccountId : e.AccountId == filter)
                    .Sum(e => e.Delta);
                if (filter == 0 && m.Type == MovementType.Transfer) delta = -m.Fee; // transferencia interna
                if (filter != 0 && m.ToAccountId == filter && accounts.TryGetValue(filter, out var fa)) cur = fa.Currency;

                if (m.IsConfirmed)
                {
                    var dop = Money.ToDop(delta, cur);
                    if (dop > 0) inDop += dop; else outDop -= dop;
                }
                else pending++;

                var title = !string.IsNullOrWhiteSpace(m.Description) ? m.Description
                    : cats.GetValueOrDefault(m.CategoryId) ?? Options.MovementName(m.Type);
                var detail = m.Type switch
                {
                    MovementType.Transfer => $"{acc?.Name} → {accounts.GetValueOrDefault(m.ToAccountId)?.Name}",
                    MovementType.Withdrawal => $"Retiro · {acc?.Name}" + (m.ToAccountId != 0 ? $" → {accounts.GetValueOrDefault(m.ToAccountId)?.Name}" : ""),
                    MovementType.CardPayment => $"{acc?.Name} → {cards.GetValueOrDefault(m.CreditCardId)?.ToString() ?? "tarjeta"}",
                    _ => string.Join(" · ", new[] { acc?.Name, cats.GetValueOrDefault(m.CategoryId) }.Where(x => !string.IsNullOrEmpty(x)))
                };
                var shown = m.Type == MovementType.Transfer && filter == 0 ? m.Amount : Math.Abs(delta);
                Items.Add(new ListRow
                {
                    Id = m.Id,
                    Title = title,
                    Subtitle = $"{Money.ShortDate(m.Date)} · {detail}",
                    Right = (delta > 0 ? "+" : delta < 0 ? "−" : "") + Money.Format(shown, cur),
                    RightDetail = m.Fee > 0 ? $"Comisión {Money.Format(m.Fee, cur)}" : string.Empty,
                    // Pendiente, o puntualidad respecto a la fecha programada (ingresos recibidos antes/después).
                    Badge = !m.IsConfirmed ? "Pendiente"
                        : m.RecurringKind != RecurringKind.None ? Timing.Text(m.Date, m.OccurrenceDate)
                        : string.Empty,
                    Tone = delta > 0 ? Tone.Positive : delta < 0 ? Tone.Negative : Tone.Neutral
                });
            }
            InText = "+" + Money.Format(inDop, Currency.DOP);
            OutText = "−" + Money.Format(outDop, Currency.DOP);
            HasPending = pending > 0;
            PendingText = $"{Texts.Count(pending, "movimiento pendiente", "movimientos pendientes")} de confirmar";
        }
        catch (Exception ex)
        {
            // Se invoca también sin await (al cambiar la cuenta): no dejar escapar la excepción.
            CrashLog.Write(ex);
            await ErrorAsync(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task PreviousMonth()
    {
        Month = Month.AddMonths(-1);
        return LoadItemsAsync();
    }

    [RelayCommand]
    private Task NextMonth()
    {
        Month = Month.AddMonths(1);
        return LoadItemsAsync();
    }

    [RelayCommand]
    private Task Refresh() => LoadItemsAsync();

    [RelayCommand]
    private Task Add() => QuickAddAsync(new Dictionary<string, object> { ["accountId"] = SelectedAccount?.Id ?? 0 });

    [RelayCommand]
    private Task Open(ListRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{Routes.MovementEdit}?id={row.Id}");
}
