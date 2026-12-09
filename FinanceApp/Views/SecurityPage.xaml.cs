using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class SecurityPage : BasePage
{
    public SecurityPage(SecurityViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
