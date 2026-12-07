using System.Globalization;

namespace FinanceApp;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        var culture = CultureInfo.GetCultureInfo("es-DO");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new AppShell()) { Title = "Mis Finanzas" };
}
