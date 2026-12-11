using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public partial class BankEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => Named("el banco", Name);

    private Bank _item = new();

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<Bank>(Id) ?? new() : new();
        Title = IsExisting ? "Editar banco" : "Nuevo banco";
        Name = _item.Name;
        Notes = _item.Notes ?? string.Empty;
    }

    protected override string? Validate() => string.IsNullOrWhiteSpace(Name) ? Fail(nameof(Name), "Indique el nombre del banco.") : null;

    protected override Task SaveItemAsync()
    {
        _item.Name = Name.Trim();
        _item.Notes = Notes.Trim();
        return db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        var usage = await db.CountBankUsageAsync(_item.Id);
        if (usage > 0)
        {
            await AlertAsync($"Este banco tiene {Texts.Count(usage, "registro asociado", "registros asociados")} (cuentas, tarjetas o préstamos). Elimínelos o asígnelos a otro banco primero.");
            return false;
        }
        await db.DeleteAsync(_item);
        return true;
    }
}

/// <summary>Base para formularios que eligen un banco.</summary>
public abstract partial class BankPickerEditViewModel(Database db) : EditViewModelBase
{
    protected Database Db { get; } = db;

    public ObservableCollection<Bank> Banks { get; } = [];

    [ObservableProperty] public partial Bank? SelectedBank { get; set; }

    protected async Task LoadBanksAsync(int selectedId)
    {
        Banks.Clear();
        foreach (var b in (await Db.GetAllAsync<Bank>()).OrderBy(b => b.Name))
            Banks.Add(b);
        SelectedBank = Banks.FirstOrDefault(b => b.Id == selectedId) ?? (Banks.Count == 1 ? Banks[0] : null);
    }
}

public partial class AccountEditViewModel(Database db, PlanningService planning) : BankPickerEditViewModel(db)
{
    protected override string DeleteSubject => Named("la cuenta", Name);

    private SavingsAccount _item = new();

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Types => Options.AccountTypes;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string AccountNumber { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningBalance { get; set; } = "0";
    [ObservableProperty] public partial string CurrentBalance { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedType { get; set; }
    [ObservableProperty] public partial bool NeedsBank { get; set; } = true;

    partial void OnSelectedTypeChanged(PickerOption? value) => NeedsBank = value?.Value != (int)AccountType.Cash;

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<SavingsAccount>(Id) ?? new() : new();
        Title = IsExisting ? "Editar cuenta" : "Nueva cuenta";
        await LoadBanksAsync(_item.BankId);
        Name = _item.Name;
        AccountNumber = _item.AccountNumber ?? string.Empty;
        OpeningBalance = Parse.Text(_item.OpeningBalance);
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        SelectedType = Options.Find(Types, (int)_item.Type);
        if (IsExisting)
        {
            var bal = (await planning.GetBalancesAsync()).GetValueOrDefault(_item.Id);
            CurrentBalance = Money.Format(bal, _item.Currency);
        }
    }

    protected override string? Validate()
    {
        if (NeedsBank && SelectedBank is null) return Fail(nameof(SelectedBank), "Seleccione el banco (regístrelo primero en Más › Bancos).");
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique el nombre de la cuenta.");
        if (!Parse.TryDecimal(OpeningBalance, out _)) return Fail(nameof(OpeningBalance), "El saldo inicial no es un número válido.");
        return null;
    }

    protected override Task SaveItemAsync()
    {
        _item.Type = (AccountType)(SelectedType?.Value ?? 0);
        _item.BankId = NeedsBank ? SelectedBank!.Id : 0;
        _item.Name = Name.Trim();
        _item.AccountNumber = AccountNumber.Trim();
        _item.OpeningBalance = Parse.Decimal(OpeningBalance);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        return Db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        var count = await Db.CountAccountUsageAsync(_item.Id);
        if (count > 0 && !await ConfirmAsync($"La cuenta tiene {Texts.Count(count, "movimiento", "movimientos")} que también se {Texts.Word(count, "eliminará", "eliminarán")}. ¿Continuar?"))
            return false;
        await Db.DeleteAccountAsync(_item);
        return true;
    }

    [RelayCommand]
    private Task ShowMovements() => GoToAsync($"{Routes.AccountMovements}?accountId={Id}");

    [RelayCommand]
    private Task AddMovement() => GoToAsync(Routes.MovementEdit, new Dictionary<string, object> { ["accountId"] = Id });
}

public partial class CardEditViewModel(Database db, PlanningService planning) : BankPickerEditViewModel(db)
{
    protected override string DeleteSubject => Named("la tarjeta", Name);

    private CreditCard _item = new();

