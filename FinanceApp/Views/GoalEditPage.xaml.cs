using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class GoalEditPage : BasePage
{
    public GoalEditPage(GoalEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
