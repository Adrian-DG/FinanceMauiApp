using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>
/// Registro de movimientos de cuenta: gasto, ingreso, retiro de cajero, transferencia o pago de tarjeta.
/// Parámetros de navegación: "id" (editar), "item" (ScheduledItem a confirmar),
/// "accountId", "type", "cardId" (valores iniciales).
/// </summary>
public partial class MovementEditViewModel(Database db, PlanningService planning) : EditViewModelBase
{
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
    [ObservableProperty] public partial bool ShowToAmount { get; set; }
    [ObservableProperty] public partial string AccountLabel { get; set; } = "Cuenta";
    [ObservableProperty] public partial string ToAccountLabel { get; set; } = "Cuenta destino";
    [ObservableProperty] public partial string CurrencySymbol { get; set; } = "RD$";
    [ObservableProperty] public partial string ToCurrencySymbol { get; set; } = "US$";
    [ObservableProperty] public partial string ScheduledInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasScheduledInfo { get; set; }
    [ObservableProperty] public partial bool IsIncome { get; set; }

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

        Accounts.Clear();
        foreach (var acc in await AccountChoice.LoadAsync(db))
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
        SetType(_item.Type);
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
        AccountLabel = type switch
        {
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
            "Adelantado" => $" Con la fecha indicada quedará como adelantado ({(scheduled.Date - Date.Date).Days} día(s) antes).",
            "Atrasado" => $" Con la fecha indicada quedará como atrasado ({(Date.Date - scheduled.Date).Days} día(s) después).",
            _ => string.Empty
        };
        var hint = _scheduled is not null && _scheduled.MovementId == 0
            ? " Ajuste el monto o la fecha si fue distinto y guarde para confirmarlo."
            : string.Empty;
        ScheduledInfo = $"Programado para el {Money.Date(scheduled)}.{status}{hint}";
        HasScheduledInfo = true;
    }

    partial void OnSelectedAccountChanged(AccountChoice? value) => UpdateCurrencies();
    partial void OnSelectedToAccountChanged(AccountChoice? value) => UpdateCurrencies();

    private void UpdateCurrencies()
    {
        CurrencySymbol = Money.Symbol(SelectedAccount?.Currency ?? Currency.DOP);
        var to = SelectedToAccount?.Account;
        ToCurrencySymbol = Money.Symbol(to?.Currency ?? Currency.DOP);
        ShowToAmount = ShowToAccount && to is not null && SelectedAccount?.Account is { } from && from.Currency != to.Currency;
    }

    protected override string? Validate()
    {
        if (SelectedAccount?.Account is null) return "Seleccione la cuenta (regístrela primero en Cuentas).";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return "Indique un monto mayor que cero.";
        if (ShowFee && !string.IsNullOrWhiteSpace(Fee) && !Parse.TryDecimal(Fee, out _)) return "La comisión no es válida.";
        if (Type == MovementType.Transfer && SelectedToAccount?.Account is null) return "Seleccione la cuenta destino.";
        if (ShowToAccount && SelectedToAccount?.Id == SelectedAccount.Id) return "La cuenta destino debe ser distinta.";
        if (Type == MovementType.CardPayment && SelectedCard is null) return "Seleccione la tarjeta a pagar.";
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var from = SelectedAccount!.Account!;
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
        _item.CategoryId = ShowCategory ? Categories.SelectedId : 0;
        _item.Description = Description.Trim();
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
            PendingText = $"{pending} movimiento(s) pendiente(s) de confirmar";
        }
        catch (Exception ex)
        {
            // Se invoca también sin await (al cambiar la cuenta): no dejar escapar la excepción.
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "Error");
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
    private Task Add() => GoToAsync(Routes.MovementEdit, new Dictionary<string, object> { ["accountId"] = SelectedAccount?.Id ?? 0 });

    [RelayCommand]
    private Task Open(ListRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{Routes.MovementEdit}?id={row.Id}");
}
