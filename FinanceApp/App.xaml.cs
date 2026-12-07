using System.Globalization;
using FinanceApp.Services;

namespace FinanceApp;

public partial class App : Application
{
    private readonly ReminderService _reminders;

    public App(ReminderService reminders)
    {
        InitializeComponent();
        _reminders = reminders;
        var culture = CultureInfo.GetCultureInfo("es-DO");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new AppShell()) { Title = "Mis Finanzas" };

    protected override async void OnStart()
    {
        base.OnStart();
        await SetUpRemindersAsync();
    }

    protected override async void OnResume()
    {
        base.OnResume();
        await SetUpRemindersAsync();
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
