using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class CategoryEditPage : BasePage
{
    public CategoryEditPage(CategoryEditViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
