using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class BudgetsPage : BasePage
{
    public BudgetsPage(BudgetsViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
