using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>
/// Pantalla de bloqueo. No usa Shell (se muestra antes de la app), por eso los mensajes
/// se muestran en la propia pantalla y no en diálogos.
/// </summary>
public partial class LockViewModel(AppLockService appLock, BiometricService biometric) : ObservableObject
{
    private bool _autoPrompted;

    /// <summary>Se invoca al desbloquear correctamente.</summary>
    public Action? Unlocked { get; set; }

    [ObservableProperty] public partial string UserName { get; set; } = string.Empty;
    [ObservableProperty] public partial string Password { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string InfoText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasInfo { get; set; }
    [ObservableProperty] public partial bool CanUseBiometric { get; set; }
    [ObservableProperty] public partial string BiometricButtonText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial bool IsRecoveryMode { get; set; }
    public bool IsLoginMode => !IsRecoveryMode && !IsNewCodeMode;

    /// <summary>Tras recuperar el acceso se muestra un código nuevo (el usado deja de servir).</summary>
    [ObservableProperty] public partial bool IsNewCodeMode { get; set; }
    [ObservableProperty] public partial string NewRecoveryCodeText { get; set; } = string.Empty;
    [ObservableProperty] public partial string RecoveryCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewPassword { get; set; } = string.Empty;
    [ObservableProperty] public partial string ConfirmPassword { get; set; } = string.Empty;

    partial void OnIsRecoveryModeChanged(bool value) => OnPropertyChanged(nameof(IsLoginMode));
    partial void OnIsNewCodeModeChanged(bool value) => OnPropertyChanged(nameof(IsLoginMode));

    /// <summary>Al aparecer: prepara la pantalla y, si está activada, pide la biometría una vez.</summary>
    public async Task AppearAsync()
    {
        UserName = appLock.UserName;
        Password = string.Empty;
        CanUseBiometric = appLock.BiometricEnabled && await biometric.IsAvailableAsync();
        BiometricButtonText = $"Entrar con {biometric.DisplayName}";
        ShowLockout();
        if (CanUseBiometric && !_autoPrompted && appLock.LockoutRemaining is null)
        {
            _autoPrompted = true;
            await UseBiometric();
        }
    }

    private void SetError(string text)
    {
        ErrorText = text;
        HasError = !string.IsNullOrEmpty(text);
    }

    private void SetInfo(string text)
    {
        InfoText = text;
        HasInfo = !string.IsNullOrEmpty(text);
    }

    private bool ShowLockout()
    {
        if (appLock.LockoutRemaining is not { } left)
        {
            SetError(string.Empty);
            return false;
        }
        SetError($"Demasiados intentos fallidos. Espere {Math.Ceiling(left.TotalSeconds)} segundos e intente de nuevo.");
        return true;
    }

    [RelayCommand]
    private async Task Login()
    {
        if (IsBusy || ShowLockout()) return;
        IsBusy = true;
        try
        {
            // PBKDF2 tarda unos milisegundos: fuera del hilo de la interfaz.
            var (user, pass) = (UserName, Password);
            var ok = await Task.Run(() => appLock.VerifyCredentials(user, pass));
            if (ok)
            {
                Unlock();
                return;
            }
            Password = string.Empty;
            if (!ShowLockout())
                SetError("Usuario o clave incorrectos.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UseBiometric()
    {
        if (ShowLockout()) return;
        var result = await biometric.AuthenticateAsync("Desbloquear Mis Finanzas");
        switch (result)
        {
            case BiometricOutcome.Success:
                Unlock();
                break;
            case BiometricOutcome.Failed:
                SetError($"No se pudo verificar con {biometric.DisplayName}. Use su clave.");
                break;
            case BiometricOutcome.Unavailable:
                CanUseBiometric = false;
                SetError($"{biometric.DisplayName} no está disponible en este dispositivo. Use su clave.");
                break;
        }
    }

    [RelayCommand]
    private async Task CopyNewCode()
    {
        try
        {
            await Clipboard.Default.SetTextAsync(NewRecoveryCodeText);
            SetInfo("Código copiado. Guárdelo en un lugar seguro.");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    [RelayCommand]
    private void ContinueAfterRecovery()
    {
        NewRecoveryCodeText = string.Empty;
        IsNewCodeMode = false;
        Unlock();
    }

    private void Unlock()
    {
        Password = RecoveryCode = NewPassword = ConfirmPassword = string.Empty;
        SetError(string.Empty);
        SetInfo(string.Empty);
        IsRecoveryMode = false;
        appLock.MarkUnlocked();
        Unlocked?.Invoke();
    }

    [RelayCommand]
    private void StartRecovery()
    {
        SetError(string.Empty);
        SetInfo("Escriba el código de recuperación que se le mostró al activar la protección y elija una clave nueva.");
        IsRecoveryMode = true;
    }

    [RelayCommand]
    private void CancelRecovery()
    {
        SetError(string.Empty);
        SetInfo(string.Empty);
        RecoveryCode = NewPassword = ConfirmPassword = string.Empty;
        IsRecoveryMode = false;
    }

    [RelayCommand]
    private async Task Recover()
    {
        if (IsBusy || ShowLockout()) return;
        if (AppLockService.ValidatePassword(NewPassword) is { } error)
        {
            SetError(error);
            return;
        }
        if (NewPassword != ConfirmPassword)
        {
            SetError("Las claves no coinciden.");
            return;
        }
        IsBusy = true;
        try
        {
            var code = RecoveryCode;
            if (!await Task.Run(() => appLock.VerifyRecoveryCode(code)))
            {
                if (!ShowLockout()) SetError("El código de recuperación no es correcto.");
                return;
            }
            var newPassword = NewPassword;
            await Task.Run(() => appLock.ChangePassword(newPassword));
            // El código usado queda invalidado: se genera otro y se muestra una sola vez.
            NewRecoveryCodeText = appLock.NewRecoveryCode();
            RecoveryCode = NewPassword = ConfirmPassword = string.Empty;
            SetError(string.Empty);
            SetInfo(string.Empty);
            IsRecoveryMode = false;
            IsNewCodeMode = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>Ajustes de seguridad: activar/desactivar la protección, cambiar clave, biometría y recuperación.</summary>
public partial class SecurityViewModel(AppLockService appLock, BiometricService biometric) : BaseViewModel
{
    [ObservableProperty] public partial bool IsEnabled { get; set; }
    public bool IsDisabled => !IsEnabled;
    [ObservableProperty] public partial string StatusText { get; set; } = string.Empty;

    // Activar
    [ObservableProperty] public partial string NewUserName { get; set; } = string.Empty;
    [ObservableProperty] public partial string NewPassword { get; set; } = string.Empty;
    [ObservableProperty] public partial string ConfirmPassword { get; set; } = string.Empty;

    // Con la protección activa
    [ObservableProperty] public partial string CurrentPassword { get; set; } = string.Empty;
    [ObservableProperty] public partial string ChangedPassword { get; set; } = string.Empty;
    [ObservableProperty] public partial string ChangedConfirm { get; set; } = string.Empty;
    [ObservableProperty] public partial bool BiometricAvailable { get; set; }
    [ObservableProperty] public partial bool BiometricEnabled { get; set; }
    [ObservableProperty] public partial string BiometricLabel { get; set; } = string.Empty;
    [ObservableProperty] public partial string BiometricHint { get; set; } = string.Empty;

    public IReadOnlyList<Models.PickerOption> RelockOptions { get; } =
    [
        new(0, "De inmediato"),
        new(1, "Después de 1 minuto"),
        new(5, "Después de 5 minutos"),
        new(15, "Después de 15 minutos")
    ];
    [ObservableProperty] public partial Models.PickerOption? SelectedRelock { get; set; }
    [ObservableProperty] public partial bool HideContent { get; set; }
    public bool IsAndroid => DeviceInfo.Platform == DevicePlatform.Android;

    partial void OnSelectedRelockChanged(Models.PickerOption? value)
    {
        if (_loading || value is null) return;
        AppLockService.RelockMinutes = value.Value;
        StatusText = EnabledStatus();
    }

    partial void OnHideContentChanged(bool value)
    {
        if (!_loading) AppLockService.HideContent = value;
    }

    private string EnabledStatus() =>
        $"La app pide usuario y clave al abrirse y al volver "
        + (AppLockService.RelockMinutes == 0 ? "del segundo plano." : $"después de {AppLockService.RelockMinutes} minuto{(AppLockService.RelockMinutes == 1 ? "" : "s")} en segundo plano.")
        + $" Usuario: {appLock.UserName}";

    private bool _loading;

    partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(IsDisabled));

    public override async Task LoadAsync()
    {
        Title = "Seguridad y acceso";
        _loading = true;
        try
        {
            IsEnabled = appLock.IsEnabled;
            StatusText = IsEnabled
                ? EnabledStatus()
                : "La app se abre sin pedir clave. Active la protección para que solo usted pueda ver sus finanzas.";
            BiometricAvailable = await biometric.IsAvailableAsync();
            BiometricEnabled = appLock.BiometricEnabled;
            SelectedRelock = RelockOptions.FirstOrDefault(o => o.Value == AppLockService.RelockMinutes) ?? RelockOptions[1];
            HideContent = AppLockService.HideContent;
            BiometricLabel = $"Desbloquear con {biometric.DisplayName}";
            BiometricHint = BiometricAvailable
                ? $"Podrá entrar con {biometric.DisplayName}; la clave sigue funcionando por si falla."
                : "Este dispositivo no tiene huella ni otro método biométrico configurado.";
            CurrentPassword = ChangedPassword = ChangedConfirm = NewPassword = ConfirmPassword = string.Empty;
            if (string.IsNullOrWhiteSpace(NewUserName)) NewUserName = "usuario";
        }
        finally
        {
            _loading = false;
        }
    }

    [RelayCommand]
    private async Task Enable()
    {
        if (string.IsNullOrWhiteSpace(NewUserName))
        {
            await AlertAsync("Indique un nombre de usuario.");
            return;
        }
        if (AppLockService.ValidatePassword(NewPassword) is { } error)
        {
            await AlertAsync(error);
            return;
        }
        if (NewPassword != ConfirmPassword)
        {
            await AlertAsync("Las claves no coinciden.");
            return;
        }
        var (user, pass) = (NewUserName, NewPassword);
        var code = await Task.Run(() => appLock.Configure(user, pass));
        appLock.MarkUnlocked();
        await ShowRecoveryCodeAsync(code);
        await LoadAsync();
    }

    private async Task ShowRecoveryCodeAsync(string code)
    {
        await AlertAsync($"Su código de recuperación es:\n\n{code}\n\nAnótelo y guárdelo en un lugar seguro. "
                         + "Es la única forma de recuperar el acceso si olvida la clave; no se volverá a mostrar.",
            "Código de recuperación");
        if (await ConfirmAsync("¿Copiar el código al portapapeles para guardarlo?", "Código de recuperación"))
            await Clipboard.Default.SetTextAsync(code);
    }

    /// <summary>Verifica la clave actual escrita en el formulario (para cambios sensibles).</summary>
    private async Task<bool> CheckCurrentAsync()
    {
        if (appLock.LockoutRemaining is { } left)
        {
            await AlertAsync($"Demasiados intentos fallidos. Espere {Math.Ceiling(left.TotalSeconds)} segundos.");
            return false;
        }
        var current = CurrentPassword;
        if (await Task.Run(() => appLock.VerifyPassword(current))) return true;
        CurrentPassword = string.Empty;
        await AlertAsync("La clave actual no es correcta.");
        return false;
    }

    [RelayCommand]
    private async Task ChangePassword()
    {
        if (AppLockService.ValidatePassword(ChangedPassword) is { } error)
        {
            await AlertAsync(error);
            return;
        }
        if (ChangedPassword != ChangedConfirm)
        {
            await AlertAsync("Las claves nuevas no coinciden.");
            return;
        }
        if (!await CheckCurrentAsync()) return;
        var pass = ChangedPassword;
        await Task.Run(() => appLock.ChangePassword(pass));
        await AlertAsync("Clave cambiada.");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NewRecoveryCode()
    {
        if (!await CheckCurrentAsync()) return;
        var code = appLock.NewRecoveryCode();
        await ShowRecoveryCodeAsync(code);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task Disable()
    {
        if (!await CheckCurrentAsync()) return;
        if (!await ConfirmAsync("La app dejará de pedir usuario y clave. ¿Desactivar la protección?")) return;
        appLock.Disable();
        await LoadAsync();
    }

    partial void OnBiometricEnabledChanged(bool value)
    {
        if (_loading || value == appLock.BiometricEnabled) return;
        _ = ToggleBiometricAsync(value);
    }

    private async Task ToggleBiometricAsync(bool enable)
    {
        try
        {
            if (enable)
            {
                // Confirmar que la biometría funciona antes de activarla.
                var result = await biometric.AuthenticateAsync($"Activar el desbloqueo con {biometric.DisplayName}", "Cancelar");
                if (result != BiometricOutcome.Success)
                {
                    if (result == BiometricOutcome.Failed)
                        await AlertAsync($"No se pudo verificar con {biometric.DisplayName}.");
                    _loading = true;
                    BiometricEnabled = false;
                    _loading = false;
                    return;
                }
            }
            appLock.BiometricEnabled = enable;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "Error");
        }
    }
}
