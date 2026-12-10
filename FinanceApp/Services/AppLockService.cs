using System.Security.Cryptography;
using System.Text;

namespace FinanceApp.Services;

/// <summary>
/// Acceso protegido para un usuario local único: usuario + clave (obligatoria), desbloqueo
/// opcional con biometría (huella, Face ID, Windows Hello) y código de recuperación.
/// </summary>
/// <remarks>
/// La clave y el código de recuperación se guardan solo como hash PBKDF2-SHA256 con sal
/// (nunca en texto plano), en las preferencias de la app. Esto protege el acceso a la app;
/// la base de datos no está cifrada.
/// </remarks>
public class AppLockService
{
    private const string KeyUser = "Lock.User";
    private const string KeyPassword = "Lock.PasswordHash";
    private const string KeyRecovery = "Lock.RecoveryHash";
    private const string KeyBiometric = "Lock.Biometric";
    private const string KeyFailed = "Lock.FailedAttempts";
    private const string KeyLockedUntil = "Lock.LockedUntilTicks";

    private const int Iterations = 210_000;
    private const int FreeAttempts = 5;
    public const int MinPasswordLength = 6;

    private const string KeyRelockMinutes = "Lock.RelockMinutes";
    private const string KeyHideContent = "Lock.HideContent";

    /// <summary>Minutos en segundo plano tras los que se vuelve a pedir la clave (0 = de inmediato).</summary>
    public static int RelockMinutes
    {
        get => Preferences.Default.Get(KeyRelockMinutes, 1);
        set => Preferences.Default.Set(KeyRelockMinutes, Math.Max(0, value));
    }

    /// <summary>Tiempo en segundo plano tras el cual se vuelve a pedir la clave.</summary>
    public static TimeSpan RelockAfter => TimeSpan.FromMinutes(RelockMinutes);

    /// <summary>Ocultar el contenido en la lista de apps recientes y bloquear capturas de pantalla (Android).</summary>
    public static bool HideContent
    {
        get => Preferences.Default.Get(KeyHideContent, false);
        set
        {
            Preferences.Default.Set(KeyHideContent, value);
            ApplyHideContent();
        }
    }

    /// <summary>Aplica <see cref="HideContent"/> a la ventana actual (FLAG_SECURE en Android; sin efecto en otras plataformas).</summary>
    public static void ApplyHideContent()
    {
#if ANDROID
        var window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
        if (window is null) return;
        if (HideContent) window.SetFlags(Android.Views.WindowManagerFlags.Secure, Android.Views.WindowManagerFlags.Secure);
        else window.ClearFlags(Android.Views.WindowManagerFlags.Secure);
#endif
    }

    private DateTime? _sleptAt;

    public bool IsEnabled => !string.IsNullOrEmpty(Preferences.Default.Get<string?>(KeyPassword, null));

    public string UserName => Preferences.Default.Get(KeyUser, string.Empty);

    public bool BiometricEnabled
    {
        get => IsEnabled && Preferences.Default.Get(KeyBiometric, false);
        set => Preferences.Default.Set(KeyBiometric, value);
    }

    // ------------------------------------------------------------ Configuración

