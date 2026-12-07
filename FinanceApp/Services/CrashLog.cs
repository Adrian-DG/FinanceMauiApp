namespace FinanceApp.Services;

/// <summary>Registra excepciones no controladas en un archivo local (errores.log) para diagnóstico.</summary>
public static class CrashLog
{
    [ThreadStatic] private static bool _writing;
    private static string? _path;

    public static string? FilePath
    {
        get
        {
            if (_path is null)
            {
                try { _path = Path.Combine(FileSystem.AppDataDirectory, "errores.log"); }
                catch { return null; }
            }
            return _path;
        }
    }

    public static void Register()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Write(e.Exception);
    }

    public static void Write(Exception? ex)
    {
        if (ex is not null && FilePath is { } path) AppendTo(path, ex.ToString());
    }

    private static void AppendTo(string path, string text)
    {
        if (_writing) return; // evitar recursión si escribir el log también falla
        _writing = true;
        try
        {
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n\n");
        }
        catch
        {
            // Nunca fallar al registrar un error.
        }
        finally
        {
            _writing = false;
        }
    }
}
