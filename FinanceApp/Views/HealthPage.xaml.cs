using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class HealthPage : BasePage
{
    public HealthPage(HealthViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
