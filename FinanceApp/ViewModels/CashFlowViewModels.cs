using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;
using FinanceApp.Views;

namespace FinanceApp.ViewModels;

/// <summary>Un día con movimientos en la lista del flujo de caja.</summary>
public class CashFlowDayRow(CashFlowDay day, Currency currency, decimal minimum)
{
    public string DateText => Money.Date(day.Date) + (day.Date == DateTime.Today ? " · hoy" : "");
    public string ItemsText => string.Join("\n", day.Items.Select(i =>
        $"{(i.Amount >= 0 ? "+" : "−")}{Money.Format(Math.Abs(i.Amount), currency)}  {i.Concept}"
        + (i.Date.Date < DateTime.Today ? " (vencido)" : "")));
    public string EndText => Money.Format(day.EndBalance, currency);
    public bool IsNegative => day.EndBalance < 0;
    public bool IsLow => !IsNegative && minimum > 0 && day.EndBalance < minimum;
}

public partial class CashFlowViewModel(CashFlowService cashFlow) : BaseViewModel
{
    private List<CashFlowSeries> _series = [];
    private readonly List<ScheduledItem> _simulation = [];

    public CashFlowChart Chart { get; } = new();

    public ObservableCollection<ChipOption> Horizons { get; } = [new(30, "30 días"), new(60, "60 días"), new(90, "90 días")];
    public ObservableCollection<ChipOption> CurrencyChips { get; } = [];
    public ObservableCollection<CashFlowDayRow> Days { get; } = [];

    /// <summary>Cambia cada vez que hay que redibujar el gráfico.</summary>
    [ObservableProperty] public partial int ChartVersion { get; set; }
    [ObservableProperty] public partial bool HasManyCurrencies { get; set; }
    [ObservableProperty] public partial bool HasNoDays { get; set; }
    [ObservableProperty] public partial string StartText { get; set; } = string.Empty;
    [ObservableProperty] public partial string EndText { get; set; } = string.Empty;
    [ObservableProperty] public partial string LowestText { get; set; } = string.Empty;
    [ObservableProperty] public partial string AlertText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasAlert { get; set; }
    [ObservableProperty] public partial bool AlertIsNegative { get; set; }
    [ObservableProperty] public partial string Minimum { get; set; } = string.Empty;
    [ObservableProperty] public partial string MinimumLabel { get; set; } = string.Empty;

    // Simulación
    [ObservableProperty] public partial string SimAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime SimDate { get; set; } = DateTime.Today.AddDays(7);
    [ObservableProperty] public partial string SimulationText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsSimulating { get; set; }

    private int Horizon
    {
        get => Preferences.Default.Get("CashFlow.Horizon", 30);
        set => Preferences.Default.Set("CashFlow.Horizon", value);
    }

    private Currency SelectedCurrency { get; set; } = Currency.DOP;

    public override async Task LoadAsync()
    {
        Title = "Flujo de caja";
        await Refresh();
    }

    [RelayCommand]
    private async Task Refresh()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            foreach (var h in Horizons) h.IsSelected = h.Value == Horizon;
            _series = await cashFlow.ProjectAsync(Horizon, _simulation);
            if (_series.All(s => s.Currency != SelectedCurrency)) SelectedCurrency = _series[0].Currency;

