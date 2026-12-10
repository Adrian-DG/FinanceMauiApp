using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

// ------------------------------------------------------------------ Filas

/// <summary>Presupuesto para mostrar con su barra de avance.</summary>
public class BudgetRow(BudgetStatus s)
{
    public BudgetStatus Status { get; } = s;
    public int Id => Status.Budget.Id;
    public string Title => Status.CategoryName + (Status.Budget.IsActive ? "" : " (pausado)");
    public string SpentText => $"{Money.Format(Status.Spent, Status.Budget.Currency)} de {Money.Format(Status.Limit, Status.Budget.Currency)}";
    public string PercentText => $"{Status.Ratio * 100:0} %";
    public string RemainingText => Status.Remaining >= 0
        ? $"Quedan {Money.Format(Status.Remaining, Status.Budget.Currency)}"
        : $"Excedido por {Money.Format(-Status.Remaining, Status.Budget.Currency)}";
    public string CommittedText => Status.Committed > 0
        ? $"Programado por pagar: {Money.Format(Status.Committed, Status.Budget.Currency)}"
          + (Status.Projected > Status.Limit && Status.Spent <= Status.Limit ? " · con eso se pasaría del límite" : "")
        : string.Empty;
    public bool HasCommitted => Status.Committed > 0;
    public double Progress => (double)Math.Min(1, Status.Ratio);
    public Color BarColor => BudgetText.ColorOf(Status.Level);
}

/// <summary>Meta para mostrar con su barra de avance.</summary>
public class GoalRow(GoalStatus s)
{
    public GoalStatus Status { get; } = s;
    public int Id => Status.Goal.Id;
    public string Title => (Status.Goal.IsEmergencyFund ? "🛟 " : "") + Status.Goal.Name;
    public string SavedText => $"{Money.Format(Status.Saved, Status.Goal.Currency)} de {Money.Format(Status.Target, Status.Goal.Currency)}";
    public string PercentText => $"{Status.Ratio * 100:0} %";
    public string Detail => BudgetText.GoalDetail(Status);
    public string StateText => Status.IsDone ? "Lograda" : Status.IsBehind ? "Atrasada" : Status.Expected is null ? string.Empty : "En camino";
    public bool HasState => !string.IsNullOrEmpty(StateText);
    public double Progress => (double)Status.Ratio;
    public Color BarColor => BudgetText.ColorOf(Status.IsDone ? BudgetLevel.Ok : Status.IsBehind ? BudgetLevel.Warning : BudgetLevel.Ok,
        positive: true);
}

internal static class BudgetText
{
    public static Color ColorOf(BudgetLevel level, bool positive = false) => level switch
    {
        BudgetLevel.Over => HealthColors.For(HealthLevel.Alert),
        BudgetLevel.Warning => HealthColors.For(HealthLevel.Warning),
        _ => positive ? HealthColors.For(HealthLevel.Good) : Resource("Primary")
    };

    private static Color Resource(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : Colors.Gray;

    public static string GoalDetail(GoalStatus s)
    {
        var c = s.Goal.Currency;
        if (s.IsDone) return "¡Meta lograda!";
        var parts = new List<string> { $"Faltan {Money.Format(s.Missing, c)}" };
        if (s.Goal.TargetDate is { } d)
        {
            parts.Add($"para el {Money.ShortDate(d)}");
            if (s.MonthlySuggested is { } m)
                parts.Add($"\nAhorre {Money.Format(m, c)} al mes (≈ {Money.Format(Math.Ceiling(m / 2), c)} por quincena)");
        }
        parts.Add($"\n{s.SourceText}");
        return string.Join(" ", parts).Replace(" \n", "\n");
    }

    public static string MonthName(DateTime month) =>
        CultureInfo.GetCultureInfo("es-DO").TextInfo.ToTitleCase(month.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("es-DO")));
}

// ------------------------------------------------------------------ Presupuestos

public partial class BudgetsViewModel(BudgetService budgets) : BaseViewModel
{
    public ObservableCollection<BudgetRow> Items { get; } = [];

    [ObservableProperty] public partial DateTime Month { get; set; } = BudgetCalculator.MonthStart(DateTime.Today);
    [ObservableProperty] public partial string MonthText { get; set; } = string.Empty;
    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasItems { get; set; }
    [ObservableProperty] public partial bool IsCurrentMonth { get; set; } = true;

    public override async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Title = "Presupuestos";
            MonthText = BudgetText.MonthName(Month);
            IsCurrentMonth = Month == BudgetCalculator.MonthStart(DateTime.Today);
            var list = await budgets.GetBudgetsAsync(Month, includeInactive: true);
            Items.Clear();
            foreach (var s in list.OrderBy(s => !s.Budget.IsActive).ThenByDescending(s => s.Ratio))
                Items.Add(new BudgetRow(s));
            HasItems = Items.Count > 0;

