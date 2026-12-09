using System.Globalization;
using FinanceApp.Services;

namespace FinanceApp;

public partial class App : Application
{
    private readonly ReminderService _reminders;
    private readonly PlanningService _planning;

    public App(ReminderService reminders, PlanningService planning)
    {
        InitializeComponent();
        _reminders = reminders;
        _planning = planning;
        var culture = CultureInfo.GetCultureInfo("es-DO");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new AppShell()) { Title = "Mis Finanzas" };

    protected override async void OnStart()
    {
        base.OnStart();
        await AutoConfirmAsync();
        await SetUpRemindersAsync();
    }

    protected override async void OnResume()
    {
        base.OnResume();
        await AutoConfirmAsync();
        await SetUpRemindersAsync();
    }

    /// <summary>Registra los cargos/ingresos automáticos vencidos (antes de programar recordatorios).</summary>
    private async Task AutoConfirmAsync()
    {
        try
        {
            await _planning.AutoConfirmDueAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    /// <summary>Pide permiso (primera vez) y reprograma los recordatorios con los datos actuales.</summary>
    private async Task SetUpRemindersAsync()
    {
        if (!ReminderService.IsSupported || !ReminderService.Enabled) return;
        try
        {
            if (!Preferences.Default.Get("NotificationPermissionAsked", false))
            {
                Preferences.Default.Set("NotificationPermissionAsked", true);
                await _reminders.RequestPermissionAsync();
            }
            await _reminders.RescheduleAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Recordatorios: {ex}");
        }
    }
}