    public IReadOnlyList<PickerOption> Adjustments => Options.Adjustments;
    public IReadOnlyList<PickerOption> Reminders => Options.Reminders;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastFourDigits { get; set; } = string.Empty;
    [ObservableProperty] public partial string CutoffDay { get; set; } = "15";
    [ObservableProperty] public partial string PaymentDueDays { get; set; } = "20";
    [ObservableProperty] public partial PickerOption? CutoffAdjustment { get; set; }
    [ObservableProperty] public partial PickerOption? PaymentAdjustment { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedReminder { get; set; }
    [ObservableProperty] public partial string LimitDop { get; set; } = "0";
    [ObservableProperty] public partial string LimitUsd { get; set; } = "0";
    [ObservableProperty] public partial string InstallmentLimit { get; set; } = string.Empty;

    // Puntos / millas
    public IReadOnlyList<string> RewardsUnits { get; } = ["Puntos", "Millas"];
    [ObservableProperty] public partial bool RewardsEnabled { get; set; }
    [ObservableProperty] public partial string SelectedRewardsUnit { get; set; } = "Puntos";
    [ObservableProperty] public partial string RewardsSpendDop { get; set; } = "100";
    [ObservableProperty] public partial string RewardsPerSpend { get; set; } = "1";
    [ObservableProperty] public partial string RewardsSpendUsd { get; set; } = string.Empty;
    [ObservableProperty] public partial string RewardsBalance { get; set; } = string.Empty;
    [ObservableProperty] public partial string RewardsValue { get; set; } = string.Empty;
    private decimal _loadedRewardsBalance;
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;

    // Deuda al crear la tarjeta: saldo al último corte (facturado) y saldo actual (lo que muestra el banco hoy).
    [ObservableProperty] public partial string OpeningCutoffDop { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningCutoffUsd { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningDop { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningUsd { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningCutoffText { get; set; } = string.Empty;
    [ObservableProperty] public partial string OpeningPreview { get; set; } = string.Empty;
    public bool IsNew => !IsExisting;

    partial void OnOpeningCutoffDopChanged(string value) => UpdateOpeningPreview();
    partial void OnOpeningCutoffUsdChanged(string value) => UpdateOpeningPreview();
    partial void OnOpeningDopChanged(string value) => UpdateOpeningPreview();
    partial void OnOpeningUsdChanged(string value) => UpdateOpeningPreview();

    private CardCycle? _openingLast, _openingNext;

    /// <summary>Saldo al corte y saldo actual de una moneda (en blanco = cero / igual al corte).</summary>
    private static (decimal Cutoff, decimal Current) OpeningPair(string cutoffText, string currentText)
    {
        var cutoff = Math.Max(0, Parse.Decimal(cutoffText));
        var current = string.IsNullOrWhiteSpace(currentText) ? cutoff : Math.Max(0, Parse.Decimal(currentText));
        return (cutoff, current);
    }

    private void UpdateOpeningPreview()
    {
        if (_openingLast is not { } last || _openingNext is not { } next) return;
        var lines = new List<string>();
        var overdue = false;
        foreach (var (cut, now, cur) in new[] { (OpeningCutoffDop, OpeningDop, Currency.DOP), (OpeningCutoffUsd, OpeningUsd, Currency.USD) })
        {
            var (c, n) = OpeningPair(cut, now);
            if (c == 0 && n == 0) continue;
            var diff = n - c;
            var pending = diff < 0 ? c + diff : c; // lo facturado menos lo pagado desde el corte
            var text = $"{Money.Format(c, cur)} facturado";
            if (diff > 0) text += $" + {Money.Format(diff, cur)} en consumos nuevos (corte del {Money.ShortDate(next.Cutoff)})";
            else if (diff < 0) text += $" − {Money.Format(-diff, cur)} ya pagados";
            text += $" → por pagar al {Money.ShortDate(last.PaymentDue)}: {Money.Format(pending, cur)}";
            lines.Add(text);
            overdue |= pending > 0 && last.PaymentDue < DateTime.Today;
        }
        if (overdue) lines.Add("⚠ La fecha de pago de ese corte ya pasó: aparecerá como pago vencido.");
        OpeningPreview = string.Join("\n", lines);
    }

    // Al eliminar, la página de detalle ya no existe: volver dos niveles.
    protected override string AfterDeleteRoute => "../..";

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<CreditCard>(Id) ?? new() : new();
        Title = IsExisting ? "Editar tarjeta" : "Nueva tarjeta";
        await LoadBanksAsync(_item.BankId);
        Name = _item.Name;
        LastFourDigits = _item.LastFourDigits ?? string.Empty;
        CutoffDay = _item.CutoffDay.ToString();
        PaymentDueDays = _item.PaymentDueDays.ToString();
        CutoffAdjustment = Options.Find(Adjustments, (int)_item.CutoffAdjustment);
        PaymentAdjustment = Options.Find(Adjustments, (int)_item.PaymentAdjustment);
        SelectedReminder = Options.Find(Reminders, _item.ReminderDaysBefore);
        LimitDop = Parse.Text(_item.LimitDop);
        LimitUsd = Parse.Text(_item.LimitUsd);
        InstallmentLimit = _item.InstallmentLimit > 0 ? Parse.Text(_item.InstallmentLimit) : string.Empty;
        RewardsEnabled = _item.HasRewards;
        SelectedRewardsUnit = _item.RewardsName;
        RewardsSpendDop = _item.RewardsSpendDop > 0 ? Parse.Text(_item.RewardsSpendDop) : "100";
        RewardsPerSpend = _item.RewardsPerSpend > 0 ? Parse.Text(_item.RewardsPerSpend) : "1";
        RewardsSpendUsd = _item.RewardsSpendUsd > 0 ? Parse.Text(_item.RewardsSpendUsd) : string.Empty;
        _loadedRewardsBalance = _item.RewardsBalance;
        RewardsBalance = _item.RewardsBalance != 0 ? Parse.Text(_item.RewardsBalance) : string.Empty;
        RewardsValue = _item.RewardsValueDop > 0 ? Parse.Text(_item.RewardsValueDop) : string.Empty;
        OpeningDop = OpeningUsd = OpeningCutoffDop = OpeningCutoffUsd = string.Empty;
        OnPropertyChanged(nameof(IsNew));
        await UpdatePreviewAsync();
    }

    private void Apply(CreditCard c)
    {
        c.Name = Name.Trim();
        c.LastFourDigits = LastFourDigits.Trim();
        c.CutoffDay = Math.Clamp(Parse.Int(CutoffDay, 15), 1, 31);
        c.PaymentDueDays = Math.Clamp(Parse.Int(PaymentDueDays, 20), 0, 60);
        c.CutoffAdjustment = (DateAdjustment)(CutoffAdjustment?.Value ?? 0);
        c.PaymentAdjustment = (DateAdjustment)(PaymentAdjustment?.Value ?? 0);
        c.ReminderDaysBefore = SelectedReminder?.Value ?? -1;
        c.LimitDop = Parse.Decimal(LimitDop);
        c.LimitUsd = Parse.Decimal(LimitUsd);
        c.InstallmentLimit = Math.Max(0, Parse.Decimal(InstallmentLimit));
        c.RewardsUnit = SelectedRewardsUnit;
        c.RewardsSpendDop = RewardsEnabled ? Parse.Decimal(RewardsSpendDop) : 0;
        c.RewardsPerSpend = RewardsEnabled ? Parse.Decimal(RewardsPerSpend) : 0;
        c.RewardsSpendUsd = Math.Max(0, Parse.Decimal(RewardsSpendUsd));
        c.RewardsValueDop = Math.Max(0, Parse.Decimal(RewardsValue));
    }

    [RelayCommand]
    private async Task UpdatePreviewAsync()
    {
        var temp = new CreditCard();
        Apply(temp);
        var cal = await planning.GetCalendarAsync();
        var (last, next) = CardCalculator.Cycles(temp, DateTime.Today, cal);
        Preview = $"Último corte: {Money.Date(last.Cutoff)} → pago {Money.Date(last.PaymentDue)}\n"
                + $"Próximo corte: {Money.Date(next.Cutoff)} → pago {Money.Date(next.PaymentDue)}";
        _openingLast = last;
        _openingNext = next;
        OpeningCutoffText = $"Saldo al corte = lo facturado el {Money.Date(last.Cutoff)}. Saldo actual = lo que debe hoy (incluye consumos y pagos posteriores al corte).";
        UpdateOpeningPreview();
    }

    protected override string? Validate()
    {
        if (SelectedBank is null) return Fail(nameof(SelectedBank), "Seleccione el banco (regístrelo primero en Más › Bancos).");
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique el nombre de la tarjeta.");
        if (Parse.Int(CutoffDay) is < 1 or > 31) return Fail(nameof(CutoffDay), "El día de corte debe estar entre 1 y 31.");
        if (Parse.Int(PaymentDueDays, -1) is < 0 or > 60) return Fail(nameof(PaymentDueDays), "Los días para pagar deben estar entre 0 y 60.");
        if (!string.IsNullOrWhiteSpace(OpeningCutoffDop) && !Parse.TryDecimal(OpeningCutoffDop, out _)) return Fail(nameof(OpeningCutoffDop), "El saldo al corte en pesos no es válido.");
        if (!string.IsNullOrWhiteSpace(OpeningCutoffUsd) && !Parse.TryDecimal(OpeningCutoffUsd, out _)) return Fail(nameof(OpeningCutoffUsd), "El saldo al corte en dólares no es válido.");
        if (!string.IsNullOrWhiteSpace(OpeningDop) && !Parse.TryDecimal(OpeningDop, out _)) return Fail(nameof(OpeningDop), "El saldo actual en pesos no es válido.");
        if (!string.IsNullOrWhiteSpace(OpeningUsd) && !Parse.TryDecimal(OpeningUsd, out _)) return Fail(nameof(OpeningUsd), "El saldo actual en dólares no es válido.");
        if (!string.IsNullOrWhiteSpace(InstallmentLimit) && !Parse.TryDecimal(InstallmentLimit, out _)) return Fail(nameof(InstallmentLimit), "El monto de la línea de cuotas no es válido.");
        if (RewardsEnabled)
        {
            if (Parse.Decimal(RewardsSpendDop) <= 0) return Fail(nameof(RewardsSpendDop), "Indique cada cuántos pesos se genera el beneficio (ej. 100).");
            if (Parse.Decimal(RewardsPerSpend) <= 0) return Fail(nameof(RewardsPerSpend), "Indique cuántos puntos o millas se generan (ej. 1).");
            if (!string.IsNullOrWhiteSpace(RewardsBalance) && !Parse.TryDecimal(RewardsBalance, out _)) return Fail(nameof(RewardsBalance), "El saldo de puntos no es válido.");
        }
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var isNew = !IsExisting;
        Apply(_item);
        _item.BankId = SelectedBank!.Id;
        // Nuevo saldo de puntos (según el estado de cuenta): vale al último corte y reinicia los canjes.
        var rewardsBalance = Parse.Decimal(RewardsBalance);
        if (RewardsEnabled && (rewardsBalance != _loadedRewardsBalance || _item.RewardsBalanceDate is null))
        {
            var (lastCut, _) = CardCalculator.Cycles(_item, DateTime.Today, await planning.GetCalendarAsync());
            _item.RewardsBalance = rewardsBalance;
            _item.RewardsBalanceDate = lastCut.Cutoff;
            _item.RewardsRedeemed = 0;
        }
        await Db.SaveAsync(_item);
        if (!isNew) return;

        // Deuda existente al momento de registrar la tarjeta.
        var (last, _) = CardCalculator.Cycles(_item, DateTime.Today, await planning.GetCalendarAsync());
        foreach (var tx in CardCalculator.OpeningTransactions(_item.Id, last.Cutoff, DateTime.Today,
                     OpeningPair(OpeningCutoffDop, OpeningDop), OpeningPair(OpeningCutoffUsd, OpeningUsd)))
            await Db.SaveAsync(tx);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await Db.DeleteCardAsync(_item);
        return true;
    }
}

public partial class TransactionEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => Named("el movimiento de la tarjeta", Description);

    private CardTransaction _item = new();
    private int _cardId;
    private ScheduledItem? _scheduled;
    private CreditCard? _card;

    /// <summary>Monedas de la tarjeta: las dos solo si tiene doble saldo.</summary>
    public ObservableCollection<PickerOption> Currencies { get; } = [];
    [ObservableProperty] public partial bool ShowCurrency { get; set; }
    [ObservableProperty] public partial string CurrencyInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasCurrencyInfo { get; set; }
    public IReadOnlyList<PickerOption> Types => Options.TransactionTypes;
    public CategorySelector Categories { get; } = new();

    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedType { get; set; }
    [ObservableProperty] public partial bool IsCharge { get; set; } = true;
    [ObservableProperty] public partial bool ExcludeFromRewards { get; set; }

    partial void OnSelectedTypeChanged(PickerOption? value) => IsCharge = value?.Value != (int)TransactionType.Payment;

    public override void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        base.ApplyQueryAttributes(query);
        _cardId = query.TryGetValue("cardId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
        _scheduled = query.TryGetValue("item", out var it) ? it as ScheduledItem : null;
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<CardTransaction>(Id) ?? new()
            : _scheduled is not null ? PlanningService.BuildCardCharge(_scheduled)
            : new() { CreditCardId = _cardId };
        Title = IsExisting ? "Editar movimiento de la tarjeta" : _scheduled is not null ? "Confirmar cargo" : "Nuevo movimiento de la tarjeta";
        Date = _item.Date;
        Description = _item.Description;
        Amount = _item.Amount == 0 ? string.Empty : Parse.Text(_item.Amount);
        _card = _item.CreditCardId == 0 ? null : await db.GetAsync<CreditCard>(_item.CreditCardId);
        Currencies.Clear();
        foreach (var o in Options.Currencies.Where(o => _card is null || _card.Supports((Currency)o.Value)
                     || (IsExisting && o.Value == (int)_item.Currency))) // conservar la de un registro anterior
            Currencies.Add(o);
        if (!IsExisting && _scheduled is null && _card is not null && !_card.Supports(_item.Currency))
            _item.Currency = _card.MainCurrency;
        SelectedCurrency = Currencies.FirstOrDefault(o => o.Value == (int)_item.Currency) ?? Currencies.FirstOrDefault();
        ShowCurrency = Currencies.Count > 1;
        CurrencyInfo = _card is { IsDualCurrency: false } && Currencies.Count == 1
            ? $"Tarjeta sin doble saldo: opera solo en {Currencies[0].Name.ToLowerInvariant()}." : string.Empty;
        HasCurrencyInfo = CurrencyInfo.Length > 0;
        SelectedType = Options.Find(Types, (int)_item.Type);
        ExcludeFromRewards = _item.ExcludeFromRewards;
        await Categories.LoadAsync(db, CategoryKind.Expense, _item.CategoryId);
    }

    protected override string? Validate()
    {
        if (_item.CreditCardId == 0) return "Tarjeta no encontrada.";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
        var cur = (Currency)(SelectedCurrency?.Value ?? 0);
        if (_card is not null && !_card.Supports(cur) && !(IsExisting && cur == _item.Currency))
            return Options.CurrencyNotSupported(_card);
        return null;
    }

    protected override Task SaveItemAsync()
    {
        _item.Date = Date.Date;
        _item.Description = Description.Trim();
        _item.Amount = Parse.Decimal(Amount);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        _item.Type = (TransactionType)(SelectedType?.Value ?? 0);
        _item.CategoryId = IsCharge ? Categories.SelectedId : 0;
        _item.ExcludeFromRewards = IsCharge && ExcludeFromRewards;
        return db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(_item);
        return true;
    }
}

/// <summary>Fila de un cambio de tasa en el formulario del préstamo.</summary>
public class RateChangeRow(LoanRateChange change)
{
    public LoanRateChange Change { get; } = change;
    public string Text => $"Desde el mes {Change.FromMonth}: {Change.AnnualRate:0.##} % anual";
}

public partial class LoanEditViewModel(Database db) : BankPickerEditViewModel(db)
{
    protected override string DeleteSubject => Named("el préstamo", Name);

    private Loan _item = new();

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Frequencies => Options.LoanFrequencies;
    public IReadOnlyList<PickerOption> LoanTypes => Options.LoanTypes;
    [ObservableProperty] public partial PickerOption? SelectedLoanType { get; set; }
    public IReadOnlyList<PickerOption> InterestMethods => Options.LoanInterestMethods;
    [ObservableProperty] public partial PickerOption? SelectedInterestMethod { get; set; }

    partial void OnSelectedInterestMethodChanged(PickerOption? value) => CalculatePreview();

    /// <summary>La cuota del banco coincide con intereses por días reales / 360: la diferencia no son cargos.</summary>
    [ObservableProperty] public partial bool SuggestActualDays { get; set; }

    /// <summary>Aplica la sugerencia: intereses por días reales / 360 y sin otros cargos.</summary>
    [RelayCommand]
    private void UseActualDays()
    {
        SelectedInterestMethod = Options.Find(InterestMethods, (int)LoanInterestMethod.ActualDays360);
        HasOtherCharges = false;
        CalculatePreview();
    }
    public IReadOnlyList<PickerOption> Reminders => Options.Reminders;
    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedReminder { get; set; }
    [ObservableProperty] public partial string Principal { get; set; } = string.Empty;
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string TermMonths { get; set; } = "12";
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial PickerOption? SelectedFrequency { get; set; }
    [ObservableProperty] public partial string PaymentDay { get; set; } = "15";
    [ObservableProperty] public partial string SecondPaymentDay { get; set; } = "30";
    [ObservableProperty] public partial bool IsSemiMonthly { get; set; }
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;

    // Datos conocidos: tasa (se calcula la cuota) o cuota (se calcula la tasa)
    private const int ModeRate = 0, ModePayment = 1;
    public ObservableCollection<ChipOption> InputModes { get; } =
    [
        new(ModeRate, "Conozco la tasa"),
        new(ModePayment, "Conozco la cuota")
    ];
    [ObservableProperty] public partial bool IsPaymentMode { get; set; }
    public bool IsRateMode => !IsPaymentMode;
    [ObservableProperty] public partial string KnownPayment { get; set; } = string.Empty;

    /// <summary>Cuota que cobra el banco (con seguros). Vacío = no indicada.</summary>
    [ObservableProperty] public partial string BankPayment { get; set; } = string.Empty;

    /// <summary>La cuota del banco es distinta de la calculada con la tasa (incluye seguros o comisiones).</summary>
    [ObservableProperty] public partial bool HasOtherCharges { get; set; }

    partial void OnHasOtherChargesChanged(bool value) => CalculatePreview();

    public string OtherChargesHint => SelectedLoanType?.Value switch
    {
        (int)LoanType.Auto => "En préstamos vehiculares suele incluir el seguro del vehículo y el seguro de vida.",
        (int)LoanType.Mortgage => "En préstamos hipotecarios suele incluir el seguro de vida y el de incendio.",
        _ => "En préstamos de consumo suele incluir el seguro de vida de deudor."
    } + " La diferencia se toma como gastos o comisiones prorrateados en cada cuota: sale de su cuenta, pero no reduce la deuda.";

    partial void OnSelectedLoanTypeChanged(PickerOption? value) => OnPropertyChanged(nameof(OtherChargesHint));

    /// <summary>Cuotas ya pagadas (préstamos que ya tienen tiempo). Vacío = no indicado.</summary>
    [ObservableProperty] public partial string PaidInstallments { get; set; } = string.Empty;

    private BusinessCalendar _calendar = new([]);

    partial void OnIsPaymentModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRateMode));
        foreach (var m in InputModes)
            m.IsSelected = m.Value == (value ? ModePayment : ModeRate);
    }