            var active = list.Where(s => s.Budget.IsActive).ToList();
            string Total(Currency c) =>
                $"{Money.Format(active.Where(s => s.Budget.Currency == c).Sum(s => s.Spent), c)} de {Money.Format(active.Where(s => s.Budget.Currency == c).Sum(s => s.Limit), c)}";
            Summary = active.Count == 0 ? string.Empty
                : "Gastado: " + string.Join("  ·  ", active.Select(s => s.Budget.Currency).Distinct().Order().Select(Total))
                  + (active.Count(s => s.Level == BudgetLevel.Over) is var over and > 0 ? $"\n{Texts.Count(over, "categoría", "categorías")} por encima del límite" : "");
        }
        catch (Exception ex)
        {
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
        return LoadAsync();
    }

    [RelayCommand]
    private Task NextMonth()
    {
        Month = Month.AddMonths(1);
        return LoadAsync();
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private Task Add() => GoToAsync(Routes.BudgetEdit);

    [RelayCommand]
    private Task Open(BudgetRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{Routes.BudgetEdit}?id={row.Id}");
}

public partial class BudgetEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => "este presupuesto";

    private Budget _item = new();

    public CategorySelector Categories { get; } = new();
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;

    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; } = true;
    [ObservableProperty] public partial bool AlertsEnabled { get; set; } = true;

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<Budget>(Id) ?? new() : new();
        Title = IsExisting ? "Editar presupuesto" : "Nuevo presupuesto";
        await Categories.LoadAsync(db, CategoryKind.Expense, _item.CategoryId);
        Amount = _item.Amount > 0 ? Parse.Text(_item.Amount) : string.Empty;
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        IsActive = _item.IsActive;
        AlertsEnabled = _item.AlertsEnabled;
    }

    protected override string? Validate()
    {
        if (Categories.SelectedId == 0) return "Seleccione la categoría del presupuesto.";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique el monto máximo por mes.");
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var currency = (Currency)(SelectedCurrency?.Value ?? 0);
        var duplicate = (await db.GetAllAsync<Budget>())
            .FirstOrDefault(b => b.Id != _item.Id && b.CategoryId == Categories.SelectedId && b.Currency == currency);
        if (duplicate is not null)
            throw new UserMessageException("Ya existe un presupuesto para esa categoría en esa moneda. Edítelo en lugar de crear otro.");

        _item.CategoryId = Categories.SelectedId;
        _item.Amount = Parse.Decimal(Amount);
        _item.Currency = currency;
        _item.IsActive = IsActive;
        _item.AlertsEnabled = AlertsEnabled;
        await db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(_item);
        return true;
    }
}

// ------------------------------------------------------------------ Metas de ahorro

public partial class GoalsViewModel(BudgetService budgets) : BaseViewModel
{
    public ObservableCollection<GoalRow> Items { get; } = [];

    [ObservableProperty] public partial bool HasItems { get; set; }

    public override async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Title = "Metas de ahorro";
            Items.Clear();
            foreach (var s in await budgets.GetGoalsAsync())
                Items.Add(new GoalRow(s));
            HasItems = Items.Count > 0;
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private Task Add() => GoToAsync(Routes.GoalEdit);

    [RelayCommand]
    private Task Open(GoalRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{Routes.GoalEdit}?id={row.Id}");
}

/// <summary>Una inversión para elegir en un Picker.</summary>
public record InvestmentChoice(int Id, string Display)
{
    public override string ToString() => Display;
}

public partial class GoalEditViewModel(Database db, BudgetService budgets) : EditViewModelBase
{
    protected override string DeleteSubject => Named("la meta", Name);

