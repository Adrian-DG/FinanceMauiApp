using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public partial class BankEditViewModel(Database db) : EditViewModelBase
{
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

    protected override string? Validate() => string.IsNullOrWhiteSpace(Name) ? "Indique el nombre del banco." : null;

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
            await AlertAsync($"Este banco tiene {usage} cuenta(s), tarjeta(s) o préstamo(s) asociados. Elimínelos o reasígnelos primero.");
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

public partial class AccountEditViewModel(Database db) : BankPickerEditViewModel(db)
{
    private SavingsAccount _item = new();

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string AccountNumber { get; set; } = string.Empty;
    [ObservableProperty] public partial string Balance { get; set; } = "0";
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<SavingsAccount>(Id) ?? new() : new();
        Title = IsExisting ? "Editar cuenta" : "Nueva cuenta de ahorro";
        await LoadBanksAsync(_item.BankId);
        Name = _item.Name;
        AccountNumber = _item.AccountNumber ?? string.Empty;
        Balance = Parse.Text(_item.Balance);
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
    }

    protected override string? Validate()
    {
        if (SelectedBank is null) return "Seleccione el banco (regístrelo primero en Bancos).";
        if (string.IsNullOrWhiteSpace(Name)) return "Indique el nombre de la cuenta.";
        if (!Parse.TryDecimal(Balance, out _)) return "El balance no es un número válido.";
        return null;
    }

    protected override Task SaveItemAsync()
    {
        _item.BankId = SelectedBank!.Id;
        _item.Name = Name.Trim();
        _item.AccountNumber = AccountNumber.Trim();
        _item.Balance = Parse.Decimal(Balance);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        return Db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await Db.DeleteAsync(_item);
        return true;
    }
}

public partial class CardEditViewModel(Database db, PlanningService planning) : BankPickerEditViewModel(db)
{
    private CreditCard _item = new();

    public IReadOnlyList<PickerOption> Adjustments => Options.Adjustments;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastFourDigits { get; set; } = string.Empty;
    [ObservableProperty] public partial string CutoffDay { get; set; } = "15";
    [ObservableProperty] public partial string PaymentDueDays { get; set; } = "20";
    [ObservableProperty] public partial PickerOption? CutoffAdjustment { get; set; }
    [ObservableProperty] public partial PickerOption? PaymentAdjustment { get; set; }
    [ObservableProperty] public partial string LimitDop { get; set; } = "0";
    [ObservableProperty] public partial string LimitUsd { get; set; } = "0";
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;

    // Al eliminar, la página de detalle ya no existe: volver dos niveles.
    protected override string AfterDeleteRoute => "../..";

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<CreditCard>(Id) ?? new() : new();
        Title = IsExisting ? "Editar tarjeta" : "Nueva tarjeta de crédito";
        await LoadBanksAsync(_item.BankId);
        Name = _item.Name;
        LastFourDigits = _item.LastFourDigits ?? string.Empty;
        CutoffDay = _item.CutoffDay.ToString();
        PaymentDueDays = _item.PaymentDueDays.ToString();
        CutoffAdjustment = Options.Find(Adjustments, (int)_item.CutoffAdjustment);
        PaymentAdjustment = Options.Find(Adjustments, (int)_item.PaymentAdjustment);
        LimitDop = Parse.Text(_item.LimitDop);
        LimitUsd = Parse.Text(_item.LimitUsd);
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
        c.LimitDop = Parse.Decimal(LimitDop);
        c.LimitUsd = Parse.Decimal(LimitUsd);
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
    }

    protected override string? Validate()
    {
        if (SelectedBank is null) return "Seleccione el banco (regístrelo primero en Bancos).";
        if (string.IsNullOrWhiteSpace(Name)) return "Indique el nombre de la tarjeta.";
        var day = Parse.Int(CutoffDay);
        if (day is < 1 or > 31) return "El día de corte debe estar entre 1 y 31.";
        if (Parse.Int(PaymentDueDays, -1) is < 0 or > 60) return "Los días para pagar deben estar entre 0 y 60.";
        return null;
    }

    protected override Task SaveItemAsync()
    {
        Apply(_item);
        _item.BankId = SelectedBank!.Id;
        return Db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await Db.DeleteCardAsync(_item);
        return true;
    }
}