    [RelayCommand]
    private void SelectInputMode(ChipOption? chip)
    {
        if (chip is null) return;
        var toPayment = chip.Value == ModePayment;
        if (toPayment == IsPaymentMode) return;
        // Al cambiar de modo, rellenar el dato que pasa a ser conocido con el valor calculado.
        var temp = new Loan();
        Apply(temp);
        if (toPayment && string.IsNullOrWhiteSpace(KnownPayment) && temp.Principal > 0 && Parse.TryDecimal(AnnualRate, out _))
            KnownPayment = Parse.Text(LoanCalculator.Payment(temp));
        else if (!toPayment && IsPaymentMode && temp.Principal > 0 && ComputedRate(temp) is { } r)
            AnnualRate = Parse.Text(r);
        IsPaymentMode = toPayment;
        CalculatePreview();
    }

    /// <summary>Tasa calculada desde la cuota indicada (modo "conozco la cuota").</summary>
    private decimal? ComputedRate(Loan l) =>
        Parse.TryDecimal(KnownPayment, out var pay)
            ? LoanCalculator.AnnualRateForPayment(l, pay)
            : null;

    // Tasa variable: tramos "a partir del mes N, tasa X%"
    public ObservableCollection<RateChangeRow> RateChanges { get; } = [];
    [ObservableProperty] public partial string NewChangeMonth { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewChangeRate { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasRateChanges { get; set; }

    protected override string AfterDeleteRoute => IsExisting ? "../.." : "..";

    partial void OnSelectedFrequencyChanged(PickerOption? value) => IsSemiMonthly = value?.Value == (int)LoanFrequency.SemiMonthly;

    private void SetRateChanges(IEnumerable<LoanRateChange> changes)
    {
        RateChanges.Clear();
        foreach (var c in changes.OrderBy(c => c.FromMonth))
            RateChanges.Add(new RateChangeRow(c));
        HasRateChanges = RateChanges.Count > 0;
    }

    [RelayCommand]
    private async Task AddRateChange()
    {
        var term = Parse.Int(TermMonths);
        var month = Parse.Int(NewChangeMonth);
        if (month < 2 || (term > 0 && month > term))
        {
            await AlertAsync($"Indique el mes desde el que cambia la tasa (entre 2 y {Math.Max(2, term)}). "
                             + "Ej.: si los primeros 36 meses son a una tasa, el cambio es a partir del mes 37.");
            return;
        }
        if (!Parse.TryDecimal(NewChangeRate, out var rate) || rate < 0)
        {
            await AlertAsync("Indique la nueva tasa anual (%).");
            return;
        }
        var list = RateChanges.Select(r => r.Change).Where(c => c.FromMonth != month).Append(new LoanRateChange(month, rate));
        SetRateChanges(list);
        NewChangeMonth = NewChangeRate = string.Empty;
        CalculatePreview();
    }

    [RelayCommand]
    private void RemoveRateChange(RateChangeRow? row)
    {
        if (row is null) return;
        SetRateChanges(RateChanges.Select(r => r.Change).Where(c => c != row.Change).ToList());
        CalculatePreview();
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<Loan>(Id) ?? new() : new();
        Title = IsExisting ? "Editar préstamo" : "Nuevo préstamo";
        await LoadBanksAsync(_item.BankId);
        Accounts.Clear();
        foreach (var a in await AccountChoice.LoadAsync(Db, "(Sin cuenta)"))
            Accounts.Add(a);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == _item.AccountId) ?? Accounts[0];
        Name = _item.Name;
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        SelectedReminder = Options.Find(Reminders, _item.ReminderDaysBefore);
        Principal = _item.Principal == 0 ? string.Empty : Parse.Text(_item.Principal);
        AnnualRate = _item.AnnualRate == 0 && !IsExisting ? string.Empty : Parse.Text(_item.AnnualRate);
        TermMonths = _item.TermMonths.ToString();
        StartDate = _item.StartDate;
        SelectedFrequency = Options.Find(Frequencies, (int)_item.Frequency);
        PaymentDay = _item.PaymentDay.ToString();
        SecondPaymentDay = _item.SecondPaymentDay.ToString();
        SetRateChanges(LoanCalculator.RateChanges(_item));
        NewChangeMonth = NewChangeRate = string.Empty;
        PaidInstallments = _item.PaidInstallments?.ToString() ?? string.Empty;
        BankPayment = _item.BankPayment > 0 ? Parse.Text(_item.BankPayment) : string.Empty;
        HasOtherCharges = _item.BankPayment > 0;
        SelectedLoanType = Options.Find(LoanTypes, (int)_item.LoanType);
        // Préstamos nuevos: días reales / 360, como la banca en RD. Los existentes conservan su método.
        SelectedInterestMethod = Options.Find(InterestMethods,
            (int)(IsExisting ? _item.InterestMethod : LoanInterestMethod.ActualDays360));
        KnownPayment = string.Empty;
        IsPaymentMode = false;
        OnIsPaymentModeChanged(false);
        _calendar = new BusinessCalendar(await Db.GetAllAsync<Holiday>());
        CalculatePreview();
    }

    private void Apply(Loan l)
    {
        l.Name = Name.Trim();
        l.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        l.Principal = Parse.Decimal(Principal);
        l.TermMonths = Math.Max(1, Parse.Int(TermMonths, 12));
        l.StartDate = StartDate.Date;
        l.Frequency = (LoanFrequency)(SelectedFrequency?.Value ?? 0);
        l.InterestMethod = (LoanInterestMethod)(SelectedInterestMethod?.Value ?? 0);
        // Con la cuota conocida, la tasa se deduce de monto, cuota y plazo.
        l.AnnualRate = IsPaymentMode ? ComputedRate(l) ?? 0 : Parse.Decimal(AnnualRate);
        l.PaidInstallments = string.IsNullOrWhiteSpace(PaidInstallments) ? null : Math.Max(0, Parse.Int(PaidInstallments));
        l.PaymentDay = Math.Clamp(Parse.Int(PaymentDay, 15), 1, 31);
        l.SecondPaymentDay = Math.Clamp(Parse.Int(SecondPaymentDay, 30), 1, 31);
        l.AccountId = SelectedAccount?.Id ?? 0;
        l.ReminderDaysBefore = SelectedReminder?.Value ?? -1;
        l.RateChanges = LoanCalculator.FormatRateChanges(RateChanges.Select(r => r.Change));
        l.BankPayment = HasOtherCharges && Parse.TryDecimal(BankPayment, out var bank) && bank > 0 ? bank : 0;
        l.LoanType = (LoanType)(SelectedLoanType?.Value ?? 0);
    }

    [RelayCommand]
    private void CalculatePreview()
    {
        var temp = new Loan();
        Apply(temp);
        SuggestActualDays = false;
        if (temp.Principal <= 0)
        {
            Preview = IsPaymentMode
                ? "Indique monto, cuota y plazo para calcular la tasa."
                : "Indique monto, tasa y plazo para calcular la cuota.";
            return;
        }
        var c = temp.Currency;
        var sb = new System.Text.StringBuilder();
        if (IsPaymentMode)
        {
            if (!Parse.TryDecimal(KnownPayment, out var pay) || pay <= 0)
            {
                Preview = "Indique la cuota que paga.";
                return;
            }
            if (ComputedRate(temp) is not { } rate)
            {
                Preview = $"Con una cuota de {Money.Format(pay, c)} no se cubre el monto en {LoanCalculator.Installments(temp)} pagos. Revise los datos.";
                return;
            }
            sb.AppendLine($"Tasa calculada: {rate:0.####} % anual");
        }

        var schedule = LoanCalculator.Schedule(temp, _calendar);
        var n = schedule.Count;
        var total = schedule.Sum(r => r.Payment);
        var periods = LoanCalculator.RatePeriods(temp, schedule);
        sb.AppendLine(periods.Count <= 1
            ? $"Cuota: {Money.Format(LoanCalculator.Payment(temp), c)} × {n} pagos"
            : string.Join("\n", periods.Select(p =>
                $"Meses {p.FromMonth}–{p.ToMonth} al {p.AnnualRate:0.##} %: cuota {Money.Format(p.Payment, c)}")));
        var charges = LoanCalculator.ChargesPerPayment(temp);
        if (temp.BankPayment > 0)
        {
            var financial = LoanCalculator.Payment(temp);
            sb.AppendLine(temp.BankPayment < financial
                ? $"⚠ La cuota del banco ({Money.Format(temp.BankPayment, c)}) es menor que la de capital e intereses ({Money.Format(financial, c)}). Revise la tasa o la cuota."
                : $"Cuota del banco: {Money.Format(temp.BankPayment, c)} = capital e intereses {Money.Format(financial, c)} + otros (seguros, comisiones) {Money.Format(charges, c)}");

            // ¿La diferencia es solo la forma de calcular los intereses?
            if (temp.InterestMethod != LoanInterestMethod.ActualDays360 && temp.BankPayment != financial)
            {
                var byDays = new Loan();
                Apply(byDays);
                byDays.InterestMethod = LoanInterestMethod.ActualDays360;
                if (LoanCalculator.Payment(byDays) == temp.BankPayment)
                {
                    SuggestActualDays = true;
                    sb.AppendLine("💡 La cuota del banco coincide exactamente con intereses por días reales / 360: la diferencia no es un seguro ni una comisión.");
                }
            }
        }
        sb.AppendLine($"Total a pagar: {Money.Format(total + charges * n, c)}" + (charges > 0 ? $" (incluye {Money.Format(charges * n, c)} en otros cargos)" : string.Empty));
        sb.Append($"Intereses: {Money.Format(total - temp.Principal, c)}");

        // Préstamo con tiempo: cuotas pagadas, balance y próxima cuota.
        if (temp.PaidInstallments is { } k && k > 0 && k <= n)
        {
            sb.AppendLine().AppendLine();
            sb.AppendLine($"Pagadas: {k} de {n} cuotas · Saldo pendiente: {Money.Format(LoanCalculator.CurrentBalance(schedule, temp), c)}");
            if (k == n)
                sb.Append("El préstamo quedaría saldado.");
            else
            {
                var next = schedule[k];
                sb.Append($"Próxima: cuota {next.Number} el {Money.Date(next.Date)} por {Money.Format(next.TotalPayment, c)}");
                if (next.Date < DateTime.Today.AddDays(-PlanningService.LookbackDays))
                    sb.Append($"\n⚠ Según la fecha de desembolso, esa cuota venció hace más de un mes. Verifique la fecha o el número de cuotas pagadas.");
            }
        }
        Preview = sb.ToString();
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique un nombre para el préstamo.");
        if (!Parse.TryDecimal(Principal, out var p) || p <= 0) return Fail(nameof(Principal), "Indique el monto del préstamo.");
        if (Parse.Int(TermMonths) <= 0) return Fail(nameof(TermMonths), "Indique el plazo en meses.");
        var temp = new Loan();
        Apply(temp);
        if (IsPaymentMode)
        {
            if (!Parse.TryDecimal(KnownPayment, out var pay) || pay <= 0) return Fail(nameof(KnownPayment), "Indique la cuota que paga.");
            if (ComputedRate(temp) is null) return "La cuota indicada no alcanza para pagar el monto en el plazo. Revise monto, cuota y plazo.";
        }
        else if (!Parse.TryDecimal(AnnualRate, out var r) || r < 0) return Fail(nameof(AnnualRate), "Indique la tasa de interés anual.");
        if (!string.IsNullOrWhiteSpace(PaidInstallments)
            && (!int.TryParse(PaidInstallments.Trim(), out var paid) || paid < 0 || paid > LoanCalculator.Installments(temp))) return Fail(nameof(PaidInstallments), $"Las cuotas pagadas deben estar entre 0 y {LoanCalculator.Installments(temp)}.");
        if (RateChanges.FirstOrDefault(rc => rc.Change.FromMonth > Parse.Int(TermMonths)) is { } beyond) return Fail(nameof(TermMonths), $"El cambio de tasa del mes {beyond.Change.FromMonth} supera el plazo de {Parse.Int(TermMonths)} meses. Quítelo o ajuste el plazo.");
        if (HasOtherCharges && temp.BankPayment <= 0) return Fail(nameof(BankPayment), "Indique la cuota que cobra el banco o desmarque la casilla.");
        if (temp.BankPayment > 0 && temp.Principal > 0 && temp.BankPayment < LoanCalculator.Payment(temp))
            return Fail(nameof(BankPayment), $"La cuota del banco no puede ser menor que la cuota de capital e intereses ({Money.Format(LoanCalculator.Payment(temp), temp.Currency)}). Revise la tasa o la cuota.");
        if (Parse.Int(PaymentDay) is < 1 or > 31) return Fail(nameof(PaymentDay), "El día de pago debe estar entre 1 y 31.");
        if (SelectedAccount?.Account is { } acc && acc.Currency != (Currency)(SelectedCurrency?.Value ?? 0)) return Fail(nameof(SelectedAccount), "La cuenta de pago debe estar en la misma moneda que el préstamo.");
        return null;
    }

    protected override Task SaveItemAsync()
    {
        Apply(_item);
        _item.BankId = SelectedBank?.Id ?? 0;
        return Db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await Db.DeleteAsync(_item);
        return true;
    }
}

/// <summary>Formulario compartido para ingresos y gastos recurrentes (parte no genérica, usada por la vista).</summary>
public abstract partial class RecurringFormViewModel : EditViewModelBase
{
    public IReadOnlyList<PickerOption> Frequencies => Options.Frequencies;
    public IReadOnlyList<PickerOption> Reminders => Options.Reminders;
    public ObservableCollection<AccountChoice> Accounts { get; } = [];
    public CategorySelector Categories { get; } = new();

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedFrequency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedReminder { get; set; }
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool HasEndDate { get; set; }
    [ObservableProperty] public partial DateTime EndDate { get; set; } = DateTime.Today.AddYears(1);
    [ObservableProperty] public partial string Day1 { get; set; } = "15";
    [ObservableProperty] public partial string Day2 { get; set; } = "30";
    [ObservableProperty] public partial bool IsActive { get; set; } = true;

