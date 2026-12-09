using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class InvestmentEditPage : BasePage
{
    public InvestmentEditPage(InvestmentEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
