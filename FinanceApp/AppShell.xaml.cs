using FinanceApp.Views;

namespace FinanceApp;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        // Formularios y detalle
        Routing.RegisterRoute(Routes.BankEdit, typeof(BankEditPage));
        Routing.RegisterRoute(Routes.AccountEdit, typeof(AccountEditPage));
        Routing.RegisterRoute(Routes.CardEdit, typeof(CardEditPage));
        Routing.RegisterRoute(Routes.CardDetail, typeof(CardDetailPage));
        Routing.RegisterRoute(Routes.TransactionEdit, typeof(TransactionEditPage));
        Routing.RegisterRoute(Routes.LoanEdit, typeof(LoanEditPage));
        Routing.RegisterRoute(Routes.LoanDetail, typeof(LoanDetailPage));
        Routing.RegisterRoute(Routes.IncomeEdit, typeof(IncomeEditPage));
        Routing.RegisterRoute(Routes.ExpenseEdit, typeof(ExpenseEditPage));
        Routing.RegisterRoute(Routes.CategoryEdit, typeof(CategoryEditPage));
        Routing.RegisterRoute(Routes.MovementEdit, typeof(MovementEditPage));
        Routing.RegisterRoute(Routes.AccountMovements, typeof(MovementsPage));
        Routing.RegisterRoute(Routes.SubscriptionEdit, typeof(SubscriptionEditPage));
        Routing.RegisterRoute(Routes.DebtEdit, typeof(DebtEditPage));

        // Secciones del menú "Más"
        Routing.RegisterRoute(Routes.Banks, typeof(BanksPage));
        Routing.RegisterRoute(Routes.Loans, typeof(LoansPage));
        Routing.RegisterRoute(Routes.Incomes, typeof(IncomesPage));
        Routing.RegisterRoute(Routes.Expenses, typeof(ExpensesPage));
        Routing.RegisterRoute(Routes.Categories, typeof(CategoriesPage));
        Routing.RegisterRoute(Routes.Settings, typeof(SettingsPage));
        Routing.RegisterRoute(Routes.Subscriptions, typeof(SubscriptionsPage));
        Routing.RegisterRoute(Routes.Debts, typeof(DebtsPage));
        Routing.RegisterRoute(Routes.LoanSimulator, typeof(LoanSimulatorPage));
        Routing.RegisterRoute(Routes.LoanCalculator, typeof(LoanCalculatorPage));
        Routing.RegisterRoute(Routes.LoanPrepayment, typeof(LoanPrepaymentPage));
        Routing.RegisterRoute(Routes.ExpenseSimulator, typeof(ExpenseSimulatorPage));
        Routing.RegisterRoute(Routes.Security, typeof(SecurityPage));
        Routing.RegisterRoute(Routes.Backup, typeof(BackupPage));
        Routing.RegisterRoute(Routes.CardInstallmentEdit, typeof(CardInstallmentEditPage));
        Routing.RegisterRoute(Routes.Investments, typeof(InvestmentsPage));
        Routing.RegisterRoute(Routes.Health, typeof(HealthPage));
        Routing.RegisterRoute(Routes.InvestmentDetail, typeof(InvestmentDetailPage));
        Routing.RegisterRoute(Routes.InvestmentEdit, typeof(InvestmentEditPage));
        Routing.RegisterRoute(Routes.InvestmentEntryEdit, typeof(InvestmentEntryEditPage));
        Routing.RegisterRoute(Routes.Budgets, typeof(BudgetsPage));
        Routing.RegisterRoute(Routes.BudgetEdit, typeof(BudgetEditPage));
        Routing.RegisterRoute(Routes.Goals, typeof(GoalsPage));
        Routing.RegisterRoute(Routes.GoalEdit, typeof(GoalEditPage));
        Routing.RegisterRoute(Routes.CashFlow, typeof(CashFlowPage));
        Routing.RegisterRoute(Routes.DebtStrategy, typeof(DebtStrategyPage));
        Routing.RegisterRoute(Routes.Report, typeof(ReportPage));
        Routing.RegisterRoute(Routes.NetWorth, typeof(NetWorthPage));
    }
}
