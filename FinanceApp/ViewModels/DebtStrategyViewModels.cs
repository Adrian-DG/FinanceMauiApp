using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Deuda editable en la estrategia: tasa y pago mínimo.</summary>
public partial class DebtInputRow : ObservableObject
{
    public DebtInputRow(DebtInput input)
    {
        Input = input;
        Rate = input.AnnualRate > 0 ? Parse.Text(input.AnnualRate) : string.Empty;
        Minimum = input.MinPayment > 0 ? Parse.Text(input.MinPayment) : string.Empty;
    }

    public DebtInput Input { get; }
    public string Name => Input.Name;
    public string KindText => Input.Kind switch { DebtKind.Loan => "Préstamo", DebtKind.Card => "Tarjeta", _ => "Deuda" };
    public string BalanceText => $"Saldo {Money.Format(Input.Balance, Input.Currency)}";
    public bool RateEditable => Input.Kind != DebtKind.Loan;
    public string Hint =>
        Input.Kind == DebtKind.Loan ? "Tasa y cuota del préstamo registrado."
        : Input.Kind == DebtKind.Card && Input.MinIsEstimated ? "Pago mínimo estimado (5 % del saldo); cámbielo por el de su estado de cuenta."
        : Input.Kind == DebtKind.Card ? "Pago mínimo del último estado de cuenta."
        : Input.MinIsEstimated ? "Sin cuota acordada: se reparte el saldo hasta la fecha límite. Ajústelo si paga otro monto."
        : "Cuota acordada de la deuda.";

    [ObservableProperty] public partial string Rate { get; set; }
    [ObservableProperty] public partial string Minimum { get; set; }
}

/// <summary>Resultado de una deuda en el plan elegido.</summary>
public record PayoffRow(string OrderText, string Name, string WhenText, string InterestText, bool Never);

