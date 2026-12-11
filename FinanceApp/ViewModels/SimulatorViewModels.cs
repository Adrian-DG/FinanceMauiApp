using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Abono agregado a la simulación.</summary>
public class ExtraPaymentRow(ExtraPayment extra, string text)
{
    public ExtraPayment Extra { get; } = extra;
    public string Text { get; } = text;
}

/// <summary>Fila de la tabla simulada.</summary>
public class SimulatedRowView(SimulatedRow row, Currency currency)
{
    public string Number => $"Cuota {row.Number}";
    public string Date => Money.ShortDate(row.Date);
    public string Payment => Money.Format(row.AmountDue, currency);
    public string Detail => $"Interés {Money.Format(row.Interest, currency)}  ·  Saldo {Money.Format(row.Balance, currency)}";
    public string ExtraText =>
        string.Join("  ·  ", new[]
        {
            row.ExtraCapital > 0 ? $"+ Abono a capital {Money.Format(row.ExtraCapital, currency)}" : null,
            row.ExtraInterest > 0 ? $"+ Abono a intereses {Money.Format(row.ExtraInterest, currency)}" : null,
            row.InterestCovered > 0 ? $"Intereses cubiertos {Money.Format(row.InterestCovered, currency)}" : null
        }.Where(x => x is not null));
    public bool HasExtra => !string.IsNullOrEmpty(ExtraText);
}

/// <summary>
/// Simulador de abonos extraordinarios sobre un préstamo registrado: compara el plan actual
/// con el plan resultante (plazo, cuota, intereses). Parámetro de navegación opcional: "id".
/// </summary>
public partial class LoanSimulatorViewModel(Database db, PlanningService planning) : BaseViewModel, IQueryAttributable
{
    private int _initialId;
    private bool _loadingLoans;
    private SimulationResult? _base;

    public ObservableCollection<Loan> Loans { get; } = [];
    public ObservableCollection<ExtraPaymentRow> Extras { get; } = [];
    public ObservableCollection<SimulatedRowView> Rows { get; } = [];

    public ObservableCollection<ChipOption> Strategies { get; } =
    [
        new((int)ExtraPaymentStrategy.ReduceTerm, "Reducir plazo"),
        new((int)ExtraPaymentStrategy.ReducePayment, "Reducir cuota")
    ];
    public ObservableCollection<ChipOption> Types { get; } =
    [
        new((int)ExtraPaymentType.Capital, "A capital"),
        new((int)ExtraPaymentType.Interest, "A intereses")
    ];

    /// <summary>Repetición en meses (0 = una vez; -1 = en cada cuota).</summary>
    public IReadOnlyList<PickerOption> Repeats { get; } =
    [
        new(0, "Una sola vez"),
        new(-1, "En cada cuota"),
        new(3, "Cada 3 meses"),
        new(6, "Cada 6 meses"),
        new(12, "Cada año")
    ];

    [ObservableProperty] public partial Loan? SelectedLoan { get; set; }
    [ObservableProperty] public partial string LoanInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasLoan { get; set; }
    [ObservableProperty] public partial bool NoLoans { get; set; }

    [ObservableProperty] public partial ExtraPaymentStrategy Strategy { get; set; }
    [ObservableProperty] public partial ExtraPaymentType ExtraType { get; set; }
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial string AtInstallment { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedRepeat { get; set; }
    [ObservableProperty] public partial string AtInstallmentHint { get; set; } = string.Empty;

    [ObservableProperty] public partial bool HasExtras { get; set; }
    [ObservableProperty] public partial string PaymentBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string PaymentAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string RemainingBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string RemainingAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string EndBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string EndAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string InterestBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string InterestAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string OutlayBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string OutlayAfter { get; set; } = string.Empty;
    [ObservableProperty] public partial string Verdict { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsSaving { get; set; }
    [ObservableProperty] public partial string InterestNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasInterestNote { get; set; }

    public bool IsCapital => ExtraType == ExtraPaymentType.Capital;

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _initialId = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        Title = "Simulador de préstamos";
        _loadingLoans = true;
        try
        {
            var keep = SelectedLoan?.Id ?? _initialId;
            Loans.Clear();
            foreach (var l in (await db.GetAllAsync<Loan>()).OrderBy(l => l.Name))
                Loans.Add(l);
            NoLoans = Loans.Count == 0;
            SelectedRepeat ??= Repeats[0];
            SelectStrategyChip(Strategy);
            SelectTypeChip(ExtraType);
            SelectedLoan = Loans.FirstOrDefault(l => l.Id == keep) ?? Loans.FirstOrDefault();
        }
        finally
        {
            _loadingLoans = false;
        }
        await RecalculateAsync(resetExtras: false);
    }

    partial void OnSelectedLoanChanged(Loan? value)
    {
        if (_loadingLoans) return;
        _ = SafeRecalculateAsync(resetExtras: true);
    }

    private async Task SafeRecalculateAsync(bool resetExtras)
    {
        try { await RecalculateAsync(resetExtras); }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ErrorAsync(ex);
        }
    }

