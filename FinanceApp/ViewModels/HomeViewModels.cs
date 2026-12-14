using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Inicio: disponible estimado para gastar, pendientes por confirmar y próximos pagos.</summary>
public partial class DashboardViewModel(PlanningService planning, Database db, BackupService backups, BudgetService budgets, CashFlowService cashFlow) : BaseViewModel
{
    private const int HorizonEndOfMonth = 0, Horizon15 = 1, Horizon30 = 2, HorizonNextMonth = 3, HorizonPayday = 4;

    public ObservableCollection<ChipOption> Horizons { get; } =
    [
        new(HorizonPayday, "Hasta mi próximo ingreso"),
        new(HorizonEndOfMonth, "Fin de mes"),
        new(Horizon15, "15 días"),
        new(Horizon30, "30 días"),
        new(HorizonNextMonth, "Fin del próximo mes")
    ];

    public ObservableCollection<ScheduledItem> Overdue { get; } = [];
    public ObservableCollection<ScheduledItem> Upcoming { get; } = [];
    // Seguimiento: una línea por módulo; el detalle está en su pantalla.
    [ObservableProperty] public partial bool HasBudgets { get; set; }
    [ObservableProperty] public partial string BudgetsSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial bool BudgetsNeedAttention { get; set; }
    [ObservableProperty] public partial bool HasGoals { get; set; }
    [ObservableProperty] public partial string GoalsSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial bool GoalsNeedAttention { get; set; }
    [ObservableProperty] public partial bool HasInvestmentNotices { get; set; }
    [ObservableProperty] public partial string InvestmentsSummary { get; set; } = string.Empty;
    [ObservableProperty] public partial bool InvestmentsNeedAttention { get; set; }
    [ObservableProperty] public partial bool HasTracking { get; set; }
    [ObservableProperty] public partial string CashAlertText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasCashAlert { get; set; }