    [ObservableProperty] public partial bool ShowDay1 { get; set; }
    [ObservableProperty] public partial bool ShowDay2 { get; set; }
    [ObservableProperty] public partial string StartDateLabel { get; set; } = "Fecha de inicio";
    [ObservableProperty] public partial bool AutoConfirm { get; set; }

    // Pago con tarjeta (solo gastos / suscripciones)
    public ObservableCollection<CreditCard> Cards { get; } = [];
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    [ObservableProperty] public partial bool PayWithCard { get; set; }
    [ObservableProperty] public partial bool PayWithAccount { get; set; } = true;
    [ObservableProperty] public partial CreditCard? SelectedCard { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedCardCurrency { get; set; }

    // Plantillas rápidas (suscripciones)
    public ObservableCollection<ChipOption> Presets { get; } = [];
    public bool ShowPresets => Presets.Count > 0;

    public abstract string AccountLabel { get; }
    public virtual bool CanPayWithCard => false;
    public virtual string AutoConfirmText => "Registrar automáticamente en su fecha";

    // Quincenal dividido (salario): el monto es mensual y se reparte entre las dos fechas.
    public virtual bool CanSplitSemiMonthly => false;
    [ObservableProperty] public partial bool SplitSemiMonthly { get; set; }
    [ObservableProperty] public partial bool ShowSplit { get; set; }
    [ObservableProperty] public partial string SplitInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial string AmountLabel { get; set; } = "Monto";
    [ObservableProperty] public partial string Day1Label { get; set; } = "Día del mes";

    // Monto variable (comisiones, cashback, descuentos): se estima y se pide el real al confirmar.
    [ObservableProperty] public partial bool IsVariable { get; set; }
    [ObservableProperty] public partial bool EstimateFromHistory { get; set; } = true;
    [ObservableProperty] public partial string VariableInfo { get; set; } = string.Empty;
    public bool ShowAutoConfirm => !IsVariable;
    /// <summary>Montos registrados de este recurrente, del más reciente al más viejo.</summary>
    protected List<decimal> History { get; set; } = [];

    partial void OnIsVariableChanged(bool value)
    {
        if (value) AutoConfirm = false;
        OnPropertyChanged(nameof(ShowAutoConfirm));
        UpdateSplit();
    }

    partial void OnEstimateFromHistoryChanged(bool value) => UpdateSplit();

    private void UpdateVariableInfo()
    {
        if (!IsVariable) { VariableInfo = string.Empty; return; }
        var cur = SelectedAccount?.Currency ?? Currency.DOP;
        var avg = PlanningService.VariableEstimate(History);
        var n = Math.Min(History.Count, PlanningService.VariableHistoryCount);
        VariableInfo = "Al confirmarlo en Inicio se le pedirá el monto real. "
            + (!EstimateFromHistory ? "Las proyecciones usan el monto estimado."
               : avg is { } a ? $"Las proyecciones usan el promedio de los últimos {(n == 1 ? "registro" : $"{n} registros")}: {Money.Format(a, cur)}."
               : "Las proyecciones usan el monto estimado hasta que registre el primero; luego, el promedio de los últimos 3.");
    }

    partial void OnSplitSemiMonthlyChanged(bool value) => UpdateSplit();
    partial void OnAmountChanged(string value) => UpdateSplit();
    partial void OnDay1Changed(string value) => UpdateSplit();
    partial void OnDay2Changed(string value) => UpdateSplit();

    protected void UpdateSplit()
    {
        var semi = (Frequency)(SelectedFrequency?.Value ?? (int)Frequency.Monthly) == Frequency.SemiMonthly;
        ShowSplit = CanSplitSemiMonthly && semi;
        var split = ShowSplit && SplitSemiMonthly;
        AmountLabel = (split ? "Monto mensual" : semi ? "Monto de cada quincena" : "Monto") + (IsVariable ? " estimado" : "");
        Day1Label = semi ? "Día de la primera quincena" : "Día del mes";
        UpdateVariableInfo();
        var cur = SelectedAccount?.Currency ?? Currency.DOP;
        if (!semi || !Parse.TryDecimal(Amount, out var a) || a <= 0) { SplitInfo = string.Empty; return; }
        var d1 = Math.Clamp(Parse.Int(Day1, 15), 1, 31);
        var d2 = Math.Clamp(Parse.Int(Day2, 30), 1, 31);
        if (d1 > d2) (d1, d2) = (d2, d1);
        if (split)
        {
            var first = Math.Round(a / 2, 2, MidpointRounding.AwayFromZero);
            SplitInfo = $"Se recibirán {Money.Format(first, cur)} el día {d1} y {Money.Format(a - first, cur)} el día {d2} (total {Money.Format(a, cur)} al mes).";
        }
        else
            SplitInfo = $"{Money.Format(a, cur)} el día {d1} y otros {Money.Format(a, cur)} el día {d2} (total {Money.Format(a * 2, cur)} al mes).";
    }

    // Monedas permitidas por la tarjeta elegida (sin doble saldo: solo la suya).
    public ObservableCollection<PickerOption> CardCurrencies { get; } = [];
    [ObservableProperty] public partial bool ShowCardCurrency { get; set; }

    partial void OnSelectedCardChanged(CreditCard? value)
    {
        var keep = SelectedCardCurrency?.Value;
        CardCurrencies.Clear();
        foreach (var o in Options.CardCurrencies(value)) CardCurrencies.Add(o);
        SelectedCardCurrency = CardCurrencies.FirstOrDefault(o => o.Value == keep) ?? CardCurrencies.FirstOrDefault();
        ShowCardCurrency = CardCurrencies.Count > 1;
    }

    partial void OnPayWithCardChanged(bool value) => PayWithAccount = !value;

    [RelayCommand]
    private void SelectPreset(ChipOption? chip)
    {
        if (chip is null) return;
        foreach (var c in Presets) c.IsSelected = c == chip;
        Name = chip.Name;
    }

    partial void OnSelectedFrequencyChanged(PickerOption? value)
    {
        var f = (Frequency)(value?.Value ?? (int)Frequency.Monthly);
        ShowDay1 = f is Frequency.Monthly or Frequency.SemiMonthly;
        ShowDay2 = f == Frequency.SemiMonthly;
        UpdateSplit();
        StartDateLabel = f switch
        {
            Frequency.Once => "Fecha",
            Frequency.Yearly => "Fecha (se repite cada año)",
            Frequency.Weekly or Frequency.Biweekly => "Primera fecha",
            _ => "Vigente desde"
        };
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique una descripción.");
        if (IsVariable)
        {
            if (!string.IsNullOrWhiteSpace(Amount) && (!Parse.TryDecimal(Amount, out var est) || est < 0)) return Fail(nameof(Amount), "El monto estimado no es válido.");
        }
        else if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
        if (PayWithCard && SelectedCard is null) return Fail(nameof(SelectedCard), "Seleccione la tarjeta (regístrela primero en Tarjetas).");
        if (PayWithCard && SelectedCardCurrency is { } cc && !SelectedCard!.Supports((Currency)cc.Value)) return Fail(nameof(SelectedCardCurrency), Options.CurrencyNotSupported(SelectedCard!));
        if (!PayWithCard && SelectedAccount?.Account is null) return Fail(nameof(SelectedAccount), "Seleccione la cuenta asociada (regístrela primero en Cuentas).");
        if (ShowDay1 && Parse.Int(Day1) is < 1 or > 31) return Fail(nameof(Day1), "El día debe estar entre 1 y 31.");
        if (ShowDay2 && Parse.Int(Day2) is < 1 or > 31) return Fail(nameof(Day2), "El segundo día debe estar entre 1 y 31.");
        if (HasEndDate && EndDate.Date < StartDate.Date) return Fail(nameof(EndDate), "La fecha final es anterior a la inicial.");
        return null;
    }
}

public abstract class RecurringEditViewModel<T>(Database db) : RecurringFormViewModel where T : RecurringItem, new()
{
    protected T Item { get; private set; } = new();

