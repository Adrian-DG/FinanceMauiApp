using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class LoanCalculatorPage : BasePage
{
    public LoanCalculatorPage(LoanCalculatorViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
