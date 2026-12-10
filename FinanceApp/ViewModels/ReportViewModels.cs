using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Línea simple del reporte: nombre, monto y un detalle opcional.</summary>
public record ReportLine(string Name, string AmountText, string Detail, Color? DetailColor = null)
{
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}

/// <summary>Categoría con comparación contra el mes anterior y barra de presupuesto.</summary>
public class ReportCategoryRow(ReportCategory c)
{
    private static string F(decimal v) => Money.Format(v, Currency.DOP);
    public string Name => c.Name;
    public string AmountText => F(c.Amount);
    public string CompareText =>
        c.Previous == 0 ? (c.Amount == 0 ? "" : "Nuevo este mes")
        : c.ChangePercent is { } p ? $"{(p >= 0 ? "▲" : "▼")} {Math.Abs(p):P0} vs. mes anterior ({F(c.Previous)})"
        : $"Mes anterior: {F(c.Previous)}";
    public bool HasBudget => c.Budget is > 0;
    public string BudgetText => c.Budget is { } b ? $"{c.BudgetRatio:P0} de {F(b)}" : "";
    public double BudgetProgress => (double)Math.Min(1, c.BudgetRatio ?? 0);
    public Color BudgetColor => ViewModels.BudgetText.ColorOf(BudgetCalculator.LevelOf(c.BudgetRatio ?? 0));
}

public partial class ReportViewModel(ReportService reports) : BaseViewModel
{
    private MonthlyReport? _report;

    public ObservableCollection<ReportCategoryRow> ExpenseCategories { get; } = [];
    public ObservableCollection<ReportLine> IncomeCategories { get; } = [];
    public ObservableCollection<ReportLine> Payments { get; } = [];
    public ObservableCollection<ReportLine> Investments { get; } = [];
    public ObservableCollection<ReportLine> Goals { get; } = [];

    [ObservableProperty] public partial DateTime Month { get; set; } = BudgetCalculator.MonthStart(DateTime.Today).AddMonths(DateTime.Today.Day <= 5 ? -1 : 0);
    [ObservableProperty] public partial string MonthText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsCurrentMonth { get; set; }
    [ObservableProperty] public partial string PartialText { get; set; } = string.Empty;
    [ObservableProperty] public partial string IncomeText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ExpensesText { get; set; } = string.Empty;
    [ObservableProperty] public partial string SavedText { get; set; } = string.Empty;
    [ObservableProperty] public partial string SavingsRateText { get; set; } = string.Empty;
    [ObservableProperty] public partial string CompareText { get; set; } = string.Empty;
    [ObservableProperty] public partial string CurrencyText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasCurrencyText { get; set; }
    [ObservableProperty] public partial bool IsNegative { get; set; }
    [ObservableProperty] public partial bool HasExpenses { get; set; }
    public bool HasNoExpenses => !HasExpenses;
    partial void OnHasExpensesChanged(bool value) => OnPropertyChanged(nameof(HasNoExpenses));
    [ObservableProperty] public partial bool HasIncomeCategories { get; set; }
    [ObservableProperty] public partial bool HasPayments { get; set; }
    [ObservableProperty] public partial string PaymentsTotalText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasInvestments { get; set; }
    [ObservableProperty] public partial string InvestmentsTotalText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasGoals { get; set; }

    public void ApplyMonth(DateTime month) => Month = BudgetCalculator.MonthStart(month);

    public override async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Title = "Reporte mensual";
            MonthText = BudgetText.MonthName(Month);
            IsCurrentMonth = Month >= BudgetCalculator.MonthStart(DateTime.Today);
            var r = _report = await reports.BuildAsync(Month);
            string F(decimal v) => Money.Format(v, Currency.DOP);
            string Pair(MoneyPair p) => p.HasUsd ? $"{Money.Format(p.Dop, Currency.DOP)} + {Money.Format(p.Usd, Currency.USD)}" : "";

            PartialText = r.IsPartial ? $"Mes en curso: datos hasta hoy, {Money.ShortDate(DateTime.Today)}." : "";
            IncomeText = F(r.Income.TotalDop);
            ExpensesText = F(r.Expenses.TotalDop);
            SavedText = F(r.Saved);
            IsNegative = r.Saved < 0;
            SavingsRateText = r.SavingsRate is { } sr ? $"Tasa de ahorro: {sr:P0} de los ingresos" : "Sin ingresos registrados en el mes";
            var prevSaved = r.PreviousIncome.TotalDop - r.PreviousExpenses.TotalDop;
            CompareText = r.PreviousIncome.TotalDop == 0 && r.PreviousExpenses.TotalDop == 0 ? ""
                : $"Mes anterior: ingresos {F(r.PreviousIncome.TotalDop)}, gastos {F(r.PreviousExpenses.TotalDop)}, ahorro {F(prevSaved)}.";
            var lines = new[] { ("Ingresos", Pair(r.Income)), ("Gastos", Pair(r.Expenses)) }.Where(x => x.Item2 != "").ToList();
            CurrencyText = lines.Count == 0 ? ""
                : string.Join("\n", lines.Select(x => $"{x.Item1}: {x.Item2}"))
                  + $"\nTotales en pesos con la tasa de {Money.Format(r.UsdRate, Currency.DOP)} por US$1 (Ajustes).";
            HasCurrencyText = CurrencyText != "";

            ExpenseCategories.Clear();
            foreach (var c in r.ExpenseCategories) ExpenseCategories.Add(new ReportCategoryRow(c));
            HasExpenses = ExpenseCategories.Count > 0;

