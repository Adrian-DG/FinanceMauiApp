using FinanceApp.ViewModels;

namespace FinanceApp.Views;

/// <summary>Página de lista reutilizada por todos los módulos.</summary>
public partial class ListPage : BasePage
{
    public ListPage(ListViewModelBase vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}

public class BanksPage(BanksViewModel vm) : ListPage(vm);
public class AccountsPage(AccountsViewModel vm) : ListPage(vm);
public class CardsPage(CardsViewModel vm) : ListPage(vm);
public class LoansPage(LoansViewModel vm) : ListPage(vm);
public class IncomesPage(IncomesViewModel vm) : ListPage(vm);
public class ExpensesPage(ExpensesViewModel vm) : ListPage(vm);
public class CategoriesPage(CategoriesViewModel vm) : ListPage(vm);
public class SubscriptionsPage(SubscriptionsViewModel vm) : ListPage(vm);
public class DebtsPage(DebtsViewModel vm) : ListPage(vm);
public class InvestmentsPage(InvestmentsViewModel vm) : ListPage(vm);