public partial class DebtStrategyViewModel(DebtPlannerService planner) : BaseViewModel
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-DO");

    public ObservableCollection<DebtInputRow> Debts { get; } = [];
    public ObservableCollection<PayoffRow> Payoffs { get; } = [];
    public ObservableCollection<ChipOption> Methods { get; } =
    [
        new((int)PayoffMethod.Avalanche, "Avalancha: mayor tasa primero"),
        new((int)PayoffMethod.Snowball, "Bola de nieve: menor saldo primero")
    ];

    [ObservableProperty] public partial string Extra { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasDebts { get; set; }
    public bool HasNoDebts => !HasDebts;

    partial void OnHasDebtsChanged(bool value) => OnPropertyChanged(nameof(HasNoDebts));
    [ObservableProperty] public partial bool HasResult { get; set; }
    [ObservableProperty] public partial string ResultTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string ResultText { get; set; } = string.Empty;
    [ObservableProperty] public partial string CompareText { get; set; } = string.Empty;
    [ObservableProperty] public partial string CurrencyNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasCurrencyNote { get; set; }

    private PayoffMethod Method
    {
        get => (PayoffMethod)Preferences.Default.Get("DebtPlan.Method", 0);
        set => Preferences.Default.Set("DebtPlan.Method", (int)value);
    }

    public override async Task LoadAsync()
    {
        Title = "Estrategia de pago de deudas";
        try
        {
            Debts.Clear();
            foreach (var d in await planner.GetDebtsAsync())
                Debts.Add(new DebtInputRow(d));
            HasDebts = Debts.Count > 0;
            Extra = Preferences.Default.Get("DebtPlan.Extra", string.Empty);
            foreach (var m in Methods) m.IsSelected = m.Value == (int)Method;
            HasCurrencyNote = Debts.Any(d => d.Input.Currency == Currency.USD);
            CurrencyNote = $"Las deudas en dólares se convierten a pesos con la tasa de {Money.Format(Money.UsdRate, Currency.DOP)} por US$1.";
            if (HasDebts) await Calculate(save: false);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "Error");
        }
    }

    [RelayCommand]
    private Task SelectMethod(ChipOption? chip)
    {
        if (chip is null) return Task.CompletedTask;
        Method = (PayoffMethod)chip.Value;
        foreach (var m in Methods) m.IsSelected = m.Value == chip.Value;
        return Calculate(save: false);
    }

    [RelayCommand]
    private Task Recalculate() => Calculate(save: true);

    private async Task Calculate(bool save)
    {
        if (!string.IsNullOrWhiteSpace(Extra) && (!Parse.TryDecimal(Extra, out var e) || e < 0))
        {
            await AlertAsync("El pago extra mensual no es válido.");
            return;
        }
        foreach (var row in Debts)
        {
            if (!string.IsNullOrWhiteSpace(row.Rate) && (!Parse.TryDecimal(row.Rate, out var r) || r < 0 || r > 200))
            {
                await AlertAsync($"La tasa de \"{row.Name}\" no es válida.");
                return;
            }
            if (!string.IsNullOrWhiteSpace(row.Minimum) && (!Parse.TryDecimal(row.Minimum, out var m) || m < 0))
            {
                await AlertAsync($"El pago mínimo de \"{row.Name}\" no es válido.");
                return;
            }
            if (row.RateEditable) row.Input.AnnualRate = Parse.Decimal(row.Rate);
            row.Input.MinPayment = Parse.Decimal(row.Minimum);
        }
        var extra = Parse.Decimal(Extra);
        Preferences.Default.Set("DebtPlan.Extra", Extra ?? string.Empty);
        if (save)
        {
            try { await planner.SaveRatesAsync(Debts.Select(d => d.Input)); }
            catch (Exception ex) { CrashLog.Write(ex); }
        }

        // Todo en pesos para repartir un solo presupuesto.
        var inputs = Debts.Select(d => new DebtInput
        {
            Kind = d.Input.Kind, Id = d.Input.Id, Currency = Currency.DOP, Name = d.Input.Name,
            Balance = Money.ToDop(d.Input.Balance, d.Input.Currency),
            AnnualRate = d.Input.AnnualRate,
            MinPayment = Money.ToDop(d.Input.MinPayment, d.Input.Currency),
            MinIsEstimated = d.Input.MinIsEstimated
        }).ToList();

        var plan = DebtPlanner.Simulate(inputs, Method, extra);
        var other = DebtPlanner.Simulate(inputs, Method == PayoffMethod.Avalanche ? PayoffMethod.Snowball : PayoffMethod.Avalanche, extra);
        var minimums = DebtPlanner.Simulate(inputs, null, 0);
        string F(decimal v) => Money.Format(v, Currency.DOP);
        string When(int months) => DateTime.Today.AddMonths(months).ToString("MMMM yyyy", Culture);
        string Span(int months) => months < 12 ? $"{months} mes{(months == 1 ? "" : "es")}"
            : $"{months / 12} año{(months / 12 == 1 ? "" : "s")}" + (months % 12 > 0 ? $" y {months % 12} mes{(months % 12 == 1 ? "" : "es")}" : "");

        var budget = inputs.Sum(i => i.MinPayment) + extra;
        ResultTitle = Method == PayoffMethod.Avalanche ? "Plan avalancha" : "Plan bola de nieve";
        ResultText = plan.PaysOff
            ? $"Pagando {F(budget)} al mes queda libre de deudas en {Span(plan.Months!.Value)} ({When(plan.Months.Value)}).\nIntereses totales: {F(plan.TotalInterest)}."
            : $"Con {F(budget)} al mes no se terminan de pagar todas las deudas: el pago no cubre los intereses de alguna. Aumente el pago extra o revise los mínimos.";

        var lines = new List<string>();
        if (plan.PaysOff && other.PaysOff)
        {
            var diff = other.TotalInterest - plan.TotalInterest;
            var name = other.Method == PayoffMethod.Avalanche ? "avalancha" : "bola de nieve";
            lines.Add(diff > 0.5m ? $"Frente a {name}: ahorra {F(diff)} en intereses."
                : diff < -0.5m ? $"Con {name} pagaría {F(-diff)} menos de intereses"
                                 + (other.Months != plan.Months ? $" y terminaría en {Span(other.Months!.Value)}." : ".")
                : $"Con {name} el resultado es prácticamente el mismo.");
        }
        if (minimums.PaysOff && plan.PaysOff)
            lines.Add($"Pagando solo los mínimos tardaría {Span(minimums.Months!.Value)} y pagaría {F(minimums.TotalInterest)} de intereses: "
                      + $"este plan le ahorra {F(minimums.TotalInterest - plan.TotalInterest)} y {Span(Math.Max(0, minimums.Months.Value - plan.Months!.Value))}.");
        else if (plan.PaysOff)
            lines.Add("Pagando solo los mínimos alguna deuda no se terminaría de pagar nunca.");
        if (inputs.Any(i => i.Kind == DebtKind.Card && i.AnnualRate <= 0))
            lines.Add("Hay tarjetas sin tasa: indíquela para que el cálculo de intereses sea real.");
        CompareText = string.Join("\n\n", lines);

        Payoffs.Clear();
        foreach (var p in plan.Payoffs)
            Payoffs.Add(new PayoffRow(
                p.Month is null ? "—" : $"{p.Order}.",
                p.Debt.Name,
                p.Month is { } m ? (m == 0 ? "Ya saldada" : $"Saldada en {When(m)}") : "No se termina de pagar",
                $"Intereses {F(p.Interest)}",
                p.Month is null));
        HasResult = true;
    }
}