public partial class TransactionEditViewModel(Database db) : EditViewModelBase
{
    private CardTransaction _item = new();
    private int _cardId;

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Types => Options.TransactionTypes;

    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedType { get; set; }

    public override void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        base.ApplyQueryAttributes(query);
        _cardId = query.TryGetValue("cardId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<CardTransaction>(Id) ?? new() : new() { CreditCardId = _cardId };
        Title = IsExisting ? "Editar movimiento" : "Nuevo movimiento";
        Date = _item.Date;
        Description = _item.Description;
        Amount = _item.Amount == 0 ? string.Empty : Parse.Text(_item.Amount);
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        SelectedType = Options.Find(Types, (int)_item.Type);
    }

    protected override string? Validate()
    {
        if (_item.CreditCardId == 0) return "Tarjeta no encontrada.";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return "Indique un monto mayor que cero.";
        return null;
    }

    protected override Task SaveItemAsync()
    {
        _item.Date = Date.Date;
        _item.Description = Description.Trim();
        _item.Amount = Parse.Decimal(Amount);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        _item.Type = (TransactionType)(SelectedType?.Value ?? 0);
        return db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(_item);
        return true;
    }
}

public partial class LoanEditViewModel(Database db) : BankPickerEditViewModel(db)
{
    private Loan _item = new();

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Frequencies => Options.LoanFrequencies;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial string Principal { get; set; } = string.Empty;
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string TermMonths { get; set; } = "12";
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial PickerOption? SelectedFrequency { get; set; }
    [ObservableProperty] public partial string PaymentDay { get; set; } = "15";
    [ObservableProperty] public partial string SecondPaymentDay { get; set; } = "30";
    [ObservableProperty] public partial bool IsSemiMonthly { get; set; }
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;

    // Al eliminar, la página de detalle ya no existe: volver dos niveles.
    protected override string AfterDeleteRoute => IsExisting ? "../.." : "..";

