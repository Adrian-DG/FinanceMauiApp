using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

internal static class InvestmentText
{
    public static string Signed(decimal amount, Currency c) =>
        (amount > 0 ? "+" : amount < 0 ? "−" : "") + Money.Format(Math.Abs(amount), c);

    public static string Percent(decimal? p) =>
        p is { } v ? (v > 0 ? "+" : v < 0 ? "−" : "") + Math.Abs(v * 100).ToString("0.##") + " %" : string.Empty;

    /// <summary>"≈ 8.5 % anual" a partir de una tasa en fracción (0.085).</summary>
    public static string Annual(decimal? rate) =>
        rate is { } r ? $"≈ {(r < 0 ? "−" : "")}{Math.Abs(r * 100):0.##} % anual" : string.Empty;

    /// <summary>Cambio de un valor actualizado: monto, %, días y tasa anual equivalente.</summary>
    public static string Change(ValuationPoint p, Currency c) =>
        Signed(p.Change, c) + (p.ChangePercent is { } ? $" ({Percent(p.ChangePercent)})" : "")
        + (p.Days > 0 ? $" en {p.Days} días" : "")
        + (p.AnnualRate is { } ? $" · {Annual(p.AnnualRate)}" : "");

    public static string Gain(InvestmentSummary s, Currency c) =>
        s.HasValuation || s.IsEstimated
            ? Signed(s.Gain, c) + (s.GainPercent is { } ? $" ({Percent(s.GainPercent)})" : "")
            : "Sin valor actualizado";
}

// ------------------------------------------------------------------ Lista

public class InvestmentsViewModel(Database db) : ListViewModelBase
{
    public override string EmptyText => "No hay inversiones. Registre sus fondos de inversión (AFI) o su ahorro complementario.";
    public override string AddText => "+ Nueva inversión";
    protected override string OpenRoute => Routes.InvestmentDetail;
    protected override string NewRoute => Routes.InvestmentEdit;

    protected override async Task<IEnumerable<ListRow>> GetRowsAsync()
    {
        Title = "Inversiones";
        var rows = new List<ListRow>();
        decimal dop = 0, usd = 0, gainDop = 0, gainUsd = 0;
        foreach (var inv in (await db.GetAllAsync<Investment>()).OrderBy(i => i.IsClosed).ThenBy(i => i.Name))
        {
            var s = InvestmentCalculator.Summarize(inv, await db.GetInvestmentEntriesAsync(inv.Id));
            if (!inv.IsClosed)
            {
                if (inv.Currency == Currency.USD) { usd += s.CurrentValue; gainUsd += s.Gain; }
                else { dop += s.CurrentValue; gainDop += s.Gain; }
            }
            var institution = string.IsNullOrWhiteSpace(inv.Institution) ? "" : $" · {inv.Institution}";
            var updated = s.LastValuationDate is { } d ? $"\nActualizado: {Money.ShortDate(d)}" : "\nSin valor actualizado";
            rows.Add(new ListRow
            {
                Id = inv.Id,
                Title = inv.Name,
                Subtitle = $"{Options.InvestmentDescription(inv)}{institution}{updated}",
                Right = Money.Format(s.CurrentValue, inv.Currency) + (s.IsEstimated ? "*" : ""),
                RightDetail = InvestmentText.Gain(s, inv.Currency),
                Badge = inv.IsClosed ? "Liquidada"
                    : InvestmentCalculator.Notices(inv, s, DateTime.Today) is { Count: > 0 } n
                        ? (n.Any(x => x.IsMaturity) ? (inv.MaturityDate < DateTime.Today ? "Vencida" : "Vence pronto") : "Actualizar valor")
                    : inv.HasAutoContribution ? "Aporte automático" : string.Empty,
                Tone = !(s.HasValuation || s.IsEstimated) ? Tone.Neutral : s.Gain >= 0 ? Tone.Positive : Tone.Negative
            });
        }
        Summary = rows.Count == 0 ? string.Empty
            : $"Total: {Money.Format(dop, Currency.DOP)} ({InvestmentText.Signed(gainDop, Currency.DOP)})"
              + (usd != 0 || gainUsd != 0 ? $"  ·  {Money.Format(usd, Currency.USD)} ({InvestmentText.Signed(gainUsd, Currency.USD)})" : "");
        return rows;
    }
}

// ------------------------------------------------------------------ Detalle

