using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class ReportPage : BasePage
{
    public ReportPage(ReportViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
