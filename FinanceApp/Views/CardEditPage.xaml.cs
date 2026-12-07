using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class CardEditPage : BasePage
{
    public CardEditPage(CardEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