public class InvestmentEntryRow
{
    public required InvestmentEntry Entry { get; init; }
    public required Currency Currency { get; init; }
    public ValuationPoint? Point { get; init; }
    public bool HasAccount { get; init; }

    public int Id => Entry.Id;
    public string DateText => Money.ShortDate(Entry.Date);
    public string Title => Options.EntryTypeName(Entry.Type) + (HasAccount ? " · cuenta" : "");
    public string Detail => Entry.Type == InvestmentEntryType.Valuation && Point is { } p
        ? $"Cambio: {InvestmentText.Change(p, Currency)}"
        : Entry.Notes ?? string.Empty;
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
    public string AmountText => Entry.Type switch
    {
        InvestmentEntryType.Contribution => "+" + Money.Format(Entry.Amount, Currency),
        InvestmentEntryType.Withdrawal => "−" + Money.Format(Entry.Amount, Currency),
        InvestmentEntryType.Distribution => Money.Format(Entry.Amount, Currency) + " cobrado",
        _ => "= " + Money.Format(Entry.Amount, Currency)
    };
    public bool IsPositive => Entry.Type == InvestmentEntryType.Valuation && Point is { Change: > 0 };
    public bool IsNegative => Entry.Type == InvestmentEntryType.Valuation && Point is { Change: < 0 };
}

public partial class InvestmentDetailViewModel(Database db) : BaseViewModel, IQueryAttributable
{
    private int _id;

    public ObservableCollection<InvestmentEntryRow> Entries { get; } = [];

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string CurrentValue { get; set; } = string.Empty;
    [ObservableProperty] public partial string NetInvested { get; set; } = string.Empty;
    [ObservableProperty] public partial string GainText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool GainPositive { get; set; }
    [ObservableProperty] public partial bool GainNegative { get; set; }
    [ObservableProperty] public partial string Breakdown { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastChange { get; set; } = string.Empty;
    [ObservableProperty] public partial string AnnualReturnText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasAnnualReturn { get; set; }
    [ObservableProperty] public partial string AutoText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasAuto { get; set; }
    [ObservableProperty] public partial string NoticesText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasNotices { get; set; }
    /// <summary>Cambia cada vez que hay que redibujar el gráfico.</summary>
    [ObservableProperty] public partial int ChartVersion { get; set; }

    public Views.InvestmentChart Chart { get; } = new();

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _id = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;

    public override async Task LoadAsync()
    {
        var inv = await db.GetAsync<Investment>(_id);
        if (inv is null) return;
        var entries = await db.GetInvestmentEntriesAsync(inv.Id);
        var s = InvestmentCalculator.Summarize(inv, entries);
        var c = inv.Currency;

        Title = inv.Name;
        Name = inv.Name + (inv.IsClosed ? " (liquidada)" : "");
        var extra = new List<string> { Options.InvestmentDescription(inv), Money.Symbol(c) };
        if (!string.IsNullOrWhiteSpace(inv.Institution)) extra.Add(inv.Institution!);
        if (inv.AnnualRate > 0) extra.Add($"tasa {inv.AnnualRate:0.##} %");
        if (inv.MaturityDate is { } m) extra.Add($"vence {Money.ShortDate(m)}");
        Description = string.Join(" · ", extra);

        CurrentValue = Money.Format(s.CurrentValue, c) + (s.IsEstimated ? " (estimado)" : "");
        NetInvested = Money.Format(s.NetInvested, c);
        GainText = InvestmentText.Gain(s, c);
        GainPositive = (s.HasValuation || s.IsEstimated) && s.Gain > 0;
        GainNegative = (s.HasValuation || s.IsEstimated) && s.Gain < 0;
        var parts = new List<string> { $"Aportado {Money.Format(s.Contributed, c)}" };
        if (s.Withdrawn > 0) parts.Add($"retirado {Money.Format(s.Withdrawn, c)}");
        if (s.Distributions > 0) parts.Add($"rendimientos cobrados {Money.Format(s.Distributions, c)}");
        Breakdown = string.Join(" · ", parts);
        LastChange = s.LastChange is { } p
            ? $"Última actualización {Money.ShortDate(p.Date)}: {InvestmentText.Change(p, c)}"
            : "Registre el valor actual (según su estado de cuenta) para calcular la ganancia.";
        HasAnnualReturn = s.AnnualReturn is not null;
        AnnualReturnText = s.AnnualReturn is { } ar
            ? $"{(ar < 0 ? "−" : ar > 0 ? "+" : "")}{Math.Abs(ar * 100):0.##} %"
            : string.Empty;
        if (s.IsEstimated)
            LastChange += $"\n* Estimado con la tasa de {inv.AnnualRate:0.##} % desde el último valor conocido.";

        HasAuto = inv.HasAutoContribution;
        if (HasAuto)
        {
            var acc = await db.GetAsync<SavingsAccount>(inv.AutoAccountId);
            AutoText = $"Aporte automático: {Money.Format(inv.AutoAmount, c)} · {Options.FrequencyName(inv.AutoFrequency).ToLowerInvariant()} desde {acc?.Name ?? "?"}"
                + (inv.AutoConfirm ? " (se registra solo)" : " (se confirma en Inicio)");
        }

        var notices = InvestmentCalculator.Notices(inv, s, DateTime.Today);
        NoticesText = string.Join("\n", notices.Select(n => "⚠ " + n.Text));
        HasNotices = notices.Count > 0;
        Chart.Points = InvestmentCalculator.ChartSeries(entries, s, DateTime.Today);
        ChartVersion++;

        var points = s.Valuations.ToDictionary(v => v.EntryId);
        Entries.Clear();
        foreach (var e in InvestmentCalculator.Ordered(entries).AsEnumerable().Reverse())
            Entries.Add(new InvestmentEntryRow
            {
                Entry = e, Currency = c, Point = points.GetValueOrDefault(e.Id), HasAccount = e.MovementId != 0
            });
    }

    [RelayCommand]
    private Task Edit() => GoToAsync($"{Routes.InvestmentEdit}?id={_id}");

    [RelayCommand]
    private Task UpdateValue() => AddEntry(InvestmentEntryType.Valuation);

    [RelayCommand]
    private Task AddContribution() => AddEntry(InvestmentEntryType.Contribution);

    [RelayCommand]
    private Task AddWithdrawal() => AddEntry(InvestmentEntryType.Withdrawal);

    private Task AddEntry(InvestmentEntryType type) =>
        GoToAsync($"{Routes.InvestmentEntryEdit}?investmentId={_id}&type={(int)type}");

    [RelayCommand]
    private Task OpenEntry(InvestmentEntryRow? row) =>
        row is null ? Task.CompletedTask : GoToAsync($"{Routes.InvestmentEntryEdit}?investmentId={_id}&id={row.Id}");
}

// ------------------------------------------------------------------ Formulario de inversión

public partial class InvestmentEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => Named("la inversión", Name);

