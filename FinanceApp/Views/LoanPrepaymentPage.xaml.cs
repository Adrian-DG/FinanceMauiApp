using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class LoanPrepaymentPage : BasePage
{
    public LoanPrepaymentPage(LoanPrepaymentViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
