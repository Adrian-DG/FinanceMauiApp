using FinanceApp.Services;
using FinanceApp.ViewModels;

namespace FinanceApp.Views;

/// <summary>Página base: recarga el ViewModel cada vez que aparece.</summary>
public class BasePage : ContentPage
{
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is not ILoadable loadable) return;
        try
        {
            await loadable.LoadAsync();
        }
        catch (Exception ex)
        {
            // async void: una excepción aquí cerraría la app.
            CrashLog.Write(ex);
            try { await DisplayAlertAsync("No se pudo cargar", Texts.ForUser(ex), "Aceptar"); } catch { }
        }
    }
}
