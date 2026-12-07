using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class MovementsPage : BasePage
{
    public MovementsPage(MovementsViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
