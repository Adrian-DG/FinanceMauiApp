using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Creación rápida y seguimiento de deudas (lo que debo / lo que me deben).</summary>
public partial class DebtEditViewModel(Database db, PlanningService planning) : EditViewModelBase
{
    protected override string DeleteSubject => Named("la deuda con", Name);

    private Debt _item = new();

    public ObservableCollection<ChipOption> Directions { get; } =
    [
        new((int)DebtDirection.IOwe, "Yo debo"),
        new((int)DebtDirection.OwedToMe, "Me deben")
    ];
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Reminders => Options.Reminders;
    public ObservableCollection<AccountChoice> Accounts { get; } = [];
    public ObservableCollection<ListRow> Payments { get; } = [];

    [ObservableProperty] public partial DebtDirection Direction { get; set; }
    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool HasDueDate { get; set; }
    [ObservableProperty] public partial DateTime DueDate { get; set; } = DateTime.Today.AddMonths(1);
    [ObservableProperty] public partial bool HasPlan { get; set; }
    [ObservableProperty] public partial string Installment { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaymentDay { get; set; } = "30";
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedReminder { get; set; }
    [ObservableProperty] public partial bool RegisterMoneyFlow { get; set; }

    [ObservableProperty] public partial string NameLabel { get; set; } = string.Empty;
    [ObservableProperty] public partial string MoneyFlowText { get; set; } = string.Empty;
    [ObservableProperty] public partial string AccountLabel { get; set; } = string.Empty;
    [ObservableProperty] public partial string BalanceText { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaidText { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaymentButtonText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPayments { get; set; }

    public bool IsNew => !IsExisting;

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<Debt>(Id) ?? new() : new();
        Title = IsExisting ? "Editar deuda" : "Nueva deuda";
        OnPropertyChanged(nameof(IsNew));

        Accounts.Clear();
        foreach (var a in await AccountChoice.LoadAsync(db, "(Sin cuenta)"))
            Accounts.Add(a);

        Name = _item.Name;
        Notes = _item.Notes ?? string.Empty;
        Amount = _item.Amount == 0 ? string.Empty : Parse.Text(_item.Amount);
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        Date = _item.Date;
        HasDueDate = _item.DueDate.HasValue;
        DueDate = _item.DueDate ?? DateTime.Today.AddMonths(1);
        HasPlan = _item.InstallmentAmount > 0;
        Installment = _item.InstallmentAmount == 0 ? string.Empty : Parse.Text(_item.InstallmentAmount);
        PaymentDay = _item.PaymentDay.ToString();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == _item.AccountId) ?? Accounts.Skip(1).FirstOrDefault() ?? Accounts[0];
        SelectedReminder = Options.Find(Reminders, _item.ReminderDaysBefore);
        RegisterMoneyFlow = false;
        SetDirection(_item.Direction);
        await LoadPaymentsAsync();
    }

    private async Task LoadPaymentsAsync()
    {
        Payments.Clear();
        if (!IsExisting) return;
        var accounts = (await db.GetAllAsync<SavingsAccount>()).ToDictionary(a => a.Id, a => a.Name);
        var payType = _item.Direction == DebtDirection.IOwe ? MovementType.Expense : MovementType.Income;
        var movements = (await db.GetAllAsync<AccountMovement>()).Where(m => m.DebtId == _item.Id).OrderByDescending(m => m.Date).ToList();
        foreach (var m in movements)
        {
            var isPayment = m.Type == payType;
            Payments.Add(new ListRow
            {
                Id = m.Id,
                Title = isPayment ? (_item.Direction == DebtDirection.IOwe ? "Abono" : "Cobro") : (_item.Direction == DebtDirection.IOwe ? "Dinero recibido" : "Dinero prestado"),
                Subtitle = $"{Money.ShortDate(m.Date)} · {accounts.GetValueOrDefault(m.AccountId, "")}",
                Right = Money.Format(m.Amount, _item.Currency),
                Badge = m.IsConfirmed ? string.Empty : "Pendiente",
                Tone = isPayment ? Tone.Positive : Tone.Neutral
            });
        }
        HasPayments = Payments.Count > 0;
        var balance = await planning.GetDebtBalanceAsync(_item);
        BalanceText = balance <= 0 ? "Saldada ✓" : Money.Format(balance, _item.Currency);
        PaidText = $"Pagado {Money.Format(_item.Amount - balance, _item.Currency)} de {Money.Format(_item.Amount, _item.Currency)}";
    }

    [RelayCommand]
    private void SelectDirection(ChipOption? chip)
    {
        if (chip is not null) SetDirection((DebtDirection)chip.Value);
    }

    private void SetDirection(DebtDirection d)
    {
        Direction = d;
        foreach (var c in Directions) c.IsSelected = c.Value == (int)d;
        var iOwe = d == DebtDirection.IOwe;
        NameLabel = iOwe ? "¿A quién le debe?" : "¿Quién le debe?";
        MoneyFlowText = iOwe ? "Registrar la entrada de ese dinero en mi cuenta" : "Registrar la salida de ese dinero de mi cuenta";
        AccountLabel = iOwe ? "Cuenta desde la que pagará" : "Cuenta donde recibirá los pagos";
        PaymentButtonText = iOwe ? "Registrar abono" : "Registrar cobro";
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), Direction == DebtDirection.IOwe ? "Indique a quién le debe." : "Indique quién le debe.");
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique el monto de la deuda.");
        if (HasPlan && (!Parse.TryDecimal(Installment, out var i) || i <= 0)) return Fail(nameof(Installment), "Indique el monto de la cuota.");
        if (HasPlan && Parse.Int(PaymentDay) is < 1 or > 31) return Fail(nameof(PaymentDay), "El día de pago debe estar entre 1 y 31.");
        if (RegisterMoneyFlow && SelectedAccount?.Account is null) return Fail(nameof(SelectedAccount), "Seleccione la cuenta para registrar el dinero.");
        if (SelectedAccount?.Account is { } acc && acc.Currency != (Currency)(SelectedCurrency?.Value ?? 0)) return Fail(nameof(SelectedAccount), "La cuenta debe estar en la misma moneda que la deuda.");
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var isNew = !IsExisting;
        _item.Direction = Direction;
        _item.Name = Name.Trim();
        _item.Notes = Notes.Trim();
        _item.Amount = Parse.Decimal(Amount);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        _item.Date = Date.Date;
        _item.DueDate = HasDueDate ? DueDate.Date : null;
        _item.InstallmentAmount = HasPlan ? Parse.Decimal(Installment) : 0;
        _item.PaymentDay = Math.Clamp(Parse.Int(PaymentDay, 30), 1, 31);
        _item.AccountId = SelectedAccount?.Id ?? 0;
        _item.ReminderDaysBefore = SelectedReminder?.Value ?? -1;
        await db.SaveAsync(_item);

