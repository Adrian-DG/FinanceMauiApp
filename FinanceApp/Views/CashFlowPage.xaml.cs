using System.ComponentModel;
using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class CashFlowPage : BasePage
{
    public CashFlowPage(CashFlowViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
        ChartView.Drawable = vm.Chart;
        vm.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CashFlowViewModel.ChartVersion))
            ChartView.Invalidate();
    }
}
