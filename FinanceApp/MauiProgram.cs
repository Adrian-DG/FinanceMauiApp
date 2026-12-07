using FinanceApp.Services;
using FinanceApp.ViewModels;
using FinanceApp.Views;
using Microsoft.Extensions.Logging;

namespace FinanceApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        // Servicios
        builder.Services.AddSingleton<Database>();
        builder.Services.AddSingleton<PlanningService>();

        // Páginas principales (Shell) y sus ViewModels
        builder.Services.AddTransient<DashboardViewModel>().AddTransient<DashboardPage>();
        builder.Services.AddTransient<BanksViewModel>().AddTransient<BanksPage>();
        builder.Services.AddTransient<AccountsViewModel>().AddTransient<AccountsPage>();
        builder.Services.AddTransient<CardsViewModel>().AddTransient<CardsPage>();
        builder.Services.AddTransient<LoansViewModel>().AddTransient<LoansPage>();
        builder.Services.AddTransient<IncomesViewModel>().AddTransient<IncomesPage>();
        builder.Services.AddTransient<ExpensesViewModel>().AddTransient<ExpensesPage>();
        builder.Services.AddTransient<SettingsViewModel>().AddTransient<SettingsPage>();

        // Páginas de detalle / edición
        builder.Services.AddTransient<BankEditViewModel>().AddTransient<BankEditPage>();
        builder.Services.AddTransient<AccountEditViewModel>().AddTransient<AccountEditPage>();
        builder.Services.AddTransient<CardEditViewModel>().AddTransient<CardEditPage>();
        builder.Services.AddTransient<CardDetailViewModel>().AddTransient<CardDetailPage>();
        builder.Services.AddTransient<TransactionEditViewModel>().AddTransient<TransactionEditPage>();
        builder.Services.AddTransient<LoanEditViewModel>().AddTransient<LoanEditPage>();
        builder.Services.AddTransient<LoanDetailViewModel>().AddTransient<LoanDetailPage>();
        builder.Services.AddTransient<IncomeEditViewModel>().AddTransient<IncomeEditPage>();
        builder.Services.AddTransient<ExpenseEditViewModel>().AddTransient<ExpenseEditPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