        if (isNew && RegisterMoneyFlow && SelectedAccount?.Account is { } account)
        {
            // Dinero recibido (si yo debo) o prestado (si me deben). No reduce el saldo de la deuda.
            await db.SaveMovementAsync(new AccountMovement
            {
                AccountId = account.Id,
                Type = Direction == DebtDirection.IOwe ? MovementType.Income : MovementType.Expense,
                Amount = _item.Amount,
                Date = _item.Date,
                Description = Direction == DebtDirection.IOwe ? $"Préstamo de {_item.Name}" : $"Préstamo a {_item.Name}",
                DebtId = _item.Id,
                IsConfirmed = true
            }, account.Currency);
        }
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteDebtAsync(_item);
        return true;
    }

    [RelayCommand]
    private async Task RegisterPayment()
    {
        if (!IsExisting) return;
        var balance = await planning.GetDebtBalanceAsync(_item);
        var suggested = _item.InstallmentAmount > 0 ? Math.Min(_item.InstallmentAmount, balance) : balance;
        await GoToAsync(Routes.MovementEdit, new Dictionary<string, object>
        {
            ["debtId"] = _item.Id,
            ["type"] = (int)(_item.Direction == DebtDirection.IOwe ? MovementType.Expense : MovementType.Income),
            ["accountId"] = _item.AccountId,
            ["amount"] = Parse.Text(suggested),
            ["description"] = _item.Direction == DebtDirection.IOwe ? $"Abono a {_item.Name}" : $"Cobro a {_item.Name}"
        });
    }

    [RelayCommand]
    private Task OpenPayment(ListRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{Routes.MovementEdit}?id={row.Id}");

    public override async Task LoadAsync()
    {
        await base.LoadAsync();
        if (IsExisting) await LoadPaymentsAsync(); // refrescar al volver de registrar un abono
    }
}
