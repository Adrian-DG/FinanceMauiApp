using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class CardDetailPage : BasePage
{
    public CardDetailPage(CardDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
