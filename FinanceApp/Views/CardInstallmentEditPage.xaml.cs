using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class CardInstallmentEditPage : BasePage
{
    public CardInstallmentEditPage(CardInstallmentEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
