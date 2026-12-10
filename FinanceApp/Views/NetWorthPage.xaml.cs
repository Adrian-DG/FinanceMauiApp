using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class NetWorthPage : BasePage
{
    public NetWorthPage(NetWorthViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
        ChartView.Drawable = vm.Chart;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NetWorthViewModel.ChartVersion))
                ChartView.Invalidate();
        };
    }
}