    [ObservableProperty] public partial string AvailableText { get; set; } = "—";
    [ObservableProperty] public partial bool IsNegative { get; set; }
    [ObservableProperty] public partial string HorizonText { get; set; } = string.Empty;
    [ObservableProperty] public partial string DailyText { get; set; } = string.Empty;
    [ObservableProperty] public partial string BalanceText { get; set; } = string.Empty;
    [ObservableProperty] public partial string IncomesText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ExpensesText { get; set; } = string.Empty;
    [ObservableProperty] public partial string LoansText { get; set; } = string.Empty;
    [ObservableProperty] public partial string CardsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalSpendText { get; set; } = "—";
    [ObservableProperty] public partial string TotalSpendDetail { get; set; } = string.Empty;
    [ObservableProperty] public partial string CurrencyNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasCurrencyNote { get; set; }
    [ObservableProperty] public partial string OverdueTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasOverdue { get; set; }
    [ObservableProperty] public partial bool HasUpcoming { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    private int SelectedHorizon
    {
        get => Preferences.Default.Get("Horizon", HorizonPayday);
        set => Preferences.Default.Set("Horizon", value);
    }

    public override async Task LoadAsync()
    {
        await Refresh();
        await OfferRestoreAsync();
    }

    /// <summary>App recién instalada y vacía: ofrecer (una vez) restaurar un respaldo.</summary>
    private async Task OfferRestoreAsync()
    {
        try
        {
            if (!await backups.ShouldOfferRestoreAsync()) return;
            if (await ConfirmAsync("No hay datos registrados. Si reinstaló la app o cambió de teléfono, puede restaurar un respaldo. ¿Desea hacerlo ahora?", "¿Restaurar sus datos?"))
                await GoToAsync(Routes.Backup);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    [RelayCommand]
    private Task SelectHorizon(ChipOption? chip)
    {
        if (chip is null) return Task.CompletedTask;
        SelectedHorizon = chip.Value;
        return Refresh();
    }

    private async Task<DateTime> ResolveHorizonAsync()
    {
        var today = DateTime.Today;
        var endOfMonth = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1);
        switch (SelectedHorizon)
        {
            case Horizon15: return today.AddDays(15);
            case Horizon30: return today.AddDays(30);
            case HorizonNextMonth: return endOfMonth.AddMonths(1);
            case HorizonPayday:
                var next = (await planning.GetScheduledAsync(today.AddDays(1), today.AddDays(62)))
                    .FirstOrDefault(i => i.Kind == RecurringKind.Income);
                return next is null ? endOfMonth : next.Date.AddDays(-1);
            default: return endOfMonth;
        }
    }

    [RelayCommand]
    private async Task Refresh()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            foreach (var h in Horizons)
                h.IsSelected = h.Value == SelectedHorizon;

            // Registra los cargos automáticos vencidos antes de calcular (operación explícita, no oculta en la proyección).
            await planning.AutoConfirmDueAsync();
            var horizon = await ResolveHorizonAsync();
            var p = await planning.ProjectAsync(horizon);
            string F(decimal v) => Money.Format(v, Currency.DOP);
            decimal Both(Func<CurrencyProjection, decimal> f) => f(p.Dop) + Money.ToDop(f(p.Usd), Currency.USD);

            var available = p.AvailableDop;
            AvailableText = F(available);
            IsNegative = available < 0;
            var days = Math.Max(1, (horizon - DateTime.Today).Days + 1);
            HorizonText = $"Estimado hasta el {Money.Date(horizon)} ({days} día{(days == 1 ? "" : "s")})";
            DailyText = available switch
            {
                > 0 => $"≈ {F(available / days)} por día",
                < 0 => "Sus compromisos superan el dinero disponible",
                _ => "Sin dinero disponible en este período"
            };

            BalanceText = F(Both(x => x.Balance));
            IncomesText = "+" + F(Both(x => x.Incomes));
            ExpensesText = "−" + F(Both(x => x.Expenses));
            LoansText = "−" + F(Both(x => x.Loans));
            CardsText = "−" + F(Both(x => x.Cards));

            // Gasto total del período: gastos por pagar + préstamos y deudas + pagos de tarjetas.
            var totalSpend = Both(x => x.Expenses) + Both(x => x.Loans) + Both(x => x.Cards);
            TotalSpendText = F(totalSpend);
            TotalSpendDetail = totalSpend > 0
                ? $"≈ {F(totalSpend / days)} por día · gastos, préstamos y tarjetas"
                : "Sin gastos pendientes en este período";
            HasCurrencyNote = p.Usd.Balance != 0 || p.Usd.Incomes != 0 || p.Usd.Expenses != 0 || p.Usd.Cards != 0 || p.Usd.Loans != 0;
            CurrencyNote = $"Incluye dólares: {Money.Format(p.Usd.Available, Currency.USD)} disponibles, convertidos a {F(Money.UsdRate)} por US$1. "
                         + $"En pesos: {F(p.Dop.Available)}.";

            Overdue.Clear();
            foreach (var i in p.Items.Where(i => i.Date.Date <= DateTime.Today))
                Overdue.Add(i);
            Upcoming.Clear();
            foreach (var i in p.Items.Where(i => i.Date.Date > DateTime.Today).Take(10))
                Upcoming.Add(i);
            HasOverdue = Overdue.Count > 0;
            HasUpcoming = Upcoming.Count > 0;
            OverdueTitle = $"Por confirmar ({Overdue.Count})";
            IsEmpty = (await db.GetAllAsync<SavingsAccount>()).Count == 0;

            await LoadTrackingAsync();

            // Aviso: el saldo proyectado a 30 días baja de cero o del mínimo configurado.
            CashAlertText = string.Empty;
            if (!IsEmpty)
                foreach (var s in await cashFlow.ProjectAsync(30))
                {
                    if (s.FirstBelowZero is { } z)
                        CashAlertText = $"⚠ El {Money.Date(z.Date)} su saldo en {Money.Symbol(s.Currency)} quedaría en {Money.Format(z.Balance, s.Currency)}.";
                    else if (s.FirstBelowMinimum is { } m)
                        CashAlertText = $"El {Money.Date(m.Date)} su saldo en {Money.Symbol(s.Currency)} bajaría a {Money.Format(m.Balance, s.Currency)}, por debajo de su mínimo.";
                    if (CashAlertText.Length > 0) break;
                }
            HasCashAlert = CashAlertText.Length > 0;
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task Confirm(ScheduledItem? item)
    {
        if (item is null) return;
        if (!item.IsCardCharge && (item.Kind == RecurringKind.Card || (item.AccountId == 0 && item.MovementId == 0)))
        {
            await Open(item); // necesita elegir cuenta
            return;
        }
        if (item.IsVariable && item.MovementId == 0 && !await AskVariableAmountAsync(item))
            return;
        try
        {
            var error = await planning.ConfirmAsync(item);
            if (error is not null)
            {
                await AlertAsync(error);
                return;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ErrorAsync(ex);
            return;
        }
        await Refresh();
    }

    /// <summary>
    /// Pide el monto real de una ocurrencia de monto variable y lo deja en <paramref name="item"/>.
    /// Con 0 ofrece omitirla. Devuelve false si no hay que registrar nada.
    /// </summary>
    private async Task<bool> AskVariableAmountAsync(ScheduledItem item)
    {
        var income = item.Kind == RecurringKind.Income; // el estimado puede ser 0: no usar el signo
        var verb = income ? "recibió" : "pagó";
        while (true)
        {
            var text = await PromptAsync(item.Concept,
                $"¿Cuánto {verb}? Estimado: {Money.Format(Math.Abs(item.Amount), item.Currency)}.",
                Parse.Text(Math.Abs(item.Amount)));
            if (text is null) return false;
            if (!Parse.TryDecimal(text, out var amount) || amount < 0)
            {
                await AlertAsync("Indique un monto válido.");
                continue;
            }
            if (amount == 0)
            {
                if (await ConfirmAsync($"¿Omitir \"{item.Concept}\" del {Money.ShortDate(item.Date)}? No se registrará ningún movimiento."))
                {
                    try { await planning.SkipAsync(item); }
                    catch (Exception ex) { await ErrorAsync(ex); }
                    await Refresh();
                }
                return false;
            }
            item.Amount = income ? amount : -amount;
            return true;
        }
    }

    [RelayCommand]
    private async Task Skip(ScheduledItem? item)
    {
        if (item is null) return;
        var msg = item.IsManual
            ? $"¿Eliminar el movimiento pendiente \"{item.Concept}\"?"
            : $"¿Omitir \"{item.Concept}\" del {Money.ShortDate(item.Date)}? No se registrará ningún movimiento.";
        if (!await ConfirmAsync(msg)) return;
        try
        {
            await planning.SkipAsync(item);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ErrorAsync(ex);
            return;
        }
        await Refresh();
    }

    /// <summary>Registra hoy un ingreso que estaba programado para más adelante (queda como adelantado).</summary>
    [RelayCommand]
    private async Task ReceiveEarly(ScheduledItem? item)
    {
        if (item is null || !item.CanReceiveEarly) return;
        var amountText = item.IsVariable ? "" : $" ({Money.Format(Math.Abs(item.Amount), item.Currency)})";
        if (!await ConfirmAsync($"¿Registrar \"{item.Concept}\"{amountText} como recibido hoy?\n\n"
                                + $"Estaba programado para el {Money.ShortDate(item.OccurrenceDate)}; quedará marcado como adelantado.",
                "Recibir adelantado"))
            return;
        await Confirm(item);
    }

    /// <summary>Mueve un ingreso a una fecha posterior para confirmarlo cuando llegue (queda como atrasado).</summary>
    [RelayCommand]
    private async Task Postpone(ScheduledItem? item)
    {
        if (item is null || !item.CanPostpone) return;

        var today = DateTime.Today;
        var baseDate = item.Date.Date > today ? item.Date.Date : today;
        var options = new List<(string Label, DateTime? Date)>();
        foreach (var (days, text) in new[] { (1, "1 día"), (3, "3 días"), (7, "1 semana"), (14, "2 semanas") })
        {
            var d = baseDate.AddDays(days);
            options.Add(($"{text} · {Money.Date(d)}", d));
        }
        const string other = "Otra fecha…";
        var restore = $"Volver a la fecha programada ({Money.ShortDate(item.OccurrenceDate)})";
        options.Add((other, null));
        if (item.IsPostponed) options.Add((restore, item.OccurrenceDate.Date));

        var choice = await ChooseAsync($"¿Para cuándo espera \"{item.Concept}\"?", options.Select(o => o.Label).ToArray());
        if (choice is null || choice == "Cancelar") return;

        DateTime newDate;
        if (choice == other)
        {
            var text = await PromptAsync("Posponer", "Nueva fecha (dd/mm/aaaa):", Money.ShortDate(baseDate.AddDays(1)));
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!DateTime.TryParseExact(text.Trim(), ["d/M/yyyy", "dd/MM/yyyy", "d/M/yy"],
                    System.Globalization.CultureInfo.GetCultureInfo("es-DO"), System.Globalization.DateTimeStyles.None, out newDate))
            {
                await AlertAsync("La fecha no es válida. Use el formato dd/mm/aaaa.");
                return;
            }
            if (newDate.Date < today && newDate.Date != item.OccurrenceDate.Date)
            {
                await AlertAsync("La nueva fecha no puede ser anterior a hoy.");
                return;
            }
        }
        else
        {
            var picked = options.FirstOrDefault(o => o.Label == choice);
            if (picked.Date is not { } d) return;
            newDate = d;
        }

        try
        {
            await planning.PostponeAsync(item, newDate);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ErrorAsync(ex);
            return;
        }
        await Refresh();
    }

    [RelayCommand]
    private Task Open(ScheduledItem? item) => item is null
        ? Task.CompletedTask
        : GoToAsync(item.IsCardCharge && item.MovementId == 0 ? Routes.TransactionEdit : Routes.MovementEdit,
            new Dictionary<string, object> { ["item"] = item });

    /// <summary>Botón "+": el menú común de registro.</summary>
    [RelayCommand]
    private Task AddMovement() => QuickAddAsync();

    [RelayCommand]
    private Task AddAccount() => GoToAsync(Routes.AccountEdit);

    [RelayCommand]
    private Task OpenBudgets() => GoToAsync(Routes.Budgets);

    [RelayCommand]
    private Task OpenGoals() => GoToAsync(Routes.Goals);

    [RelayCommand]
    private Task OpenCashFlow() => GoToAsync(Routes.CashFlow);

    [RelayCommand]
    private Task OpenInvestments() => GoToAsync(Routes.Investments);

    /// <summary>Resumen de una línea para presupuestos, metas e inversiones (lo que requiere atención primero).</summary>
    private async Task LoadTrackingAsync()
    {
        var budgetList = await budgets.GetBudgetsAsync();
        var over = budgetList.Count(b => b.Level == BudgetLevel.Over);
        var near = budgetList.Count(b => b.Level == BudgetLevel.Warning);
        HasBudgets = budgetList.Count > 0;
        BudgetsNeedAttention = over + near > 0;
        BudgetsSummary = over > 0 ? $"{Texts.Count(over, "categoría", "categorías")} por encima del límite"
            : near > 0 ? $"{Texts.Count(near, "categoría", "categorías")} cerca del límite (80 %)"
            : $"{Texts.Count(budgetList.Count, "presupuesto", "presupuestos")} dentro del límite";

        var goals = (await budgets.GetGoalsAsync()).Where(g => !g.IsDone).ToList();
        var behind = goals.Count(g => g.IsBehind);
        HasGoals = goals.Count > 0;
        GoalsNeedAttention = behind > 0;
        GoalsSummary = behind > 0 ? $"{Texts.Count(behind, "meta atrasada", "metas atrasadas")} de {goals.Count}"
            : $"{Texts.Count(goals.Count, "meta en camino", "metas en camino")}";

        // Inversiones que vencen pronto o con el valor desactualizado (vencimientos primero).
        var notices = new List<InvestmentNotice>();
        foreach (var inv in (await db.GetAllAsync<Investment>()).Where(i => !i.IsClosed))
            notices.AddRange(InvestmentCalculator.Notices(inv,
                InvestmentCalculator.Summarize(inv, await db.GetInvestmentEntriesAsync(inv.Id)), DateTime.Today));
        var first = notices.OrderByDescending(n => n.IsMaturity).ThenByDescending(n => n.IsUrgent).FirstOrDefault();
        HasInvestmentNotices = first is not null;
        InvestmentsNeedAttention = notices.Any(n => n.IsUrgent);
        InvestmentsSummary = first is null ? string.Empty
            : notices.Count == 1 ? first.Text
            : $"{first.Text} (y {Texts.Count(notices.Count - 1, "aviso más", "avisos más")})";

        HasTracking = HasBudgets || HasGoals || HasInvestmentNotices;
    }
}

public record MenuEntry(string Icon, string Title, string Subtitle, string Route)
{
    /// <summary>Lo que lee el lector de pantalla (sin el emoji).</summary>
    public string SemanticText => $"{Title}. {Subtitle}";
}

/// <summary>Grupo del menú "Más".</summary>
public record MenuSection(string Title, IReadOnlyList<MenuEntry> Entries);

public partial class MoreViewModel : BaseViewModel
{
    public IReadOnlyList<MenuSection> Sections { get; } =
    [
        new("Planificar",
        [
            new("🩺", "Salud financiera", "Diagnóstico y recomendaciones", Routes.Health),
            new("🗓", "Reporte mensual", "Ingresos, gastos, ahorro e inversiones del mes", Routes.Report),
            new("📊", "Presupuestos", "Límite mensual por categoría", Routes.Budgets),
            new("🎯", "Metas de ahorro", "Viaje, emergencia, inicial de casa…", Routes.Goals),
            new("📉", "Flujo de caja", "Su saldo proyectado a 30, 60 y 90 días", Routes.CashFlow),
            new("🧪", "Simulador de gastos", "¿Me alcanza para un nuevo compromiso?", Routes.ExpenseSimulator)
        ]),
        new("Ingresos y gastos fijos",
        [
            new("💰", "Ingresos recurrentes", "Salario, cobros fijos", Routes.Incomes),
            new("🧾", "Gastos recurrentes", "Servicios, alquiler, colegio y suscripciones", Routes.Expenses),
            new("📺", "Suscripciones", "Netflix, Spotify, iCloud…", Routes.Subscriptions)
        ]),
        new("Lo que debo",
        [
            new("🏛", "Préstamos", "Cuotas y amortización", Routes.Loans),
            new("🤝", "Deudas", "Lo que debo y lo que me deben", Routes.Debts),
            new("🪜", "Plan para salir de deudas", "Avalancha o bola de nieve", Routes.DebtStrategy),
            new("🧮", "Simulador de préstamos", "¿Cuánto ahorro si abono a capital?", Routes.LoanSimulator),
            new("🏦", "Calculadora de préstamos", "Consumo, vehicular o hipotecario: cuota, seguros y conciliación", Routes.LoanCalculator)
        ]),
        new("Patrimonio",
        [
            new("📈", "Inversiones", "Fondos (AFI) y ahorro complementario", Routes.Investments),
            new("🏠", "Patrimonio neto", "Lo que tengo menos lo que debo, mes a mes", Routes.NetWorth)
        ]),
        new("Configuración",
        [
            new("🏷", "Categorías", "Categorías y subcategorías", Routes.Categories),
            new("🏦", "Bancos", "Instituciones bancarias", Routes.Banks),
            new("💾", "Respaldo de datos", "Guardar y restaurar su información", Routes.Backup),
            new("🔒", "Seguridad y acceso", "Usuario, clave y huella", Routes.Security),
            new("⚙", "Ajustes", "Recordatorios, tasa del dólar, feriados", Routes.Settings)
        ])
    ];

    public override Task LoadAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task Navigate(MenuEntry? entry) => entry is null ? Task.CompletedTask : GoToAsync(entry.Route);
}

public partial class SettingsViewModel(Database db, ReminderService reminders) : BaseViewModel
{
    public ObservableCollection<Holiday> Holidays { get; } = [];

    [ObservableProperty] public partial string UsdRate { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime NewHolidayDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string NewHolidayName { get; set; } = string.Empty;
    [ObservableProperty] public partial string Year { get; set; } = DateTime.Today.Year.ToString();
    [ObservableProperty] public partial bool ShowPast { get; set; }
    [ObservableProperty] public partial bool RemindersEnabled { get; set; }
    [ObservableProperty] public partial bool MonthlyReportEnabled { get; set; }
    [ObservableProperty] public partial TimeSpan ReminderTime { get; set; }

    public bool RemindersSupported => ReminderService.IsSupported;
    public bool RemindersNotSupported => !ReminderService.IsSupported;
    public string DatabasePath => Database.DatabasePath;

    partial void OnShowPastChanged(bool value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        try { await LoadAsync(); }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await ErrorAsync(ex);
        }
    }

    public override async Task LoadAsync()
    {
        Title = "Ajustes";
        UsdRate = Parse.Text(Money.UsdRate);
        RemindersEnabled = ReminderService.Enabled;
        MonthlyReportEnabled = ReminderService.MonthlyReportEnabled;
        ReminderTime = TimeSpan.FromHours(ReminderService.Hour);
        var from = ShowPast ? DateTime.MinValue : DateTime.Today;
        var list = (await db.GetAllAsync<Holiday>()).Where(h => h.Date >= from).OrderBy(h => h.Date);
        Holidays.Clear();
        foreach (var h in list)
            Holidays.Add(h);
    }

    [RelayCommand]
    private async Task SaveReminders()
    {
        ReminderService.Enabled = RemindersEnabled;
        ReminderService.MonthlyReportEnabled = MonthlyReportEnabled;
        ReminderService.Hour = ReminderTime.Hours;
        if (RemindersEnabled && !await reminders.RequestPermissionAsync())
        {
            await AlertAsync("Las notificaciones están desactivadas para la app. Actívelas en los ajustes del teléfono.");
            return;
        }
        await reminders.RescheduleAsync();
        Toast.Show(RemindersEnabled ? $"Recordatorios programados a las {ReminderService.Hour:00}:00" : "Recordatorios desactivados");
    }

    [RelayCommand]
    private async Task SaveRate()
    {
        if (!Parse.TryDecimal(UsdRate, out var r) || r <= 0)
        {
            await AlertAsync("Indique una tasa válida.");
            return;
        }
        Money.UsdRate = r;
        Toast.Show("Tasa guardada");
    }

    [RelayCommand]
    private async Task AddHoliday()
    {
        if (string.IsNullOrWhiteSpace(NewHolidayName))
        {
            await AlertAsync("Indique el nombre del feriado.");
            return;
        }
        await db.SaveAsync(new Holiday { Date = NewHolidayDate.Date, Name = NewHolidayName.Trim() });
        NewHolidayName = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteHoliday(Holiday? h)
    {
        if (h is null) return;
        if (!await ConfirmAsync($"¿Eliminar \"{h.Name}\" ({Money.ShortDate(h.Date)})?")) return;
        await db.DeleteAsync(h);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadDefaults()
    {
        var y = Parse.Int(Year);
        if (y is < 2000 or > 2100)
        {
            await AlertAsync("Indique un año válido.");
            return;
        }
        var added = await db.AddDefaultHolidaysAsync(y);
        Toast.Show($"Se {Texts.Word(added, "agregó", "agregaron")} {Texts.Count(added, "feriado", "feriados")} de {y}. Verifique las fechas con el calendario oficial.", 5000);
        await LoadAsync();
    }
}
