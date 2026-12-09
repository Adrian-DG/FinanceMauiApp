using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class InvestmentDetailPage : BasePage
{
    public InvestmentDetailPage(InvestmentDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
