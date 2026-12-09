using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class BudgetEditPage : BasePage
{
    public BudgetEditPage(BudgetEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
