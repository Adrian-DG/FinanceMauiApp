using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class MovementEditPage : BasePage
{
    public MovementEditPage(MovementEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
