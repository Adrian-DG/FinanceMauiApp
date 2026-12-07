using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class SettingsPage : BasePage
{
    public SettingsPage(SettingsViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
