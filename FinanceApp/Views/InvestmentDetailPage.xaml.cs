using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class InvestmentDetailPage : BasePage
{
    public InvestmentDetailPage(InvestmentDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
        ChartView.Drawable = vm.Chart;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InvestmentDetailViewModel.ChartVersion))
                ChartView.Invalidate();
        };
    }
}
