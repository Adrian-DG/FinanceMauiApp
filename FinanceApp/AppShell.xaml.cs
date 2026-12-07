using FinanceApp.Views;

namespace FinanceApp;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        Routing.RegisterRoute(Routes.BankEdit, typeof(BankEditPage));
        Routing.RegisterRoute(Routes.AccountEdit, typeof(AccountEditPage));
        Routing.RegisterRoute(Routes.CardEdit, typeof(CardEditPage));
        Routing.RegisterRoute(Routes.CardDetail, typeof(CardDetailPage));
        Routing.RegisterRoute(Routes.TransactionEdit, typeof(TransactionEditPage));
        Routing.RegisterRoute(Routes.LoanEdit, typeof(LoanEditPage));
        Routing.RegisterRoute(Routes.LoanDetail, typeof(LoanDetailPage));
        Routing.RegisterRoute(Routes.IncomeEdit, typeof(IncomeEditPage));
        Routing.RegisterRoute(Routes.ExpenseEdit, typeof(ExpenseEditPage));
    }
}
