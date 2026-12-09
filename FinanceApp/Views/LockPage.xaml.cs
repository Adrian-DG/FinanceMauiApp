using FinanceApp.Services;
using FinanceApp.ViewModels;

namespace FinanceApp.Views;

/// <summary>Pantalla de bloqueo: se muestra en lugar de la app hasta que el usuario se autentica.</summary>
public partial class LockPage : ContentPage
{
    private readonly LockViewModel _vm;

    public LockPage(LockViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _vm.AppearAsync();
            if (!_vm.CanUseBiometric) PasswordEntry.Focus();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    // El botón "atrás" de Android no debe saltarse el bloqueo.
    protected override bool OnBackButtonPressed() => true;
}
