using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class BackupPage : BasePage
{
    public BackupPage(BackupViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