    partial void OnSelectedFrequencyChanged(PickerOption? value) => IsSemiMonthly = value?.Value == (int)LoanFrequency.SemiMonthly;

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await Db.GetAsync<Loan>(Id) ?? new() : new();
        Title = IsExisting ? "Editar préstamo" : "Nuevo préstamo";
        await LoadBanksAsync(_item.BankId);
        Name = _item.Name;
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        Principal = _item.Principal == 0 ? string.Empty : Parse.Text(_item.Principal);
        AnnualRate = _item.AnnualRate == 0 && !IsExisting ? string.Empty : Parse.Text(_item.AnnualRate);
        TermMonths = _item.TermMonths.ToString();
        StartDate = _item.StartDate;
        SelectedFrequency = Options.Find(Frequencies, (int)_item.Frequency);
        PaymentDay = _item.PaymentDay.ToString();
        SecondPaymentDay = _item.SecondPaymentDay.ToString();
        CalculatePreview();
    }

    private void Apply(Loan l)
    {
        l.Name = Name.Trim();
        l.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        l.Principal = Parse.Decimal(Principal);
        l.AnnualRate = Parse.Decimal(AnnualRate);
        l.TermMonths = Math.Max(1, Parse.Int(TermMonths, 12));
        l.StartDate = StartDate.Date;
        l.Frequency = (LoanFrequency)(SelectedFrequency?.Value ?? 0);
        l.PaymentDay = Math.Clamp(Parse.Int(PaymentDay, 15), 1, 31);
        l.SecondPaymentDay = Math.Clamp(Parse.Int(SecondPaymentDay, 30), 1, 31);
    }

    [RelayCommand]
    private void CalculatePreview()
    {
        var temp = new Loan();
        Apply(temp);
        if (temp.Principal <= 0)
        {
            Preview = "Indique monto, tasa y plazo para calcular la cuota.";
            return;
        }
        var payment = LoanCalculator.Payment(temp);
        var n = LoanCalculator.Installments(temp);
        var total = payment * n;
        Preview = $"Cuota: {Money.Format(payment, temp.Currency)} × {n} pagos\n"
                + $"Total a pagar: {Money.Format(total, temp.Currency)}\n"
                + $"Intereses: {Money.Format(total - temp.Principal, temp.Currency)}";
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Indique un nombre para el préstamo.";
        if (!Parse.TryDecimal(Principal, out var p) || p <= 0) return "Indique el monto del préstamo.";
        if (!Parse.TryDecimal(AnnualRate, out var r) || r < 0) return "Indique la tasa de interés anual.";
        if (Parse.Int(TermMonths) <= 0) return "Indique el plazo en meses.";
        if (Parse.Int(PaymentDay) is < 1 or > 31) return "El día de pago debe estar entre 1 y 31.";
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
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> Frequencies => Options.Frequencies;

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Category { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedFrequency { get; set; }
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool HasEndDate { get; set; }
    [ObservableProperty] public partial DateTime EndDate { get; set; } = DateTime.Today.AddYears(1);
    [ObservableProperty] public partial string Day1 { get; set; } = "15";
    [ObservableProperty] public partial string Day2 { get; set; } = "30";
    [ObservableProperty] public partial bool IsActive { get; set; } = true;

    [ObservableProperty] public partial bool ShowDay1 { get; set; }
    [ObservableProperty] public partial bool ShowDay2 { get; set; }
    [ObservableProperty] public partial string StartDateLabel { get; set; } = "Fecha de inicio";

    public abstract bool ShowCategory { get; }

    partial void OnSelectedFrequencyChanged(PickerOption? value)
    {
        var f = (Frequency)(value?.Value ?? (int)Frequency.Monthly);
        ShowDay1 = f is Frequency.Monthly or Frequency.SemiMonthly;
        ShowDay2 = f == Frequency.SemiMonthly;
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
        if (string.IsNullOrWhiteSpace(Name)) return "Indique una descripción.";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return "Indique un monto mayor que cero.";
        if (ShowDay1 && Parse.Int(Day1) is < 1 or > 31) return "El día debe estar entre 1 y 31.";
        if (ShowDay2 && Parse.Int(Day2) is < 1 or > 31) return "El segundo día debe estar entre 1 y 31.";
        if (HasEndDate && EndDate.Date < StartDate.Date) return "La fecha final es anterior a la inicial.";
        return null;
    }
}

public abstract class RecurringEditViewModel<T>(Database db) : RecurringFormViewModel where T : RecurringItem, new()
{
    protected T Item { get; private set; } = new();

    protected abstract string Noun { get; }

    protected override async Task LoadItemAsync()
    {
        Item = IsExisting ? await db.GetAsync<T>(Id) ?? new() : new();
        Title = IsExisting ? $"Editar {Noun}" : $"Nuevo {Noun}";
        Name = Item.Name;
        Amount = Item.Amount == 0 ? string.Empty : Parse.Text(Item.Amount);
        SelectedCurrency = Options.Find(Currencies, (int)Item.Currency);
        SelectedFrequency = Options.Find(Frequencies, (int)Item.Frequency);
        StartDate = Item.StartDate;
        HasEndDate = Item.EndDate.HasValue;
        EndDate = Item.EndDate ?? DateTime.Today.AddYears(1);
        Day1 = Item.Day1.ToString();
        Day2 = Item.Day2.ToString();
        IsActive = Item.IsActive;
        LoadExtra(Item);
    }

    protected virtual void LoadExtra(T item) { }
    protected virtual void SaveExtra(T item) { }

    protected override Task SaveItemAsync()
    {
        Item.Name = Name.Trim();
        Item.Amount = Parse.Decimal(Amount);
        Item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        Item.Frequency = (Frequency)(SelectedFrequency?.Value ?? (int)Frequency.Monthly);
        Item.StartDate = StartDate.Date;
        Item.EndDate = HasEndDate ? EndDate.Date : null;
        Item.Day1 = Math.Clamp(Parse.Int(Day1, 15), 1, 31);
        Item.Day2 = Math.Clamp(Parse.Int(Day2, 30), 1, 31);
        Item.IsActive = IsActive;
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
    public override bool ShowCategory => false;
    protected override string Noun => "ingreso";
}

public class ExpenseEditViewModel(Database db) : RecurringEditViewModel<RecurringExpense>(db)
{
    public override bool ShowCategory => true;
    protected override string Noun => "gasto recurrente";

    protected override void LoadExtra(RecurringExpense item) => Category = item.Category ?? string.Empty;
    protected override void SaveExtra(RecurringExpense item) => item.Category = Category.Trim();
}
