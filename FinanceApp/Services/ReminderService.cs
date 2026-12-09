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
    private readonly BudgetService _budgets;
    private readonly Database _db;
    private CancellationTokenSource? _debounce;

    public ReminderService(Database db, PlanningService planning, BudgetService budgets)
    {
        _db = db;
        _planning = planning;
        _budgets = budgets;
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
                Description = $"{item.Concept}: {(item.IsVariable ? "aprox. " : "")}{Money.Format(Math.Abs(item.Amount), item.Currency)}",
                Schedule = new NotificationRequestSchedule { NotifyTime = when }
            });
        }

        // Inversiones: aviso antes del vencimiento y cuando toca actualizar el valor.
        foreach (var inv in (await _db.GetAllAsync<Investment>()).Where(i => !i.IsClosed))
        {
            var s = InvestmentCalculator.Summarize(inv, await _db.GetInvestmentEntriesAsync(inv.Id));
            if (inv.MaturityDate is { } m && inv.MaturityReminderDays >= 0)
            {
                var when = m.Date.AddDays(-inv.MaturityReminderDays).AddHours(Hour);
                var days = inv.MaturityReminderDays;
                if (when > now)
                    await center.Show(new NotificationRequest
                    {
                        NotificationId = 6000 + inv.Id,
                        Title = days switch { 0 => $"{inv.Name} vence hoy", 1 => $"{inv.Name} vence mañana", _ => $"{inv.Name} vence en {days} días" },
                        Description = $"Vencimiento: {Money.ShortDate(m)}. Decida si la renueva o la rescata.",
                        Schedule = new NotificationRequestSchedule { NotifyTime = when }
                    });
            }
            if (InvestmentCalculator.NextValuationDue(inv, s) is { } due && due.AddHours(Hour) > now)
                await center.Show(new NotificationRequest
                {
                    NotificationId = 7000 + inv.Id,
                    Title = $"Actualice el valor de {inv.Name}",
                    Description = "Registre el valor de su último estado de cuenta para ver la ganancia y la tasa real.",
                    Schedule = new NotificationRequestSchedule { NotifyTime = due.AddHours(Hour) }
                });
        }

        // Presupuestos que llegaron al 80 % o al 100 % (aviso inmediato, una vez por nivel y mes).
        foreach (var s in await _budgets.TakeNewAlertsAsync())
        {
            var over = s.Level == BudgetLevel.Over;
            await center.Show(new NotificationRequest
            {
                NotificationId = 5000 + s.Budget.Id,
                Title = over ? $"Presupuesto agotado: {s.CategoryName}" : $"Presupuesto al {s.Ratio * 100:0} %: {s.CategoryName}",
                Description = over
                    ? $"Gastó {Money.Format(s.Spent, s.Budget.Currency)} de {Money.Format(s.Limit, s.Budget.Currency)} este mes."
                    : $"Le quedan {Money.Format(s.Remaining, s.Budget.Currency)} de {Money.Format(s.Limit, s.Budget.Currency)} este mes."
            });
        }
#else
        await Task.CompletedTask;
#endif
    }
}
