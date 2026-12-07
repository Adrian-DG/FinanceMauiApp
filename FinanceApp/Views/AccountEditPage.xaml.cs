using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class AccountEditPage : BasePage
{
    public AccountEditPage(AccountEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
