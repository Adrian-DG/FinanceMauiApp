using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class DashboardPage : BasePage
{
    public DashboardPage(DashboardViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
