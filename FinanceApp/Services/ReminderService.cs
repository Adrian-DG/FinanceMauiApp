using FinanceApp.Models;
#if ANDROID || IOS
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
#endif

namespace FinanceApp.Services;

/// <summary>
/// Programa notificaciones locales para pagos e ingresos (Android / iOS).
/// En otras plataformas los recordatorios se ven en la pantalla de Inicio.
/// </summary>
public class ReminderService
{
    private const int MaxNotifications = 50; // iOS admite hasta 64 pendientes
    private readonly PlanningService _planning;
    private CancellationTokenSource? _debounce;

    public ReminderService(Database db, PlanningService planning)
    {
        _planning = planning;
        db.Changed += () => _ = RescheduleSoonAsync();
    }

    public static bool IsSupported =>
#if ANDROID || IOS
        true;
#else
        false;
#endif

    public static bool Enabled
    {
        get => Preferences.Default.Get("RemindersEnabled", true);
        set => Preferences.Default.Set("RemindersEnabled", value);
    }

    /// <summary>Hora del día (0-23) a la que se envían los recordatorios.</summary>
    public static int Hour
    {
        get => Preferences.Default.Get("ReminderHour", 9);
        set => Preferences.Default.Set("ReminderHour", Math.Clamp(value, 0, 23));
    }

    private async Task RescheduleSoonAsync()
    {
        _debounce?.Cancel();
        var cts = _debounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(1500, cts.Token);
            await RescheduleAsync();
        }
        catch (TaskCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Recordatorios: {ex}");
        }
    }

    /// <summary>Pide permiso para mostrar notificaciones. Devuelve true si están permitidas.</summary>
    public async Task<bool> RequestPermissionAsync()
    {
#if ANDROID || IOS
        var center = LocalNotificationCenter.Current;
        if (await center.AreNotificationsEnabled(new NotificationPermission()))
            return true;
        return await center.RequestNotificationPermission(new NotificationPermission());
#else
        await Task.CompletedTask;
        return false;
#endif
    }

    /// <summary>Recalcula y vuelve a programar todos los recordatorios.</summary>
    public async Task RescheduleAsync()
    {
#if ANDROID || IOS
        var center = LocalNotificationCenter.Current;
        center.CancelAll();
        if (!Enabled || !await center.AreNotificationsEnabled(new NotificationPermission()))
            return;

        var now = DateTime.Now;
        var items = await _planning.GetScheduledAsync(DateTime.Today, DateTime.Today.AddDays(60));

        var requests = items
            .Where(i => i.ReminderDaysBefore >= 0)
            .Select(i => (Item: i, When: i.Date.Date.AddDays(-i.ReminderDaysBefore).AddHours(Hour)))
            .Where(x => x.When > now)
            .OrderBy(x => x.When)
            .Take(MaxNotifications);

        var n = 0;
        foreach (var (item, when) in requests)
        {
            var days = (item.Date.Date - when.Date).Days;
            var whenText = days switch { 0 => "hoy", 1 => "mañana", _ => $"en {days} días ({Money.ShortDate(item.Date)})" };
            var verb = item.IsIncome ? "Ingreso esperado" : "Pago";
            await center.Show(new NotificationRequest
            {
                NotificationId = 1000 + n++,
                Title = $"{verb} {whenText}",
                Description = $"{item.Concept}: {Money.Format(Math.Abs(item.Amount), item.Currency)}",
                Schedule = new NotificationRequestSchedule { NotifyTime = when }
            });
        }
#else
        await Task.CompletedTask;
#endif
    }
}