    protected abstract string Noun { get; }
    protected abstract CategoryKind CategoryKind { get; }

    protected override async Task LoadItemAsync()
    {
        Item = IsExisting ? await db.GetAsync<T>(Id) ?? new() : new();
        Title = IsExisting ? $"Editar {Noun}" : $"Nuevo {Noun}";
        Accounts.Clear();
        foreach (var a in await AccountChoice.LoadAsync(db))
            Accounts.Add(a);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == Item.AccountId) ?? Accounts.FirstOrDefault();
        Cards.Clear();
        if (CanPayWithCard)
            foreach (var c in (await db.GetAllAsync<CreditCard>()).OrderBy(c => c.Name))
                Cards.Add(c);
        await Categories.LoadAsync(db, CategoryKind, Item.CategoryId);
        Name = Item.Name;
        Amount = Item.Amount == 0 ? string.Empty : Parse.Text(Item.Amount);
        SelectedFrequency = Options.Find(Frequencies, (int)Item.Frequency);
        SelectedReminder = Options.Find(Reminders, Item.ReminderDaysBefore);
        StartDate = Item.StartDate;
        HasEndDate = Item.EndDate.HasValue;
        EndDate = Item.EndDate ?? DateTime.Today.AddYears(1);
        Day1 = Item.Day1.ToString();
        Day2 = Item.Day2.ToString();
        IsActive = Item.IsActive;
        AutoConfirm = Item.AutoConfirm;
        History = IsExisting
            ? PlanningService.RecurringHistory(await db.GetAllAsync<AccountMovement>(), await db.GetAllAsync<CardTransaction>())
                .GetValueOrDefault((Item.KindOf(), Item.Id)) ?? []
            : [];
        IsVariable = Item.IsVariable;
        EstimateFromHistory = Item.EstimateFromHistory;
        SplitSemiMonthly = IsExisting ? Item.SplitSemiMonthly : CanSplitSemiMonthly;
        await LoadExtraAsync(Item);
        SelectedCardCurrency = CardCurrencies.FirstOrDefault(o => o.Value == (int)Item.Currency) ?? CardCurrencies.FirstOrDefault();
    }

