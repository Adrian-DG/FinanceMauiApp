using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>
/// Registra un abono a capital real sobre un préstamo. Muestra el efecto antes de guardar y exige la
/// autorización del usuario: confirmación explícita y, si la app tiene clave, verificación de identidad
/// (huella / Windows Hello o la clave).
/// Parámetros de navegación: "loanId" (obligatorio), "amount" y "strategy" (opcionales, desde el simulador).
/// </summary>
public partial class LoanPrepaymentViewModel(Database db, PlanningService planning, AppLockService appLock,
    BiometricService biometric) : BaseViewModel, IQueryAttributable
{
    private int _loanId;
    private string? _initialAmount;
    private ExtraPaymentStrategy? _initialStrategy;
    private Loan? _loan;
    private BusinessCalendar? _cal;
    private List<AmortizationRow> _schedule = [];
    private List<LoanPrepayment> _done = [];
    private decimal _balance;
    private AmortizationRow? _next;

    public ObservableCollection<SavingsAccount> Accounts { get; } = [];
    public ObservableCollection<ChipOption> Strategies { get; } =
    [
        new((int)ExtraPaymentStrategy.ReduceTerm, "Reducir plazo"),
        new((int)ExtraPaymentStrategy.ReducePayment, "Reducir cuota")
    ];

    [ObservableProperty] public partial string LoanInfo { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial SavingsAccount? Account { get; set; }
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial ExtraPaymentStrategy Strategy { get; set; }
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPreview { get; set; }
    [ObservableProperty] public partial bool CanRegister { get; set; }

    // Autorización
    [ObservableProperty] public partial bool RequiresPassword { get; set; }
    [ObservableProperty] public partial bool CanUseBiometric { get; set; }
    [ObservableProperty] public partial string Password { get; set; } = string.Empty;
    [ObservableProperty] public partial string AuthHint { get; set; } = string.Empty;

    public DateTime Today => DateTime.Today;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _loanId = query.TryGetValue("loanId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
        _initialAmount = query.TryGetValue("amount", out var a) ? a?.ToString() : null;
        _initialStrategy = query.TryGetValue("strategy", out var s) && int.TryParse(s?.ToString(), out var st)
            ? (ExtraPaymentStrategy)st : null;
    }

    public override async Task LoadAsync()
    {
        _loan = await db.GetAsync<Loan>(_loanId);
        if (_loan is null)
        {
            await AlertAsync("No se encontró el préstamo.");
            await GoBackAsync();
            return;
        }
        Title = "Abonar a capital";
        _cal = await planning.GetCalendarAsync();
        await ReloadScheduleAsync();

        var keep = Account?.Id ?? _loan.AccountId;
        Accounts.Clear();
        foreach (var acc in (await db.GetAllAsync<SavingsAccount>()).Where(a => a.Currency == _loan.Currency).OrderBy(a => a.Name))
            Accounts.Add(acc);
        Account = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault();

        if (_initialAmount is not null) { Amount = _initialAmount; _initialAmount = null; }
        if (_initialStrategy is { } st) { Strategy = st; _initialStrategy = null; }
        SelectChip();

        RequiresPassword = appLock.IsEnabled;
        CanUseBiometric = appLock.BiometricEnabled && await biometric.IsAvailableAsync();
        AuthHint = !appLock.IsEnabled
            ? "Se le pedirá confirmar el abono. Para exigir además su clave o huella, active la clave en Más › Seguridad."
            : CanUseBiometric
                ? $"Para autorizar, escriba su clave o use {biometric.DisplayName} al registrar."
                : "Para autorizar, escriba la clave de la app.";
        UpdatePreview();
    }

    private async Task ReloadScheduleAsync()
    {
        _done = await db.GetLoanPrepaymentsAsync(_loan!.Id);
        _schedule = LoanCalculator.Schedule(_loan, _cal!, await planning.GetLoanPaidPredicateAsync(_loan), _done);
        _balance = LoanCalculator.CurrentBalance(_schedule, _loan);
        _next = _schedule.FirstOrDefault(r => !r.IsPaid && !r.IsPayoff);
        var c = _loan.Currency;
        LoanInfo = _next is null || _balance <= 0
            ? "Este préstamo ya está saldado."
            : $"{_loan.Name} · Saldo pendiente {Money.Format(_balance, c)} · Cuota {Money.Format(_next.TotalPayment, c)} · "
              + $"el abono se aplica antes de la cuota {_next.Number} ({Money.ShortDate(_next.Date)}).";
        CanRegister = _next is not null && _balance > 0;
    }

    partial void OnAmountChanged(string value) => UpdatePreview();

    [RelayCommand]
    private void SelectStrategy(ChipOption? chip)
    {
        if (chip is null) return;
        Strategy = (ExtraPaymentStrategy)chip.Value;
        SelectChip();
        UpdatePreview();
    }

    private void SelectChip()
    {
        foreach (var c in Strategies) c.IsSelected = c.Value == (int)Strategy;
    }

    /// <summary>Plan con el abono propuesto (sin guardarlo).</summary>
    private List<AmortizationRow>? ProposedSchedule(decimal amount) =>
        _loan is null || _cal is null || _next is null ? null
        : LoanCalculator.Schedule(_loan, _cal, (n, _) => _schedule.FirstOrDefault(r => r.Number == n)?.IsPaid ?? false,
            _done.Append(new LoanPrepayment { LoanId = _loan.Id, Amount = amount, BeforeInstallment = _next.Number, Strategy = Strategy }));

    private void UpdatePreview()
    {
        HasPreview = false;
        if (_loan is null || _next is null || !Parse.TryDecimal(Amount, out var amount) || amount <= 0) return;
        var c = _loan.Currency;
        if (amount > _balance)
        {
            Preview = $"El abono supera el saldo pendiente ({Money.Format(_balance, c)}).";
            HasPreview = true;
            return;
        }
        var after = ProposedSchedule(amount)!;
        var pending = _schedule.Where(r => r.Number >= _next.Number).ToList();
        var pendingAfter = after.Where(r => r.Number >= _next.Number && !r.IsPayoff).ToList();
        var saved = pending.Sum(r => r.Interest) - pendingAfter.Sum(r => r.Interest);
        var newPayment = pendingAfter.FirstOrDefault()?.TotalPayment ?? 0;
        // Seguros de las cuotas que desaparecen (al terminar antes ya no se cobran).
        var chargesSaved = pending.Sum(r => r.Charges) - pendingAfter.Sum(r => r.Charges);
        var chargesText = chargesSaved > 0 ? $"\nSeguros y cargos que ya no paga: {Money.Format(chargesSaved, c)}" : string.Empty;

        Preview = amount == _balance
            ? $"Este abono salda el préstamo. Ahorra {Money.Format(saved, c)} en intereses." + chargesText
            : $"Saldo después del abono: {Money.Format(_balance - amount, c)}\n"
              + $"Cuota: {Money.Format(_next.TotalPayment, c)} → {Money.Format(newPayment, c)}"
              + (_next.Charges > 0 ? $" (incluye {Money.Format(_next.Charges, c)} de seguros, que no cambian)" : string.Empty) + "\n"
              + $"Cuotas pendientes: {pending.Count} → {pendingAfter.Count}"
              + (pendingAfter.LastOrDefault() is { } last ? $" (termina el {Money.ShortDate(last.Date)})" : string.Empty) + "\n"
              + $"Intereses que ahorra: {Money.Format(saved, c)}" + chargesText;
        HasPreview = true;
    }

    [RelayCommand]
    private async Task UseBiometricAuth() => await Register(useBiometric: true);

    [RelayCommand]
    private Task RegisterPrepayment() => Register(useBiometric: false);

    private async Task Register(bool useBiometric)
    {
        if (_loan is null || IsBusy) return;
        var c = _loan.Currency;
        if (_next is null || _balance <= 0)
        {
            await AlertAsync("Este préstamo ya está saldado.");
            return;
        }
        if (!Parse.TryDecimal(Amount, out var amount) || amount <= 0)
        {
            await AlertAsync("Indique el monto del abono.");
            return;
        }
        if (amount > _balance)
        {
            await AlertAsync($"El abono no puede ser mayor que el saldo pendiente ({Money.Format(_balance, c)}).");
            return;
        }
        if (Account is null)
        {
            await AlertAsync($"Seleccione la cuenta en {(c == Currency.USD ? "dólares" : "pesos")} desde la que se paga el abono.");
            return;
        }
        if (Date.Date > DateTime.Today)
        {
            await AlertAsync("La fecha del abono no puede ser futura: registre el abono cuando lo realice.");
            return;
        }

        // 1) Confirmación explícita con el detalle de lo que se va a registrar.
        var available = (await planning.GetBalancesAsync()).GetValueOrDefault(Account.Id);
        var warning = available < amount
            ? $"\n\n⚠ La cuenta {Account.Name} tiene {Money.Format(available, c)}: quedará en negativo."
            : string.Empty;
        var effect = Strategy == ExtraPaymentStrategy.ReduceTerm ? "reducir el plazo (se mantiene la cuota)" : "reducir la cuota (se mantiene el plazo)";
        var ok = await ConfirmAsync(
            $"Abono a capital de {Money.Format(amount, c)} al préstamo {_loan.Name}.\n"
            + $"Sale de: {Account.Name} · Fecha: {Money.ShortDate(Date)}\n"
            + $"Efecto: {effect}.\n\n"
            + (HasPreview ? Preview + "\n\n" : string.Empty)
            + "Se registrará un gasto en la cuenta y la tabla de amortización se recalculará." + warning,
            "¿Autoriza este abono?", "Autorizar", "Cancelar");
        if (!ok) return;

        // 2) Verificación de identidad si la app tiene clave.
        if (!await AuthorizeAsync(useBiometric)) return;

        IsBusy = true;
        try
        {
            await db.RegisterLoanPrepaymentAsync(_loan, new LoanPrepayment
            {
                Date = Date.Date,
                Amount = amount,
                BeforeInstallment = _next.Number,
                Strategy = Strategy,
                AccountId = Account.Id,
                Notes = Notes.Trim()
            });
            Password = string.Empty;
            Toast.Show(amount == _balance ? "Abono registrado: préstamo saldado" : "Abono registrado");
            await GoBackAsync();
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex, "No se pudo registrar el abono");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> AuthorizeAsync(bool useBiometric)
    {
        if (!appLock.IsEnabled) return true;
        if (appLock.LockoutRemaining is { } left)
        {
            await AlertAsync($"Demasiados intentos fallidos. Espere {Math.Ceiling(left.TotalSeconds)} segundos.");
            return false;
        }
        if (useBiometric)
        {
            var result = await biometric.AuthenticateAsync($"Autorizar abono a {_loan!.Name}", "Cancelar");
            if (result == BiometricOutcome.Success) return true;
            if (result != BiometricOutcome.Cancelled)
                await AlertAsync($"No se pudo verificar con {biometric.DisplayName}. Escriba su clave para autorizar.");
            return false;
        }
        if (string.IsNullOrEmpty(Password))
        {
            await AlertAsync(CanUseBiometric
                ? $"Escriba la clave de la app o use {biometric.DisplayName} para autorizar el abono."
                : "Escriba la clave de la app para autorizar el abono.");
            return false;
        }
        var password = Password;
        if (await Task.Run(() => appLock.VerifyPassword(password))) return true;
        Password = string.Empty;
        await AlertAsync("La clave no es correcta. El abono no se registró.");
        return false;
    }
}
