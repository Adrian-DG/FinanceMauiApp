using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class LoanDetailPage : BasePage
{
    public LoanDetailPage(LoanDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
