using System.Globalization;
using FinanceApp.Services;

namespace FinanceApp;

public partial class App : Application
{
    private readonly ReminderService _reminders;
    private readonly PlanningService _planning;
    private readonly AppLockService _lock;
    private readonly IServiceProvider _services;
    private AppShell? _shell;
    private Window? _window;

    public App(ReminderService reminders, PlanningService planning, AppLockService appLock, IServiceProvider services)
    {
        InitializeComponent();
        _reminders = reminders;
        _planning = planning;
        _lock = appLock;
        _services = services;
        var culture = CultureInfo.GetCultureInfo("es-DO");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _shell = new AppShell();
        // Con la protección activa, la app arranca en la pantalla de bloqueo.
        _window = new Window(_lock.IsEnabled ? CreateLockPage() : _shell) { Title = "Mis Finanzas" };
        if (!_lock.IsEnabled) _lock.MarkUnlocked();
        return _window;
    }

    private Page CreateLockPage()
    {
        var page = _services.GetRequiredService<Views.LockPage>();
        if (page.BindingContext is ViewModels.LockViewModel vm)
            vm.Unlocked = ShowApp;
        return page;
    }

    /// <summary>Vuelve a la app (la misma instancia de Shell, conservando la navegación).</summary>
    private void ShowApp()
    {
        if (_window is not null && _shell is not null)
            _window.Page = _shell;
    }

    protected override async void OnStart()
    {
        base.OnStart();
        await AutoConfirmAsync();
        await SetUpRemindersAsync();
        await _services.GetRequiredService<BackupService>().AutoBackupIfDueAsync();
        await SnapshotNetWorthAsync();
    }

    /// <summary>Guarda la foto del patrimonio de los meses cerrados que falten (la del mes anterior, al cambiar de mes).</summary>
    private async Task SnapshotNetWorthAsync()
    {
        try
        {
            await _services.GetRequiredService<NetWorthService>().EnsureSnapshotsAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    protected override void OnSleep()
    {
        base.OnSleep();
        _lock.MarkSleep();
    }

    protected override async void OnResume()
    {
        base.OnResume();
        // Volver a pedir la clave si estuvo un rato en segundo plano.
        if (_lock.ShouldLockOnResume() && _window is not null)
            _window.Page = CreateLockPage();
        await AutoConfirmAsync();
        await SetUpRemindersAsync();
        await _services.GetRequiredService<BackupService>().AutoBackupIfDueAsync();
        await SnapshotNetWorthAsync();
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