    private Investment _item = new();

    public IReadOnlyList<PickerOption> Kinds => Options.InvestmentKinds;
    public IReadOnlyList<PickerOption> Currencies => Options.Currencies;
    public IReadOnlyList<PickerOption> IncomeTypes => Options.FundIncomeTypes;
    public IReadOnlyList<PickerOption> Structures => Options.FundStructures;
    public IReadOnlyList<PickerOption> Frequencies => Options.Frequencies.Where(f => f.Value != (int)Frequency.Once).ToList();
    public IReadOnlyList<PickerOption> Reminders => Options.Reminders;
    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Institution { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedKind { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedIncomeType { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedStructure { get; set; }
    [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool HasMaturity { get; set; }
    [ObservableProperty] public partial DateTime MaturityDate { get; set; } = DateTime.Today.AddYears(1);
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsClosed { get; set; }
    [ObservableProperty] public partial bool IsFund { get; set; } = true;
    [ObservableProperty] public partial bool IsSavings { get; set; }
    [ObservableProperty] public partial string RateLabel { get; set; } = string.Empty;

    // Monto inicial (solo al crear)
    [ObservableProperty] public partial string InitialAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial string InitialValue { get; set; } = string.Empty;
    public bool IsNew => !IsExisting;

    // Aporte automático
    [ObservableProperty] public partial bool HasAuto { get; set; }
    [ObservableProperty] public partial string AutoAmount { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? AutoFrequency { get; set; }
    [ObservableProperty] public partial string AutoDay1 { get; set; } = "15";
    [ObservableProperty] public partial string AutoDay2 { get; set; } = "30";
    [ObservableProperty] public partial DateTime AutoStartDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial AccountChoice? AutoAccount { get; set; }
    [ObservableProperty] public partial bool AutoConfirm { get; set; } = true;
    [ObservableProperty] public partial PickerOption? SelectedReminder { get; set; }

    // Avisos
    public IReadOnlyList<PickerOption> MaturityReminders { get; } =
    [
        new(-1, "Sin aviso"), new(0, "El mismo día"), new(1, "1 día antes"), new(3, "3 días antes"),
        new(7, "1 semana antes"), new(15, "15 días antes"), new(30, "1 mes antes")
    ];
    public IReadOnlyList<PickerOption> ValuationReminders { get; } =
    [
        new(0, "Nunca"), new(15, "Cada 15 días"), new(30, "Cada mes"), new(60, "Cada 2 meses"), new(90, "Cada 3 meses")
    ];
    [ObservableProperty] public partial PickerOption? SelectedMaturityReminder { get; set; }
    [ObservableProperty] public partial PickerOption? SelectedValuationReminder { get; set; }
    [ObservableProperty] public partial bool ShowDay1 { get; set; } = true;
    [ObservableProperty] public partial bool ShowDay2 { get; set; }

    protected override string AfterDeleteRoute => "../..";

    partial void OnSelectedKindChanged(PickerOption? value)
    {
        var kind = (InvestmentKind)(value?.Value ?? 0);
        IsFund = kind == InvestmentKind.Fund;
        IsSavings = kind == InvestmentKind.ComplementarySavings;
        RateLabel = IsSavings ? "Tasa anual % (se usa para estimar el interés)" : "Tasa o rendimiento de referencia % (opcional)";
    }

    partial void OnSelectedStructureChanged(PickerOption? value)
    {
        if (value?.Value == (int)FundStructure.Closed && !IsExisting) HasMaturity = true;
    }

    partial void OnSelectedCurrencyChanged(PickerOption? value) => _ = LoadAccountsAsync();

    partial void OnAutoFrequencyChanged(PickerOption? value)
    {
        var f = (Frequency)(value?.Value ?? (int)Frequency.Monthly);
        ShowDay1 = f is Frequency.Monthly or Frequency.SemiMonthly;
        ShowDay2 = f == Frequency.SemiMonthly;
    }

    /// <summary>Solo cuentas en la moneda de la inversión (el aporte se debita sin conversión).</summary>
    private async Task LoadAccountsAsync()
    {
        var cur = (Currency)(SelectedCurrency?.Value ?? 0);
        var keep = AutoAccount?.Id ?? _item.AutoAccountId;
        Accounts.Clear();
        foreach (var a in (await AccountChoice.LoadAsync(db)).Where(a => a.Currency == cur))
            Accounts.Add(a);
        AutoAccount = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault();
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<Investment>(Id) ?? new() : new();
        Title = IsExisting ? "Editar inversión" : "Nueva inversión";
        Name = _item.Name;
        Institution = _item.Institution ?? string.Empty;
        SelectedKind = Options.Find(Kinds, (int)_item.Kind);
        SelectedIncomeType = Options.Find(IncomeTypes, (int)_item.IncomeType);
        SelectedStructure = Options.Find(Structures, (int)_item.Structure);
        StartDate = _item.StartDate;
        HasMaturity = _item.MaturityDate.HasValue;
        MaturityDate = _item.MaturityDate ?? DateTime.Today.AddYears(1);
        AnnualRate = _item.AnnualRate > 0 ? Parse.Text(_item.AnnualRate) : string.Empty;
        Notes = _item.Notes ?? string.Empty;
        IsClosed = _item.IsClosed;
        InitialAmount = InitialValue = string.Empty;
        HasAuto = _item.AutoAmount > 0;
        AutoAmount = _item.AutoAmount > 0 ? Parse.Text(_item.AutoAmount) : string.Empty;
        AutoFrequency = Options.Find(Frequencies, (int)_item.AutoFrequency);
        AutoDay1 = _item.AutoDay1.ToString();
        AutoDay2 = _item.AutoDay2.ToString();
        AutoStartDate = _item.AutoStartDate ?? DateTime.Today;
        AutoConfirm = _item.AutoConfirm;
        SelectedReminder = Options.Find(Reminders, _item.ReminderDaysBefore);
        SelectedMaturityReminder = MaturityReminders.FirstOrDefault(o => o.Value == _item.MaturityReminderDays) ?? MaturityReminders[4];
        SelectedValuationReminder = ValuationReminders.FirstOrDefault(o => o.Value == _item.ValuationReminderDays) ?? ValuationReminders[2];
        OnPropertyChanged(nameof(IsNew));
        SelectedCurrency = Options.Find(Currencies, (int)_item.Currency);
        await LoadAccountsAsync();
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return Fail(nameof(Name), "Indique el nombre (ej. Fondo Plazo 90 días).");
        if (!string.IsNullOrWhiteSpace(AnnualRate) && (!Parse.TryDecimal(AnnualRate, out var r) || r < 0 || r > 100)) return Fail(nameof(AnnualRate), "La tasa no es válida.");
        if (IsNew && !string.IsNullOrWhiteSpace(InitialAmount) && (!Parse.TryDecimal(InitialAmount, out var ia) || ia < 0)) return Fail(nameof(InitialAmount), "El monto invertido no es válido.");
        if (IsNew && !string.IsNullOrWhiteSpace(InitialValue) && (!Parse.TryDecimal(InitialValue, out var iv) || iv < 0)) return Fail(nameof(InitialValue), "El valor actual no es válido.");
        if (HasAuto)
        {
            if (!Parse.TryDecimal(AutoAmount, out var a) || a <= 0) return Fail(nameof(AutoAmount), "Indique el monto del aporte automático.");
            if (AutoAccount?.Account is null) return Fail(nameof(AutoAccount), $"Seleccione la cuenta en {Money.Symbol((Currency)(SelectedCurrency?.Value ?? 0))} de la que se debita el aporte.");
            if (ShowDay1 && Parse.Int(AutoDay1) is < 1 or > 31) return Fail(nameof(AutoDay1), "El día del aporte debe estar entre 1 y 31.");
            if (ShowDay2 && Parse.Int(AutoDay2) is < 1 or > 31) return Fail(nameof(AutoDay2), "El segundo día debe estar entre 1 y 31.");
        }
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var isNew = !IsExisting;
        _item.Name = Name.Trim();
        _item.Institution = Institution.Trim();
        _item.Kind = (InvestmentKind)(SelectedKind?.Value ?? 0);
        _item.Currency = (Currency)(SelectedCurrency?.Value ?? 0);
        _item.IncomeType = (FundIncomeType)(SelectedIncomeType?.Value ?? 0);
        _item.Structure = (FundStructure)(SelectedStructure?.Value ?? 0);
        _item.StartDate = StartDate.Date;
        _item.MaturityDate = HasMaturity ? MaturityDate.Date : null;
        _item.AnnualRate = Math.Max(0, Parse.Decimal(AnnualRate));
        _item.Notes = Notes.Trim();
        _item.IsClosed = IsClosed;
        _item.AutoAmount = HasAuto ? Parse.Decimal(AutoAmount) : 0;
        _item.AutoFrequency = (Frequency)(AutoFrequency?.Value ?? (int)Frequency.Monthly);
        _item.AutoDay1 = Math.Clamp(Parse.Int(AutoDay1, 15), 1, 31);
        _item.AutoDay2 = Math.Clamp(Parse.Int(AutoDay2, 30), 1, 31);
        _item.AutoStartDate = HasAuto ? AutoStartDate.Date : null;
        _item.AutoAccountId = HasAuto ? AutoAccount?.Id ?? 0 : 0;
        _item.AutoConfirm = AutoConfirm;
        _item.ReminderDaysBefore = SelectedReminder?.Value ?? -1;
        _item.MaturityReminderDays = SelectedMaturityReminder?.Value ?? 7;
        _item.ValuationReminderDays = SelectedValuationReminder?.Value ?? 30;
        await db.SaveAsync(_item);
        if (!isNew) return;

        // Lo ya invertido al registrarla (no sale de ninguna cuenta: ya se había movido).
        if (Parse.TryDecimal(InitialAmount, out var amount) && amount > 0)
            await db.SaveAsync(new InvestmentEntry
            {
                InvestmentId = _item.Id, Date = _item.StartDate, Type = InvestmentEntryType.Contribution,
                Amount = amount, Notes = "Monto invertido al registrarla"
            });
        if (Parse.TryDecimal(InitialValue, out var value) && value > 0)
            await db.SaveAsync(new InvestmentEntry
            {
                InvestmentId = _item.Id, Date = DateTime.Today < _item.StartDate ? _item.StartDate : DateTime.Today,
                Type = InvestmentEntryType.Valuation, Amount = value, Notes = "Valor al registrarla"
            });
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteInvestmentAsync(_item);
        return true;
    }
}

// ------------------------------------------------------------------ Aporte / retiro / valor

public partial class InvestmentEntryEditViewModel(Database db) : EditViewModelBase
{
    protected override string DeleteSubject => "este movimiento de la inversión";

    private InvestmentEntry _item = new();
    private Investment? _investment;
    private List<InvestmentEntry> _others = [];
    private int _investmentId;
    private InvestmentEntryType? _initType;

    public IReadOnlyList<PickerOption> Types => Options.InvestmentEntryTypes;
    public ObservableCollection<AccountChoice> Accounts { get; } = [];

    [ObservableProperty] public partial string InvestmentName { get; set; } = string.Empty;
    [ObservableProperty] public partial PickerOption? SelectedType { get; set; }
    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial AccountChoice? SelectedAccount { get; set; }
    [ObservableProperty] public partial string CurrencySymbol { get; set; } = "RD$";
    [ObservableProperty] public partial string AmountLabel { get; set; } = "Monto";
    [ObservableProperty] public partial string AccountLabel { get; set; } = "Cuenta";
    [ObservableProperty] public partial bool ShowAccount { get; set; }
    [ObservableProperty] public partial string Hint { get; set; } = string.Empty;
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPreview { get; set; }

    private InvestmentEntryType EntryType => (InvestmentEntryType)(SelectedType?.Value ?? 0);

    partial void OnSelectedTypeChanged(PickerOption? value) => UpdateForm();
    partial void OnAmountChanged(string value) => UpdatePreview();
    partial void OnDateChanged(DateTime value) => UpdatePreview();
    partial void OnPreviewChanged(string value) => HasPreview = !string.IsNullOrEmpty(value);

    public override void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        base.ApplyQueryAttributes(query);
        _investmentId = query.TryGetValue("investmentId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
        _initType = query.TryGetValue("type", out var t) && int.TryParse(t?.ToString(), out var ti) ? (InvestmentEntryType)ti : null;
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<InvestmentEntry>(Id) ?? new() : new() { InvestmentId = _investmentId, Type = _initType ?? InvestmentEntryType.Valuation };
        _investment = await db.GetAsync<Investment>(_item.InvestmentId);
        _others = (await db.GetInvestmentEntriesAsync(_item.InvestmentId)).Where(e => e.Id != _item.Id).ToList();
        var cur = _investment?.Currency ?? Currency.DOP;
        InvestmentName = _investment is null ? string.Empty : $"{_investment.Name} · {Money.Symbol(cur)}";
        CurrencySymbol = Money.Symbol(cur);
        Title = IsExisting ? "Editar movimiento de la inversión" : _item.Type switch
        {
            InvestmentEntryType.Valuation => "Actualizar valor",
            InvestmentEntryType.Contribution => "Nuevo aporte",
            InvestmentEntryType.Withdrawal => "Nuevo retiro",
            _ => "Nuevo rendimiento pagado"
        };

        // Cuentas en la moneda de la inversión; "sin cuenta" para dinero que no pasa por mis cuentas.
        Accounts.Clear();
        Accounts.Add(new AccountChoice(null, "(Sin cuenta: no afecta mis cuentas)"));
        foreach (var a in (await AccountChoice.LoadAsync(db)).Where(a => a.Currency == cur))
            Accounts.Add(a);
        var movement = _item.MovementId != 0 ? await db.GetAsync<AccountMovement>(_item.MovementId) : null;
        var accountId = movement?.AccountId ?? (IsExisting ? 0 : _investment?.AutoAccountId ?? 0);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == accountId && a.Id != 0)
                          ?? (IsExisting ? Accounts[0] : Accounts.Skip(1).FirstOrDefault() ?? Accounts[0]);

        Date = _item.Date;
        Amount = _item.Amount > 0 ? Parse.Text(_item.Amount) : string.Empty;
        Notes = _item.Notes ?? string.Empty;
        SelectedType = Options.Find(Types, (int)_item.Type);
        UpdateForm();
    }

    private void UpdateForm()
    {
        var type = EntryType;
        ShowAccount = type != InvestmentEntryType.Valuation;
        AmountLabel = type == InvestmentEntryType.Valuation ? "Valor total actual" : "Monto";
        AccountLabel = type == InvestmentEntryType.Contribution ? "Cuenta de donde sale el dinero" : "Cuenta donde entra el dinero";
        Hint = type switch
        {
            InvestmentEntryType.Valuation => "Escriba el valor total que muestra su estado de cuenta o la app de la AFI. Se compara con el valor anterior para calcular la ganancia.",
            InvestmentEntryType.Contribution => "Dinero que pone en la inversión. Si sale de una de sus cuentas, se descuenta de su saldo.",
            InvestmentEntryType.Withdrawal => "Dinero que saca de la inversión (rescate). Si entra a una de sus cuentas, se suma a su saldo.",
            _ => "Rendimiento que la inversión le paga (dividendo o interés) sin reducir el valor del fondo. Se registra como ingreso en la cuenta."
        };
        UpdatePreview();
    }

    /// <summary>Al actualizar el valor: cuánto cambió respecto al valor anterior.</summary>
    private void UpdatePreview()
    {
        if (_investment is null || EntryType != InvestmentEntryType.Valuation || !Parse.TryDecimal(Amount, out var value) || value <= 0)
        {
            Preview = string.Empty;
            return;
        }
        var draft = new InvestmentEntry { Id = int.MaxValue, Date = Date.Date, Type = InvestmentEntryType.Valuation, Amount = value };
        var s = InvestmentCalculator.Summarize(_investment, _others.Where(e => e.Date.Date <= Date.Date).Append(draft), Date.Date);
        var p = s.Valuations.FirstOrDefault(v => v.EntryId == draft.Id);
        if (p is null) { Preview = string.Empty; return; }
        var cur = _investment.Currency;
        Preview = (s.Valuations.Count > 1 ? "Respecto al valor anterior: " : "Respecto a lo aportado: ")
            + InvestmentText.Change(p, cur)
            + $"\nGanancia total: {InvestmentText.Signed(s.Gain, cur)}" + (s.GainPercent is { } ? $" ({InvestmentText.Percent(s.GainPercent)})" : "")
            + (s.AnnualReturn is { } ar ? $"\nRendimiento anual de la inversión: {InvestmentText.Annual(ar)}" : "")
            + (_investment.AnnualRate > 0 && p.AnnualRate is { } pr
                ? $"\nTasa de referencia: {_investment.AnnualRate:0.##} % ({(pr * 100 >= _investment.AnnualRate ? "por encima" : "por debajo")})"
                : "");
    }

    protected override string? Validate()
    {
        if (_investment is null) return "Inversión no encontrada.";
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
        return null;
    }

    protected override async Task SaveItemAsync()
    {
        var type = EntryType;
        var amount = Parse.Decimal(Amount);
        var account = ShowAccount ? SelectedAccount?.Account : null;
        var notes = Notes.Trim();

        if (account is not null)
        {
            // El movimiento de cuenta manda: al guardarlo se crea/actualiza este registro.
            var m = _item.MovementId != 0 ? await db.GetAsync<AccountMovement>(_item.MovementId) ?? new() : new();
            m.Type = type switch
            {
                InvestmentEntryType.Contribution => MovementType.InvestmentContribution,
                InvestmentEntryType.Withdrawal => MovementType.InvestmentWithdrawal,
                _ => MovementType.Income
            };
            m.AccountId = account.Id;
            m.Amount = amount;
            m.Date = Date.Date;
            m.IsConfirmed = true;
            m.InvestmentId = _investment!.Id;
            m.InvestmentEntryId = _item.Id;
            m.Description = notes.Length > 0 ? notes : $"{Options.EntryTypeName(type)} · {_investment.Name}";
            await db.SaveMovementAsync(m, account.Currency);
            return;
        }

        if (_item.MovementId != 0 && await db.GetAsync<AccountMovement>(_item.MovementId) is { } old)
        {
            old.InvestmentEntryId = 0; // conservar este registro al quitar el movimiento de cuenta
            await db.DeleteMovementAsync(old);
        }
        _item.MovementId = 0;
        _item.Type = type;
        _item.Amount = amount;
        _item.Date = Date.Date;
        _item.Notes = notes;
        await db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        if (_item.MovementId != 0 && await db.GetAsync<AccountMovement>(_item.MovementId) is { } m)
        {
            m.InvestmentEntryId = _item.Id;
            await db.DeleteMovementAsync(m); // también revierte el movimiento en la cuenta
        }
        else
        {
            await db.DeleteAsync(_item);
        }
        return true;
    }
}
