using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class LoanEditPage : BasePage
{
    public LoanEditPage(LoanEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
