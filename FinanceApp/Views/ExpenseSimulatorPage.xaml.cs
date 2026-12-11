using System.ComponentModel;
using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class ExpenseSimulatorPage : BasePage
{
    public ExpenseSimulatorPage(ExpenseSimulatorViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
        ChartView.Drawable = vm.Chart;
        vm.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExpenseSimulatorViewModel.ChartVersion))
            ChartView.Invalidate();
    }
}