    protected virtual Task LoadExtraAsync(T item) => Task.CompletedTask;
    protected virtual void SaveExtra(T item) { }

    protected override Task SaveItemAsync()
    {
        Item.Name = Name.Trim();
        Item.Amount = Parse.Decimal(Amount);
        if (PayWithCard)
        {
            Item.AccountId = SelectedAccount?.Id ?? 0;
            Item.Currency = (Currency)(SelectedCardCurrency?.Value ?? 0);
        }
        else
        {
            Item.AccountId = SelectedAccount!.Id;
            Item.Currency = SelectedAccount.Currency;
        }
        Item.CategoryId = Categories.SelectedId;
        Item.Frequency = (Frequency)(SelectedFrequency?.Value ?? (int)Frequency.Monthly);
        Item.ReminderDaysBefore = SelectedReminder?.Value ?? -1;
        Item.StartDate = StartDate.Date;
        Item.EndDate = HasEndDate ? EndDate.Date : null;
        Item.Day1 = Math.Clamp(Parse.Int(Day1, 15), 1, 31);
        Item.Day2 = Math.Clamp(Parse.Int(Day2, 30), 1, 31);
        Item.IsActive = IsActive;
        Item.IsVariable = IsVariable;
        Item.EstimateFromHistory = EstimateFromHistory;
        Item.AutoConfirm = AutoConfirm && !IsVariable;
        Item.SplitSemiMonthly = ShowSplit && SplitSemiMonthly;
        SaveExtra(Item);
        return db.SaveAsync(Item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(Item);
        return true;
    }
}

public class IncomeEditViewModel(Database db) : RecurringEditViewModel<Income>(db)
{
    protected override string DeleteSubject => Named("el ingreso", Name);

