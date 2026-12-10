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
    /// <summary>Aviso el día 1 de cada mes para ver el reporte del mes anterior.</summary>
    public static bool MonthlyReportEnabled
    {
        get => Preferences.Default.Get("Reminder.MonthlyReport", true);
        set => Preferences.Default.Set("Reminder.MonthlyReport", value);
    }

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

    private readonly SemaphoreSlim _rescheduleLock = new(1, 1);

    /// <summary>
    /// Id estable de una notificación a partir de su clave (FNV-1a de 32 bits, positivo y ≥ 10 000).
    /// Así cada pago, ingreso o aviso conserva su id entre reprogramaciones y los rangos no se pisan.
    /// </summary>
    public static int StableId(string key)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var ch in key)
            {
                hash ^= ch;
                hash *= 16777619u;
            }
            return (int)(hash % 2_000_000_000u) + 10_000;
        }
    }

    /// <summary>
    /// Recalcula y vuelve a programar todos los recordatorios. Solo cancela los que aún no se
    /// mostraron: los avisos ya entregados siguen en la bandeja de notificaciones.
    /// </summary>
    public async Task RescheduleAsync()
    {
#if ANDROID || IOS
        await _rescheduleLock.WaitAsync();
        try
        {
            var center = LocalNotificationCenter.Current;
            var pending = await center.GetPendingNotificationList();
            if (pending.Count > 0)
                center.Cancel(pending.Select(r => r.NotificationId).ToArray());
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

            foreach (var (item, when) in requests)
            {
                var days = (item.Date.Date - when.Date).Days;
                var whenText = days switch { 0 => "hoy", 1 => "mañana", _ => $"en {days} días ({Money.ShortDate(item.Date)})" };
                var verb = item.IsIncome ? "Ingreso esperado" : "Pago";
                var key = item.MovementId != 0
                    ? $"mov:{item.MovementId}:{item.Currency}"
                    : $"occ:{(int)item.Kind}:{item.ItemId}:{item.OccurrenceDate:yyyyMMdd}:{item.Currency}";
                await center.Show(new NotificationRequest
                {
                    NotificationId = StableId(key),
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
                            NotificationId = StableId($"inv-maturity:{inv.Id}:{m:yyyyMMdd}"),
                            Title = days switch { 0 => $"{inv.Name} vence hoy", 1 => $"{inv.Name} vence mañana", _ => $"{inv.Name} vence en {days} días" },
                            Description = $"Vencimiento: {Money.ShortDate(m)}. Decida si la renueva o la rescata.",
                            Schedule = new NotificationRequestSchedule { NotifyTime = when }
                        });
                }
                if (InvestmentCalculator.NextValuationDue(inv, s) is { } due && due.AddHours(Hour) > now)
                    await center.Show(new NotificationRequest
                    {
                        NotificationId = StableId($"inv-valuation:{inv.Id}"),
                        Title = $"Actualice el valor de {inv.Name}",
                        Description = "Registre el valor de su último estado de cuenta para ver la ganancia y la tasa real.",
                        Schedule = new NotificationRequestSchedule { NotifyTime = due.AddHours(Hour) }
                    });
            }

            // Cierre de mes: el día 1 a la hora de los recordatorios, aviso del reporte del mes anterior.
            if (MonthlyReportEnabled)
            {
                var next = new DateTime(now.Year, now.Month, 1).AddMonths(1).AddHours(Hour);
                var closed = next.AddMonths(-1);
                await center.Show(new NotificationRequest
                {
                    NotificationId = 8000,
                    Title = $"Su resumen de {closed.ToString("MMMM", System.Globalization.CultureInfo.GetCultureInfo("es-DO"))} está listo",
                    Description = "Vea en qué se fue el dinero, cuánto ahorró y cómo van sus metas en Más › Reporte mensual.",
                    Schedule = new NotificationRequestSchedule { NotifyTime = next }
                });
            }

            // Presupuestos que llegaron al 80 % o al 100 % (aviso inmediato, una vez por nivel y mes).
            foreach (var s in await _budgets.TakeNewAlertsAsync())
            {
                var over = s.Level == BudgetLevel.Over;
                await center.Show(new NotificationRequest
                {
                    NotificationId = StableId($"budget:{s.Budget.Id}:{s.Month:yyyyMM}"),
                    Title = over ? $"Presupuesto agotado: {s.CategoryName}" : $"Presupuesto al {s.Ratio * 100:0} %: {s.CategoryName}",
                    Description = over
                        ? $"Gastó {Money.Format(s.Spent, s.Budget.Currency)} de {Money.Format(s.Limit, s.Budget.Currency)} este mes."
                        : $"Le quedan {Money.Format(s.Remaining, s.Budget.Currency)} de {Money.Format(s.Limit, s.Budget.Currency)} este mes."
                });
            }
        }
        finally
        {
            _rescheduleLock.Release();
        }
#else
        await Task.CompletedTask;
#endif
    }
}