    /// <summary>Activa la protección. Devuelve el código de recuperación (se muestra una sola vez).</summary>
    public string Configure(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(userName)) throw new UserMessageException("Indique el usuario.");
        if (ValidatePassword(password) is { } error) throw new UserMessageException(error);
        Preferences.Default.Set(KeyUser, userName.Trim());
        Preferences.Default.Set(KeyPassword, Hash(password));
        ResetAttempts();
        return NewRecoveryCode();
    }

    public void ChangePassword(string newPassword)
    {
        if (ValidatePassword(newPassword) is { } error) throw new UserMessageException(error);
        Preferences.Default.Set(KeyPassword, Hash(newPassword));
        ResetAttempts();
    }

    /// <summary>Genera y guarda un código de recuperación nuevo (invalida el anterior).</summary>
    public string NewRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sin 0/O, 1/I
        var chars = Enumerable.Range(0, 12).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray();
        var code = $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}-{new string(chars, 8, 4)}";
        Preferences.Default.Set(KeyRecovery, Hash(NormalizeCode(code)));
        return code;
    }

    public void Disable()
    {
        foreach (var k in new[] { KeyUser, KeyPassword, KeyRecovery, KeyBiometric, KeyFailed, KeyLockedUntil })
            Preferences.Default.Remove(k);
    }

    public static string? ValidatePassword(string? password) =>
        string.IsNullOrEmpty(password) || password.Length < MinPasswordLength
            ? $"La clave debe tener al menos {MinPasswordLength} caracteres."
            : null;

    // ------------------------------------------------------------ Verificación

    /// <summary>Tiempo de espera restante tras demasiados intentos fallidos.</summary>
    public TimeSpan? LockoutRemaining
    {
        get
        {
            var until = new DateTime(Preferences.Default.Get(KeyLockedUntil, 0L), DateTimeKind.Utc);
            var left = until - DateTime.UtcNow;
            return left > TimeSpan.Zero ? left : null;
        }
    }

    /// <summary>Verifica usuario y clave, contando intentos fallidos.</summary>
    public bool VerifyCredentials(string? userName, string? password)
    {
        if (LockoutRemaining is not null) return false;
        var ok = string.Equals(userName?.Trim(), UserName, StringComparison.OrdinalIgnoreCase)
                 & VerifyHash(password ?? string.Empty, Preferences.Default.Get(KeyPassword, string.Empty));
        RegisterAttempt(ok);
        return ok;
    }

    /// <summary>Verifica solo la clave (para operaciones sensibles con la app ya abierta).</summary>
    public bool VerifyPassword(string? password)
    {
        if (LockoutRemaining is not null) return false;
        var ok = VerifyHash(password ?? string.Empty, Preferences.Default.Get(KeyPassword, string.Empty));
        RegisterAttempt(ok);
        return ok;
    }

    public bool VerifyRecoveryCode(string? code)
    {
        if (LockoutRemaining is not null) return false;
        var ok = VerifyHash(NormalizeCode(code ?? string.Empty), Preferences.Default.Get(KeyRecovery, string.Empty));
        RegisterAttempt(ok);
        return ok;
    }

    private void RegisterAttempt(bool ok)
    {
        if (ok)
        {
            ResetAttempts();
            return;
        }
        var failed = Preferences.Default.Get(KeyFailed, 0) + 1;
        Preferences.Default.Set(KeyFailed, failed);
        if (failed >= FreeAttempts)
        {
            // 30 s, 1 min, 2 min… hasta 15 min.
            var seconds = Math.Min(900, 30 * Math.Pow(2, failed - FreeAttempts));
            Preferences.Default.Set(KeyLockedUntil, DateTime.UtcNow.AddSeconds(seconds).Ticks);
        }
    }

    private static void ResetAttempts()
    {
        Preferences.Default.Remove(KeyFailed);
        Preferences.Default.Remove(KeyLockedUntil);
    }

    public int FailedAttempts => Preferences.Default.Get(KeyFailed, 0);

    // ------------------------------------------------------------ Sesión

    public bool IsUnlocked { get; private set; }

    public void MarkUnlocked() => IsUnlocked = true;

    public void MarkSleep() => _sleptAt = DateTime.UtcNow;

    /// <summary>Al volver del segundo plano: bloquear si pasó más de <see cref="RelockAfter"/>.</summary>
    public bool ShouldLockOnResume()
    {
        if (!IsEnabled || !IsUnlocked) return false;
        var away = _sleptAt is { } t ? DateTime.UtcNow - t : TimeSpan.Zero;
        _sleptAt = null;
        if (away < RelockAfter) return false;
        IsUnlocked = false;
        return true;
    }

    // ------------------------------------------------------------ Hash

    private static string NormalizeCode(string code) =>
        new(code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>"pbkdf2-sha256$iteraciones$sal$hash" (Base64).</summary>
    public static string Hash(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyHash(string secret, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