    public override bool CanSplitSemiMonthly => true;
    public override string AccountLabel => "Cuenta donde se recibe";
    protected override string Noun => "ingreso";
    protected override CategoryKind CategoryKind => CategoryKind.Income;
}

public class ExpenseEditViewModel(Database db) : RecurringEditViewModel<RecurringExpense>(db)
{
    protected override string DeleteSubject => Named("el gasto recurrente", Name);

    public override string AccountLabel => "Cuenta de donde se paga";
    public override bool CanPayWithCard => true;
    protected override string Noun => "gasto recurrente";
    protected override CategoryKind CategoryKind => CategoryKind.Expense;

    protected override Task LoadExtraAsync(RecurringExpense item)
    {
        PayWithCard = item.CreditCardId != 0;
        SelectedCard = Cards.FirstOrDefault(c => c.Id == item.CreditCardId) ?? Cards.FirstOrDefault();
        return Task.CompletedTask;
    }

    protected override void SaveExtra(RecurringExpense item) =>
        item.CreditCardId = PayWithCard ? SelectedCard?.Id ?? 0 : 0;
}

/// <summary>Suscripciones (Netflix, Spotify…): gasto recurrente con plantillas y cargo automático.</summary>
public class SubscriptionEditViewModel(Database db) : ExpenseEditViewModel(db)
{
    protected override string DeleteSubject => Named("la suscripción", Name);

