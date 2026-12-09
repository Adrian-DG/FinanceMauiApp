using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class DebtStrategyPage : BasePage
{
    public DebtStrategyPage(DebtStrategyViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
