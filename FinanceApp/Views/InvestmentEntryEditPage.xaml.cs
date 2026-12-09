using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class InvestmentEntryEditPage : BasePage
{
    public InvestmentEntryEditPage(InvestmentEntryEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