            CurrencyChips.Clear();
            foreach (var s in _series)
                CurrencyChips.Add(new ChipOption((int)s.Currency, Money.Symbol(s.Currency)) { IsSelected = s.Currency == SelectedCurrency });
            HasManyCurrencies = _series.Count > 1;
            Show();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show()
    {
        var s = _series.First(x => x.Currency == SelectedCurrency);
        var c = s.Currency;
        string F(decimal v) => Money.Format(v, c);

        Chart.Points = s.Points;
        Chart.Minimum = s.Minimum;
        ChartVersion++;

        StartText = F(s.StartBalance);
        EndText = F(s.End.Balance);
        LowestText = $"{F(s.Lowest.Balance)} el {Money.ShortDate(s.Lowest.Date)}";
        Minimum = s.Minimum > 0 ? Parse.Text(s.Minimum) : string.Empty;
        MinimumLabel = $"Saldo mínimo deseado en {Money.Symbol(c)} (opcional)";

        if (s.FirstBelowZero is { } z)
        {
            AlertIsNegative = true;
            AlertText = $"El {Money.Date(z.Date)} su saldo en {Money.Symbol(c)} quedaría en {F(z.Balance)}. "
                        + "Mueva gastos, adelante un ingreso o transfiera dinero antes de esa fecha.";
        }
        else if (s.FirstBelowMinimum is { } m)
        {
            AlertIsNegative = false;
            AlertText = $"El {Money.Date(m.Date)} su saldo bajaría a {F(m.Balance)}, por debajo de su mínimo de {F(s.Minimum)}.";
        }
        else AlertText = string.Empty;
        HasAlert = AlertText.Length > 0;

        Days.Clear();
        foreach (var d in s.Days)
            Days.Add(new CashFlowDayRow(d, c, s.Minimum));
        HasNoDays = Days.Count == 0;
    }

    [RelayCommand]
    private Task SelectHorizon(ChipOption? chip)
    {
        if (chip is null) return Task.CompletedTask;
        Horizon = chip.Value;
        return Refresh();
    }

    [RelayCommand]
    private void SelectCurrency(ChipOption? chip)
    {
        if (chip is null) return;
        SelectedCurrency = (Currency)chip.Value;
        foreach (var x in CurrencyChips) x.IsSelected = x.Value == chip.Value;
        Show();
    }

    [RelayCommand]
    private async Task SaveMinimum()
    {
        if (!string.IsNullOrWhiteSpace(Minimum) && (!Parse.TryDecimal(Minimum, out var m) || m < 0))
        {
            await AlertAsync("El saldo mínimo no es válido.");
            return;
        }
        CashFlowService.SetMinimum(SelectedCurrency, Parse.Decimal(Minimum));
        await Refresh();
    }

    /// <summary>"¿Y si gasto X el día Y?": agrega un gasto hipotético que no se guarda.</summary>
    [RelayCommand]
    private async Task Simulate()
    {
        if (!Parse.TryDecimal(SimAmount, out var amount) || amount <= 0)
        {
            await AlertAsync("Indique el monto del gasto a simular.");
            return;
        }
        if (SimDate.Date < DateTime.Today)
        {
            await AlertAsync("La fecha de la simulación debe ser hoy o posterior.");
            return;
        }
        var before = _series.First(x => x.Currency == SelectedCurrency);
        _simulation.Add(new ScheduledItem
        {
            Date = SimDate.Date, Concept = "Simulación (no guardado)", Currency = SelectedCurrency, Amount = -amount
        });
        if (SimDate.Date > DateTime.Today.AddDays(Horizon))
            Horizon = Horizons.Select(h => h.Value).FirstOrDefault(v => SimDate.Date <= DateTime.Today.AddDays(v), 90);
        await Refresh();

        var after = _series.First(x => x.Currency == SelectedCurrency);
        var c = SelectedCurrency;
        var total = _simulation.Where(i => i.Currency == c).Sum(i => -i.Amount);
        IsSimulating = true;
        SimulationText = $"Simulando gastos por {Money.Format(total, c)}. "
            + (after.FirstBelowZero is { } z
                ? $"Su saldo quedaría negativo el {Money.ShortDate(z.Date)} ({Money.Format(z.Balance, c)})."
                : $"El saldo más bajo sería {Money.Format(after.Lowest.Balance, c)} el {Money.ShortDate(after.Lowest.Date)} (antes: {Money.Format(before.Lowest.Balance, c)}).");
        SimAmount = string.Empty;
    }

    [RelayCommand]
    private async Task ClearSimulation()
    {
        _simulation.Clear();
        IsSimulating = false;
        SimulationText = string.Empty;
        await Refresh();
    }
}