    [RelayCommand]
    private Task SelectStrategy(ChipOption? chip)
    {
        if (chip is null) return Task.CompletedTask;
        Strategy = (ExtraPaymentStrategy)chip.Value;
        SelectStrategyChip(Strategy);
        return SafeRecalculateAsync(resetExtras: false);
    }

    [RelayCommand]
    private void SelectType(ChipOption? chip)
    {
        if (chip is null) return;
        ExtraType = (ExtraPaymentType)chip.Value;
        SelectTypeChip(ExtraType);
        OnPropertyChanged(nameof(IsCapital));
    }

    private void SelectStrategyChip(ExtraPaymentStrategy s)
    {
        foreach (var c in Strategies) c.IsSelected = c.Value == (int)s;
    }

    private void SelectTypeChip(ExtraPaymentType t)
    {
        foreach (var c in Types) c.IsSelected = c.Value == (int)t;
    }

    [RelayCommand]
    private async Task AddExtra()
    {
        if (SelectedLoan is not { } loan || _base is null) return;
        if (_base.FirstPending == 0)
        {
            await AlertAsync("Este préstamo ya está saldado.");
            return;
        }
        if (!Parse.TryDecimal(Amount, out var amount) || amount <= 0)
        {
            await AlertAsync("Indique el monto del abono.");
            return;
        }
        var last = _base.Rows[^1].Number;
        var at = Parse.Int(AtInstallment, _base.FirstPending);
        if (at < _base.FirstPending || at > last)
        {
            await AlertAsync($"La cuota debe estar entre la {_base.FirstPending} (próxima pendiente) y la {last}.");
            return;
        }
        var repeat = SelectedRepeat?.Value ?? 0;
        var every = repeat switch
        {
            0 => 0,
            -1 => 1,
            _ => loan.Frequency == LoanFrequency.SemiMonthly ? repeat * 2 : repeat
        };
        var extra = new ExtraPayment(ExtraType, amount, at, every);
        var kind = ExtraType == ExtraPaymentType.Capital ? "a capital" : "a intereses";
        var when = every == 0 ? $"con la cuota {at}" : $"{SelectedRepeat!.Name.ToLowerInvariant()} desde la cuota {at}";
        Extras.Add(new ExtraPaymentRow(extra, $"{Money.Format(amount, loan.Currency)} {kind} {when}"));
        Amount = string.Empty;
        await SafeRecalculateAsync(resetExtras: false);
    }

    [RelayCommand]
    private Task RemoveExtra(ExtraPaymentRow? row)
    {
        if (row is null) return Task.CompletedTask;
        Extras.Remove(row);
        return SafeRecalculateAsync(resetExtras: false);
    }

    [RelayCommand]
    private Task ClearExtras()
    {
        Extras.Clear();
        return SafeRecalculateAsync(resetExtras: false);
    }

    /// <summary>Lleva al registro de un abono real, con el primer abono a capital simulado como propuesta.</summary>
    [RelayCommand]
    private Task RegisterRealPrepayment()
    {
        if (SelectedLoan is null) return Task.CompletedTask;
        var first = Extras.Select(e => e.Extra).FirstOrDefault(e => e.Type == ExtraPaymentType.Capital);
        var amount = first is null ? string.Empty : $"&amount={Parse.Text(first.Amount)}";
        return GoToAsync($"{Routes.LoanPrepayment}?loanId={SelectedLoan.Id}&strategy={(int)Strategy}{amount}");
    }

    [RelayCommand]
    private Task OpenLoan() => SelectedLoan is null ? Task.CompletedTask : GoToAsync($"{Routes.LoanDetail}?id={SelectedLoan.Id}");

