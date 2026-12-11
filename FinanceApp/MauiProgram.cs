using FinanceApp.Services;
using FinanceApp.ViewModels;
using FinanceApp.Views;
using Microsoft.Extensions.Logging;
#if ANDROID || IOS
using Plugin.LocalNotification;
#endif

namespace FinanceApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        CrashLog.Register();
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
#if ANDROID || IOS
            .UseLocalNotification()
#endif
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        // Servicios
        builder.Services.AddSingleton<Database>();
        builder.Services.AddSingleton<PlanningService>();
        builder.Services.AddSingleton<ReminderService>();
        builder.Services.AddSingleton<AppLockService>();
        builder.Services.AddSingleton<BiometricService>();
        builder.Services.AddTransient<LockViewModel>().AddTransient<LockPage>();

        // Pestañas
        builder.Services.AddTransient<DashboardViewModel>().AddTransient<DashboardPage>();
        builder.Services.AddTransient<MovementsViewModel>().AddTransient<MovementsPage>();
        builder.Services.AddTransient<AccountsViewModel>().AddTransient<AccountsPage>();
        builder.Services.AddTransient<CardsViewModel>().AddTransient<CardsPage>();
        builder.Services.AddTransient<MoreViewModel>().AddTransient<MorePage>();

        // Secciones del menú "Más"
        builder.Services.AddTransient<BanksViewModel>().AddTransient<BanksPage>();
        builder.Services.AddTransient<LoansViewModel>().AddTransient<LoansPage>();
        builder.Services.AddTransient<IncomesViewModel>().AddTransient<IncomesPage>();
        builder.Services.AddTransient<ExpensesViewModel>().AddTransient<ExpensesPage>();
        builder.Services.AddTransient<CategoriesViewModel>().AddTransient<CategoriesPage>();
        builder.Services.AddTransient<SettingsViewModel>().AddTransient<SettingsPage>();
        builder.Services.AddTransient<SubscriptionsViewModel>().AddTransient<SubscriptionsPage>();
        builder.Services.AddTransient<DebtsViewModel>().AddTransient<DebtsPage>();

        // Formularios y detalle
        builder.Services.AddTransient<BankEditViewModel>().AddTransient<BankEditPage>();
        builder.Services.AddTransient<AccountEditViewModel>().AddTransient<AccountEditPage>();
        builder.Services.AddTransient<CardEditViewModel>().AddTransient<CardEditPage>();
        builder.Services.AddTransient<CardDetailViewModel>().AddTransient<CardDetailPage>();
        builder.Services.AddTransient<TransactionEditViewModel>().AddTransient<TransactionEditPage>();
        builder.Services.AddTransient<LoanEditViewModel>().AddTransient<LoanEditPage>();
        builder.Services.AddTransient<LoanDetailViewModel>().AddTransient<LoanDetailPage>();
        builder.Services.AddTransient<IncomeEditViewModel>().AddTransient<IncomeEditPage>();
        builder.Services.AddTransient<ExpenseEditViewModel>().AddTransient<ExpenseEditPage>();
        builder.Services.AddTransient<CategoryEditViewModel>().AddTransient<CategoryEditPage>();
        builder.Services.AddTransient<MovementEditViewModel>().AddTransient<MovementEditPage>();
        builder.Services.AddTransient<SubscriptionEditViewModel>().AddTransient<SubscriptionEditPage>();
        builder.Services.AddTransient<DebtEditViewModel>().AddTransient<DebtEditPage>();
        builder.Services.AddTransient<LoanSimulatorViewModel>().AddTransient<LoanSimulatorPage>();
        builder.Services.AddTransient<LoanCalculatorViewModel>().AddTransient<LoanCalculatorPage>();
        builder.Services.AddTransient<LoanPrepaymentViewModel>().AddTransient<LoanPrepaymentPage>();
        builder.Services.AddTransient<SecurityViewModel>().AddTransient<SecurityPage>();
        builder.Services.AddTransient<BackupViewModel>().AddTransient<BackupPage>();
        builder.Services.AddSingleton<BackupService>();
        builder.Services.AddTransient<CardInstallmentEditViewModel>().AddTransient<CardInstallmentEditPage>();
        builder.Services.AddTransient<InvestmentsViewModel>().AddTransient<InvestmentsPage>();
        builder.Services.AddTransient<HealthViewModel>().AddTransient<HealthPage>();
        builder.Services.AddSingleton<FinancialHealthService>();
        builder.Services.AddTransient<InvestmentDetailViewModel>().AddTransient<InvestmentDetailPage>();
        builder.Services.AddTransient<InvestmentEditViewModel>().AddTransient<InvestmentEditPage>();
        builder.Services.AddTransient<InvestmentEntryEditViewModel>().AddTransient<InvestmentEntryEditPage>();
        builder.Services.AddSingleton<BudgetService>();
        builder.Services.AddTransient<BudgetsViewModel>().AddTransient<BudgetsPage>();
        builder.Services.AddTransient<BudgetEditViewModel>().AddTransient<BudgetEditPage>();
        builder.Services.AddTransient<GoalsViewModel>().AddTransient<GoalsPage>();
        builder.Services.AddTransient<GoalEditViewModel>().AddTransient<GoalEditPage>();
        builder.Services.AddSingleton<CashFlowService>();
        builder.Services.AddSingleton<DebtPlannerService>();
        builder.Services.AddTransient<CashFlowViewModel>().AddTransient<CashFlowPage>();
        builder.Services.AddSingleton<ExpenseSimulatorService>();
        builder.Services.AddTransient<ExpenseSimulatorViewModel>().AddTransient<ExpenseSimulatorPage>();
        builder.Services.AddTransient<DebtStrategyViewModel>().AddTransient<DebtStrategyPage>();
        builder.Services.AddSingleton<ReportService>();
        builder.Services.AddSingleton<NetWorthService>();
        builder.Services.AddTransient<ReportViewModel>().AddTransient<ReportPage>();
        builder.Services.AddTransient<NetWorthViewModel>().AddTransient<NetWorthPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
