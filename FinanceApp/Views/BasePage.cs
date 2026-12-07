using FinanceApp.ViewModels;

namespace FinanceApp.Views;

/// <summary>Página base: recarga el ViewModel cada vez que aparece.</summary>
public class BasePage : ContentPage
{
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ILoadable loadable)
            await loadable.LoadAsync();
    }
}