    private async Task RecalculateAsync(bool resetExtras)
    {
        if (resetExtras) Extras.Clear();
        HasExtras = Extras.Count > 0;
        Rows.Clear();
        _base = null;
        HasLoan = SelectedLoan is not null;
        if (SelectedLoan is not { } loan) return;

        var cal = await planning.GetCalendarAsync();
        var isPaid = await planning.GetLoanPaidPredicateAsync(loan);
        var c = loan.Currency;
        var semi = loan.Frequency == LoanFrequency.SemiMonthly;
        var done = await db.GetLoanPrepaymentsAsync(loan.Id);
        _base = LoanSimulator.Simulate(loan, cal, [], Strategy, isPaid, done);
        var sim = LoanSimulator.Simulate(loan, cal, Extras.Select(e => e.Extra), Strategy, isPaid, done);

        var balance = _base.FirstPending == 0 ? 0 : _base.Rows[_base.FirstPending - 1].Balance + _base.Rows[_base.FirstPending - 1].Principal;
        LoanInfo = _base.FirstPending == 0
            ? "Este préstamo ya está saldado."
            : $"{Money.Format(loan.Principal, c)} al {LoanCalculator.RateSummary(loan)} · Saldo actual {Money.Format(balance, c)} · "
              + $"próxima cuota: {_base.FirstPending} de {_base.Rows.Count}";
        if (string.IsNullOrWhiteSpace(AtInstallment) || Parse.Int(AtInstallment) < _base.FirstPending)
            AtInstallment = _base.FirstPending == 0 ? string.Empty : _base.FirstPending.ToString();
        AtInstallmentHint = _base.FirstPending == 0 ? string.Empty
            : $"Se paga junto con esa cuota (de la {_base.FirstPending} a la {_base.Rows.Count}).";

        PaymentBefore = Money.Format(_base.NextPayment, c);
        PaymentAfter = Money.Format(sim.PaymentAfterExtras, c);
        RemainingBefore = Duration(_base.RemainingInstallments, semi);
        RemainingAfter = Duration(sim.RemainingInstallments, semi);
        EndBefore = _base.EndDate is { } eb ? Money.ShortDate(eb) : "—";
        EndAfter = sim.EndDate is { } ea ? Money.ShortDate(ea) : "—";
        InterestBefore = Money.Format(_base.RemainingInterest, c);
        InterestAfter = Money.Format(sim.RemainingInterest, c);
        OutlayBefore = Money.Format(_base.RemainingOutlay, c);
        OutlayAfter = Money.Format(sim.RemainingOutlay, c);

        var saved = _base.RemainingInterest - sim.RemainingInterest;
        var fewer = _base.RemainingInstallments - sim.RemainingInstallments;
        IsSaving = saved > 0;
        Verdict = !HasExtras
            ? "Agregue uno o más abonos para ver cómo cambian el plazo, la cuota y los intereses."
            : saved <= 0
                ? "Estos abonos no reducen los intereses: solo adelantan pagos."
                : $"Ahorra {Money.Format(saved, c)} en intereses"
                  + (fewer > 0 ? $" y termina {Duration(fewer, semi)} antes" : string.Empty)
                  + (sim.PaymentAfterExtras > 0 && sim.PaymentAfterExtras < _base.NextPayment
                      ? $"; la cuota baja a {Money.Format(sim.PaymentAfterExtras, c)}" : string.Empty)
                  + (sim.PaymentAfterExtras == 0 ? "; el abono salda el préstamo" : string.Empty)
                  + ".";

        HasInterestNote = Extras.Any(e => e.Extra.Type == ExtraPaymentType.Interest);
        InterestNote = "Los abonos a intereses no bajan la deuda: cubren por adelantado los intereses de las cuotas siguientes "
                     + "(en esas fechas pagará menos), pero el total de intereses es el mismo. Para ahorrar, abone a capital.";

        foreach (var r in sim.Rows.Where(r => r.Number >= sim.FirstPending && sim.FirstPending > 0))
            Rows.Add(new SimulatedRowView(r, c));
    }

    /// <summary>"48 cuotas (4 años)" / "7 cuotas (7 meses)".</summary>
    private static string Duration(int installments, bool semiMonthly)
    {
        if (installments <= 0) return "0 cuotas";
        var months = semiMonthly ? (int)Math.Ceiling(installments / 2m) : installments;
        var (y, m) = (months / 12, months % 12);
        var span = (y, m) switch
        {
            (0, _) => $"{m} mes{(m == 1 ? "" : "es")}",
            (_, 0) => $"{y} año{(y == 1 ? "" : "s")}",
            _ => $"{y} año{(y == 1 ? "" : "s")} y {m} mes{(m == 1 ? "" : "es")}"
        };
        return $"{installments} cuota{(installments == 1 ? "" : "s")} ({span})";
    }
}
