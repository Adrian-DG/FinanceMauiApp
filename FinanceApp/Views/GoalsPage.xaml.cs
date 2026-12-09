using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class GoalsPage : BasePage
{
    public GoalsPage(GoalsViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
