using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class DebtEditPage : BasePage
{
    public DebtEditPage(DebtEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