    private static readonly string[] PresetNames =
    [
        "Netflix", "Spotify", "YouTube Premium", "Disney+", "Max", "Prime Video", "Apple Music",
        "iCloud+", "Google One", "ChatGPT Plus", "Microsoft 365", "Xbox Game Pass", "PlayStation Plus", "Gimnasio"
    ];

    private readonly Database _db = db;

    public override string AutoConfirmText => "Cargo automático (se registra solo en su fecha)";
    protected override string Noun => "suscripción";

    protected override async Task LoadExtraAsync(RecurringExpense item)
    {
        await base.LoadExtraAsync(item);
        Title = IsExisting ? "Editar suscripción" : "Nueva suscripción";
        Presets.Clear();
        if (!IsExisting)
        {
            foreach (var (n, i) in PresetNames.Select((n, i) => (n, i)))
                Presets.Add(new ChipOption(i, n));
            OnPropertyChanged(nameof(ShowPresets));

            // Valores por defecto pensados para suscripciones.
            AutoConfirm = true;
            Day1 = DateTime.Today.Day.ToString();
            PayWithCard = Cards.Count > 0;
            var cats = await _db.GetAllAsync<Category>();
            var sub = cats.FirstOrDefault(c => c.ParentId != 0 && c.Name == "Suscripciones");
            if (sub is not null) await Categories.LoadAsync(_db, CategoryKind.Expense, sub.Id);
        }
    }

    protected override void SaveExtra(RecurringExpense item)
    {
        base.SaveExtra(item);
        item.IsSubscription = true;
    }
}

public partial class CategoryEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => Named("la categoría", Name);

    private static readonly Category NoParent = new() { Id = 0, Name = "(Ninguna — es categoría principal)" };
    private Category _item = new();
    private List<Category> _all = [];

    public IReadOnlyList<PickerOption> Kinds => Options.CategoryKinds;
    public ObservableCollection<Category> Parents { get; } = [];

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedKind { get; set; }
    [ObservableProperty] public partial Category? SelectedParent { get; set; }

    partial void OnSelectedKindChanged(PickerOption? value) => FillParents(SelectedParent?.Id ?? 0);

    private void FillParents(int selectedId)
    {
        var kind = (CategoryKind)(SelectedKind?.Value ?? 0);
        Parents.Clear();
        Parents.Add(NoParent);
        var hasChildren = _item.Id != 0 && _all.Any(c => c.ParentId == _item.Id);
        if (!hasChildren) // una categoría con subcategorías no puede volverse subcategoría
            foreach (var p in _all.Where(c => c.ParentId == 0 && c.Kind == kind && c.Id != _item.Id).OrderBy(c => c.Name))
                Parents.Add(p);
        SelectedParent = Parents.FirstOrDefault(p => p.Id == selectedId) ?? NoParent;
    }

    protected override async Task LoadItemAsync()
    {
        _all = await db.GetAllAsync<Category>();
        _item = IsExisting ? _all.FirstOrDefault(c => c.Id == Id) ?? new() : new();
        Title = IsExisting ? "Editar categoría" : "Nueva categoría";
        Name = _item.Name;
        SelectedKind = Options.Find(Kinds, (int)_item.Kind);
        FillParents(_item.ParentId);
    }

    protected override string? Validate() => string.IsNullOrWhiteSpace(Name) ? Fail(nameof(Name), "Indique el nombre.") : null;

    protected override Task SaveItemAsync()
    {
        _item.Name = Name.Trim();
        _item.Kind = (CategoryKind)(SelectedKind?.Value ?? 0);
        _item.ParentId = SelectedParent?.Id ?? 0;
        return db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        if (_all.Any(c => c.ParentId == _item.Id) &&
            !await ConfirmAsync("También se eliminarán sus subcategorías. ¿Continuar?"))
            return false;
        await db.DeleteCategoryAsync(_item);
        return true;
    }
}
