using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class TransactionEditPage : BasePage
{
    public TransactionEditPage(TransactionEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