    private const int LinkNone = 0, LinkAccount = 1, LinkInvestment = 2;
    private SavingsGoal _item = new();

    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> LinkTypes { get; } =
    [
        new(LinkNone, "Lo registro en la meta"),
        new(LinkAccount, "Saldo de una cuenta"),
        new(LinkInvestment, "Valor de una inversión")
    ];
    public ObservableCollection<AccountChoice> Accounts { get; } = [];
    public ObservableCollection<InvestmentChoice> Investments { get; } = [];

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string TargetAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial bool HasTargetDate { get; set; } = true;
    [ObservableProperty] public partial DateTime TargetDate { get; set; } = DateTime.Today.AddYears(1);
    [ObservableProperty] public partial PickerOption? SelectedLink { get; set; }
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial InvestmentChoice? SelectedInvestment { get; set; }
    [ObservableProperty] public partial string ManualSaved { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsEmergencyFund { get; set; }
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial bool ShowAccount { get; set; }
    [ObservableProperty] public partial bool ShowInvestment { get; set; }
    [ObservableProperty] public partial bool ShowManual { get; set; } = true;
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPreview { get; set; }

    private int Link => SelectedLink?.Value ?? LinkNone;

    partial void OnSelectedLinkChanged(PickerOption? value)
    {
        ShowAccount = Link == LinkAccount;
        ShowInvestment = Link == LinkInvestment;
        ShowManual = Link == LinkNone;
    }

    partial void OnPreviewChanged(string value) => HasPreview = !string.IsNullOrEmpty(value);

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<SavingsGoal>(Id) ?? new() : new();
        Title = IsExisting ? "Editar meta" : "Nueva meta de ahorro";

        Accounts.Clear();
        foreach (var a in await AccountChoice.LoadAsync(db)) Accounts.Add(a);
        Investments.Clear();
        foreach (var i in (await db.GetAllAsync<Investment>()).Where(i => !i.IsClosed || i.Id == _item.InvestmentId).OrderBy(i => i.Name))
            Investments.Add(new InvestmentChoice(i.Id, $"{i.Name} · {Money.Symbol(i.Currency)}"));

        Name = _item.Name;
        TargetAmount = _item.TargetAmount > 0 ? Parse.Text(_item.TargetAmount) : string.Empty;
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        HasTargetDate = !IsExisting || _item.TargetDate.HasValue;
        TargetDate = _item.TargetDate ?? DateTime.Today.AddYears(1);
        SelectedLink = LinkTypes.First(l => l.Value == (_item.AccountId != 0 ? LinkAccount : _item.InvestmentId != 0 ? LinkInvestment : LinkNone));
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == _item.AccountId) ?? Accounts.FirstOrDefault();
        SelectedInvestment = Investments.FirstOrDefault(i => i.Id == _item.InvestmentId) ?? Investments.FirstOrDefault();
        ManualSaved = _item.ManualSaved > 0 ? Parse.Text(_item.ManualSaved) : string.Empty;
        IsEmergencyFund = _item.IsEmergencyFund;
        Notes = _item.Notes ?? string.Empty;

        if (IsExisting)
        {
            var s = (await budgets.GetGoalsAsync()).FirstOrDefault(g => g.Goal.Id == _item.Id);
            Preview = s is null ? string.Empty : $"{new GoalRow(s).SavedText} ({new GoalRow(s).PercentText})\n{BudgetText.GoalDetail(s)}";
        }
        else Preview = string.Empty;
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique el nombre de la meta (ej. Viaje, Fondo de emergencia).");
        if (!Parse.TryDecimal(TargetAmount, out var t) || t <= 0) return Fail(nameof(TargetAmount), "Indique el monto que quiere ahorrar.");
        if (HasTargetDate && TargetDate.Date <= DateTime.Today && !IsExisting) return Fail(nameof(TargetDate), "La fecha objetivo debe ser posterior a hoy.");
        if (Link == LinkAccount && SelectedAccount?.Account is null) return Fail(nameof(SelectedAccount), "Seleccione la cuenta donde guarda este ahorro.");
        if (Link == LinkInvestment && SelectedInvestment is null) return Fail(nameof(SelectedInvestment), "Seleccione la inversión donde guarda este ahorro.");
        if (Link == LinkNone && !string.IsNullOrWhiteSpace(ManualSaved) && (!Parse.TryDecimal(ManualSaved, out var m) || m < 0)) return Fail(nameof(ManualSaved), "Lo ahorrado no es válido.");
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var isNew = !IsExisting;
        _item.Name = Name.Trim();
        _item.TargetAmount = Parse.Decimal(TargetAmount);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        _item.TargetDate = HasTargetDate ? TargetDate.Date : null;
        _item.AccountId = Link == LinkAccount ? SelectedAccount?.Id ?? 0 : 0;
        _item.InvestmentId = Link == LinkInvestment ? SelectedInvestment?.Id ?? 0 : 0;
        _item.ManualSaved = Link == LinkNone ? Math.Max(0, Parse.Decimal(ManualSaved)) : 0;
        _item.Notes = Notes.Trim();

        // Solo puede haber un fondo de emergencia.
        if (IsEmergencyFund && !_item.IsEmergencyFund)
            foreach (var other in (await db.GetAllAsync<SavingsGoal>()).Where(g => g.IsEmergencyFund && g.Id != _item.Id))
            {
                other.IsEmergencyFund = false;
                await db.SaveAsync(other);
            }
        _item.IsEmergencyFund = IsEmergencyFund;

        if (isNew)
        {
            // Punto de partida para medir si va en camino.
            _item.StartDate = DateTime.Today;
            _item.StartAmount = await budgets.GetSavedAsync(_item);
        }
        await db.SaveAsync(_item);
    }

    /// <summary>Suma un aporte a lo ahorrado (metas sin cuenta ni inversión vinculada).</summary>
    [RelayCommand]
    private async Task AddContribution()
    {
        var text = await PromptAsync("Registrar aporte", $"¿Cuánto agregó a \"{Name}\"? (use un monto negativo si retiró)");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!Parse.TryDecimal(text, out var amount) || amount == 0)
        {
            await AlertAsync("El monto no es válido.");
            return;
        }
        ManualSaved = Parse.Text(Math.Max(0, Parse.Decimal(ManualSaved) + amount));
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(_item);
        return true;
    }
}
