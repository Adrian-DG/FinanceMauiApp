using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class BankEditPage : BasePage
{
    public BankEditPage(BankEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
