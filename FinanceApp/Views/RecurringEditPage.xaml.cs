using FinanceApp.ViewModels;

namespace FinanceApp.Views;

public partial class RecurringEditPage : BasePage
{
    public RecurringEditPage(RecurringFormViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}

public class IncomeEditPage(IncomeEditViewModel vm) : RecurringEditPage(vm);
public class ExpenseEditPage(ExpenseEditViewModel vm) : RecurringEditPage(vm);
public class SubscriptionEditPage(SubscriptionEditViewModel vm) : RecurringEditPage(vm);
