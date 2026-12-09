using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class LoanSimulatorPage : BasePage
{
    public LoanSimulatorPage(LoanSimulatorViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
