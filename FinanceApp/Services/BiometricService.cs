namespace FinanceApp.Services;

public enum BiometricOutcome
{
    Success,
    Failed,
    Cancelled,
    Unavailable
}

/// <summary>
/// Autenticación biométrica del sistema: huella (Android), Touch ID / Face ID (iOS, Mac)
/// y Windows Hello (huella, rostro o PIN del equipo).
/// </summary>
public class BiometricService
{
    /// <summary>Nombre que verá el usuario ("huella", "Face ID", "Windows Hello").</summary>
    public string DisplayName =>
#if WINDOWS
        "Windows Hello";
#elif IOS || MACCATALYST
        new LocalAuthentication.LAContext() is var ctx && ctx.CanEvaluatePolicy(LocalAuthentication.LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out _)
            && ctx.BiometryType == LocalAuthentication.LABiometryType.FaceId ? "Face ID" : "Touch ID";
#else
        "huella";
#endif

    public async Task<bool> IsAvailableAsync()
    {
        try
        {
#if WINDOWS
            return await Windows.Security.Credentials.UI.UserConsentVerifier.CheckAvailabilityAsync()
                   == Windows.Security.Credentials.UI.UserConsentVerifierAvailability.Available;
#elif ANDROID
            await Task.CompletedTask;
            var ctx = Platform.AppContext;
            return AndroidX.Biometric.BiometricManager.From(ctx)
                       .CanAuthenticate(AndroidX.Biometric.BiometricManager.Authenticators.BiometricWeak)
                   == AndroidX.Biometric.BiometricManager.BiometricSuccess;
#elif IOS || MACCATALYST
            await Task.CompletedTask;
            return new LocalAuthentication.LAContext().CanEvaluatePolicy(
                LocalAuthentication.LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out _);
#else
            await Task.CompletedTask;
            return false;
#endif
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return false;
        }
    }

    /// <param name="reason">Motivo mostrado en el diálogo del sistema.</param>
    /// <param name="cancelText">Texto del botón para volver a la clave.</param>
    public async Task<BiometricOutcome> AuthenticateAsync(string reason, string cancelText = "Usar clave")
    {
        if (!await IsAvailableAsync()) return BiometricOutcome.Unavailable;
        try
        {
#if WINDOWS
            return await AuthenticateWindowsAsync(reason);
#elif ANDROID
            return await MainThread.InvokeOnMainThreadAsync(() => AuthenticateAndroidAsync(reason, cancelText));
#elif IOS || MACCATALYST
            return await AuthenticateAppleAsync(reason, cancelText);
#else
            await Task.CompletedTask;
            return BiometricOutcome.Unavailable;
#endif
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return BiometricOutcome.Failed;
        }
    }

#if WINDOWS
    private static async Task<BiometricOutcome> AuthenticateWindowsAsync(string reason)
    {
        // En apps de escritorio el diálogo debe asociarse a la ventana para aparecer al frente.
        var window = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        var result = window is not null
            ? await Windows.Security.Credentials.UI.UserConsentVerifierInterop.RequestVerificationForWindowAsync(
                WinRT.Interop.WindowNative.GetWindowHandle(window), reason)
            : await Windows.Security.Credentials.UI.UserConsentVerifier.RequestVerificationAsync(reason);
        return result switch
        {
            Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified => BiometricOutcome.Success,
            Windows.Security.Credentials.UI.UserConsentVerificationResult.Canceled => BiometricOutcome.Cancelled,
            _ => BiometricOutcome.Failed
        };
    }
#endif

#if ANDROID
    private static Task<BiometricOutcome> AuthenticateAndroidAsync(string reason, string cancelText)
    {
        if (Platform.CurrentActivity is not AndroidX.Fragment.App.FragmentActivity activity)
            return Task.FromResult(BiometricOutcome.Unavailable);

        var tcs = new TaskCompletionSource<BiometricOutcome>();
        if (AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity) is not { } executor)
            return Task.FromResult(BiometricOutcome.Unavailable);
        var prompt = new AndroidX.Biometric.BiometricPrompt(activity, executor, new AndroidCallback(tcs));
        var info = new AndroidX.Biometric.BiometricPrompt.PromptInfo.Builder()
            .SetTitle("Mis Finanzas")
            .SetSubtitle(reason)
            .SetNegativeButtonText(cancelText)
            .SetAllowedAuthenticators(AndroidX.Biometric.BiometricManager.Authenticators.BiometricWeak)
            .Build();
        prompt.Authenticate(info);
        return tcs.Task;
    }

    private sealed class AndroidCallback(TaskCompletionSource<BiometricOutcome> tcs) : AndroidX.Biometric.BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(AndroidX.Biometric.BiometricPrompt.AuthenticationResult result) =>
            tcs.TrySetResult(BiometricOutcome.Success);

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString) =>
            tcs.TrySetResult(errorCode is AndroidX.Biometric.BiometricPrompt.ErrorNegativeButton
                                       or AndroidX.Biometric.BiometricPrompt.ErrorUserCanceled
                                       or AndroidX.Biometric.BiometricPrompt.ErrorCanceled
                ? BiometricOutcome.Cancelled
                : BiometricOutcome.Failed);

        // Un intento no reconocido: el diálogo sigue abierto para reintentar.
        public override void OnAuthenticationFailed() { }
    }
#endif

#if IOS || MACCATALYST
    private static async Task<BiometricOutcome> AuthenticateAppleAsync(string reason, string cancelText)
    {
        using var ctx = new LocalAuthentication.LAContext { LocalizedCancelTitle = cancelText, LocalizedFallbackTitle = "" };
        var (ok, error) = await ctx.EvaluatePolicyAsync(LocalAuthentication.LAPolicy.DeviceOwnerAuthenticationWithBiometrics, reason);
        if (ok) return BiometricOutcome.Success;
        return error?.Code is (long)LocalAuthentication.LAStatus.UserCancel
                           or (long)LocalAuthentication.LAStatus.AppCancel
                           or (long)LocalAuthentication.LAStatus.SystemCancel
                           or (long)LocalAuthentication.LAStatus.UserFallback
            ? BiometricOutcome.Cancelled
            : BiometricOutcome.Failed;
    }
#endif
}
