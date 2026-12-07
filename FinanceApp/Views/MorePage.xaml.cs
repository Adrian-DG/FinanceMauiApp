using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class MorePage : BasePage
{
    public MorePage(MoreViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
