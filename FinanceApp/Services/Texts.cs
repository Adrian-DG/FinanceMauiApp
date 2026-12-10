namespace FinanceApp.Services;

/// <summary>Ayudas de redacción para los textos de la app.</summary>
public static class Texts
{
    /// <summary>"1 cuenta" / "3 cuentas" (singular solo para 1).</summary>
    public static string Count(decimal n, string singular, string plural) =>
        $"{n:0} {(n == 1 ? singular : plural)}";

    /// <summary>Singular o plural según la cantidad, sin el número.</summary>
    public static string Word(decimal n, string singular, string plural) => n == 1 ? singular : plural;

    /// <summary>Mensaje para errores inesperados (el detalle técnico queda en el registro de errores).</summary>
    public const string UnexpectedError =
        "Ocurrió un problema inesperado. Intente de nuevo; si continúa, el detalle quedó guardado en el registro de errores de la app.";

    /// <summary>Texto que puede mostrarse al usuario: el de un <see cref="UserMessageException"/>, si no uno genérico.</summary>
    public static string ForUser(Exception ex) => ex is UserMessageException ? ex.Message : UnexpectedError;
}

/// <summary>Error con un mensaje pensado para el usuario (se muestra tal cual).</summary>
public class UserMessageException(string message, Exception? inner = null) : InvalidOperationException(message, inner);