            IncomeCategories.Clear();
            foreach (var c in r.IncomeCategories.Where(c => c.Amount != 0))
                IncomeCategories.Add(new ReportLine(c.Name, F(c.Amount), c.Previous > 0 ? $"Mes anterior: {F(c.Previous)}" : ""));
            HasIncomeCategories = IncomeCategories.Count > 0;

            Payments.Clear();
            foreach (var p in r.Payments) Payments.Add(new ReportLine(p.Name, F(p.Amount), p.Group));
            HasPayments = Payments.Count > 0;
            PaymentsTotalText = $"Total pagado: {F(r.PaymentsTotal)}";

            Investments.Clear();
            foreach (var i in r.Investments)
            {
                var gain = i.Gain;
                var detail = $"Valor {Money.Format(i.EndValue, i.Currency)}"
                             + (i.NetFlows != 0 ? $" · aportes netos {Money.Format(i.NetFlows, i.Currency)}" : "");
                Investments.Add(new ReportLine(i.Name, (gain >= 0 ? "+" : "−") + Money.Format(Math.Abs(gain), i.Currency), detail,
                    gain >= 0 ? Color.FromArgb("#15803D") : Color.FromArgb("#B91C1C")));
            }
            HasInvestments = Investments.Count > 0;
            InvestmentsTotalText = $"Ganancia del mes: {(r.InvestmentGainDop >= 0 ? "+" : "−")}{F(Math.Abs(r.InvestmentGainDop))}";

            Goals.Clear();
            foreach (var g in r.Goals)
                Goals.Add(new ReportLine(g.Goal.Name, $"{g.Ratio:P0}",
                    $"{Money.Format(g.Saved, g.Goal.Currency)} de {Money.Format(g.Target, g.Goal.Currency)}"
                    + (g.IsDone ? " · lograda" : g.IsBehind ? " · atrasada" : "")));
            HasGoals = Goals.Count > 0;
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
        if (IsCurrentMonth) return Task.CompletedTask;
        Month = Month.AddMonths(1);
        return LoadAsync();
    }

    [RelayCommand]
    private async Task Export()
    {
        if (_report is null) return;
        try { await ReportService.ShareCsvAsync(_report); }
        catch (Exception ex) { await ErrorAsync(ex); }
    }
}

// ---------------------------------------------------------------- Patrimonio neto

public record NetWorthGroupRow(string Name, string AmountText, bool IsLiability, string Detail);

public partial class NetWorthViewModel(NetWorthService netWorth) : BaseViewModel
{
    public ObservableCollection<NetWorthGroupRow> Assets { get; } = [];
    public ObservableCollection<NetWorthGroupRow> Liabilities { get; } = [];
    public Views.NetWorthChart Chart { get; } = new();

    [ObservableProperty] public partial int ChartVersion { get; set; }
    [ObservableProperty] public partial string NetWorthText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsNegative { get; set; }
    [ObservableProperty] public partial string AssetsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string LiabilitiesText { get; set; } = string.Empty;
    [ObservableProperty] public partial string GrowthText { get; set; } = string.Empty;
    [ObservableProperty] public partial string HistoryNote { get; set; } = string.Empty;

    public override async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Title = "Patrimonio neto";
            await netWorth.EnsureSnapshotsAsync();
            var now = await netWorth.GetAsync();
            var history = await netWorth.GetHistoryAsync();
            string F(decimal v) => Money.Format(v, Currency.DOP);

            NetWorthText = F(now.NetWorth);
            IsNegative = now.NetWorth < 0;
            AssetsText = F(now.Assets);
            LiabilitiesText = F(now.Liabilities);

            void Fill(ObservableCollection<NetWorthGroupRow> target, bool liability)
            {
                target.Clear();
                foreach (var g in now.Items.Where(i => i.IsLiability == liability).GroupBy(i => i.Group))
                {
                    var total = g.Sum(i => BudgetCalculator.Convert(i.Amount, i.Currency, Currency.DOP, now.UsdRate));
                    var detail = string.Join("\n", g.OrderByDescending(i => BudgetCalculator.Convert(i.Amount, i.Currency, Currency.DOP, now.UsdRate))
                        .Select(i => $"{i.Name}: {Money.Format(i.Amount, i.Currency)}"));
                    target.Add(new NetWorthGroupRow(g.Key, F(total), liability, detail));
                }
            }
            Fill(Assets, false);
            Fill(Liabilities, true);

            var growth = NetWorthService.Growth(history, now.NetWorth, DateTime.Today);
            GrowthText = growth is { } gr
                ? $"{(gr.Change >= 0 ? "▲" : "▼")} {F(Math.Abs(gr.Change))}"
                  + (gr.Percent is { } p ? $" ({Math.Abs(p):P0})" : "") + $" en {gr.Months} meses"
                : "Con al menos 3 meses de historial se mostrará el crecimiento.";
            HistoryNote = history.Any(h => h.IsReconstructed)
                ? "Los meses pasados se calcularon a partir de los movimientos registrados; los saldos iniciales de las cuentas se toman como si siempre hubieran estado."
                : "";

            Chart.Points = history.Select(h => (h.Month, h.NetWorth))
                .Append((BudgetCalculator.MonthStart(DateTime.Today), now.NetWorth)).ToList();
            ChartVersion++;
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
    private async Task Rebuild()
    {
        if (!await ConfirmAsync("Se volverá a calcular el patrimonio de cada mes pasado con los movimientos actuales. Útil si corrigió o agregó datos viejos. ¿Continuar?"))
            return;
        try { await netWorth.RebuildAsync(); }
        catch (Exception ex) { await ErrorAsync(ex); return; }
        await LoadAsync();
    }
}
