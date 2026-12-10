using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Compra en cuotas cargada a la línea de cuotas de una tarjeta.</summary>
public partial class CardInstallmentEditViewModel(Database db, PlanningService planning) : EditViewModelBase
{
    protected override string DeleteSubject => Named("la compra en cuotas", Description);

    private CardInstallment _item = new();
    private CreditCard? _card;
    private BusinessCalendar? _calendar;
    private int _cardId;

    public CategorySelector Categories { get; } = new();

    /// <summary>Monedas de la tarjeta (las dos solo si tiene doble saldo).</summary>
    public System.Collections.ObjectModel.ObservableCollection<PickerOption> Currencies { get; } = [];
    [ObservableProperty] public partial PickerOption? SelectedCurrency { get; set; }
    [ObservableProperty] public partial bool ShowCurrency { get; set; }
    [ObservableProperty] public partial string AmountLabel { get; set; } = "Monto total";

    private Currency CurrentCurrency => (Currency)(SelectedCurrency?.Value ?? (int)(_card?.MainCurrency ?? Currency.DOP));

    partial void OnSelectedCurrencyChanged(PickerOption? value)
    {
        AmountLabel = $"Monto total ({Money.Symbol(CurrentCurrency)})";
        UpdatePreview();
    }

    [ObservableProperty] public partial string CardName { get; set; } = string.Empty;
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string Amount { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTime PurchaseDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string Installments { get; set; } = "12";
    [ObservableProperty] public partial string AnnualRate { get; set; } = string.Empty;
    [ObservableProperty] public partial string BilledBefore { get; set; } = string.Empty;
    [ObservableProperty] public partial string Preview { get; set; } = string.Empty;
    [ObservableProperty] public partial string Warning { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasWarning { get; set; }

    partial void OnAmountChanged(string value) => UpdatePreview();
    partial void OnPurchaseDateChanged(DateTime value) => UpdatePreview();
    partial void OnInstallmentsChanged(string value) => UpdatePreview();
    partial void OnAnnualRateChanged(string value) => UpdatePreview();
    partial void OnBilledBeforeChanged(string value) => UpdatePreview();
    partial void OnWarningChanged(string value) => HasWarning = !string.IsNullOrEmpty(value);

    public override void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        base.ApplyQueryAttributes(query);
        _cardId = query.TryGetValue("cardId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
    }

    protected override async Task LoadItemAsync()
    {
        _item = IsExisting ? await db.GetAsync<CardInstallment>(Id) ?? new() : new() { CreditCardId = _cardId };
        _card = await db.GetAsync<CreditCard>(_item.CreditCardId);
        _calendar = await planning.GetCalendarAsync();
        Title = IsExisting ? "Editar compra en cuotas" : "Nueva compra en cuotas";
        CardName = _card?.ToString() ?? string.Empty;
        Description = _item.Description;
        Amount = _item.Amount > 0 ? Parse.Text(_item.Amount) : string.Empty;
        PurchaseDate = _item.PurchaseDate;
        Installments = _item.Installments.ToString();
        AnnualRate = _item.AnnualRate > 0 ? Parse.Text(_item.AnnualRate) : string.Empty;
        BilledBefore = IsExisting ? _item.BilledBefore.ToString() : string.Empty;
        await Categories.LoadAsync(db, CategoryKind.Expense, _item.CategoryId);
        Currencies.Clear();
        foreach (var o in Options.CardCurrencies(_card))
            Currencies.Add(o);
        ShowCurrency = Currencies.Count > 1;
        // Compra nueva: la moneda principal de la tarjeta; existente: la suya.
        var currency = IsExisting ? _item.Currency : _card?.MainCurrency ?? Currency.DOP;
        SelectedCurrency = Currencies.FirstOrDefault(o => o.Value == (int)currency) ?? Currencies.FirstOrDefault();
        OnSelectedCurrencyChanged(SelectedCurrency);
    }

    private CardInstallment Draft() => new()
    {
        Id = _item.Id,
        CreditCardId = _item.CreditCardId,
        Description = Description.Trim(),
        Amount = Parse.Decimal(Amount),
        Currency = CurrentCurrency,
        PurchaseDate = PurchaseDate.Date,
        Installments = Math.Clamp(Parse.Int(Installments, 1), 1, 120),
        AnnualRate = Math.Max(0, Parse.Decimal(AnnualRate)),
        CategoryId = Categories.SelectedId
    };

    /// <summary>Cuotas ya facturadas (incluidas en el saldo): vacío = las de los cortes ya pasados.</summary>
    private int ResolveBilledBefore(CardInstallment draft) =>
        string.IsNullOrWhiteSpace(BilledBefore) && _card is not null && _calendar is not null
            ? InstallmentCalculator.CutoffsPassed(draft, _card, _calendar)
            : Math.Clamp(Parse.Int(BilledBefore), 0, draft.Installments);

    private void UpdatePreview()
    {
        if (_card is null || _calendar is null) return;
        var draft = Draft();
        if (draft.Amount <= 0)
        {
            Preview = "Indique el monto para ver las cuotas.";
            Warning = string.Empty;
            return;
        }
        draft.BilledBefore = ResolveBilledBefore(draft);
        var st = InstallmentCalculator.Status(draft, _card, _calendar);
        var lines = new List<string>
        {
            $"Cuota: {Money.Format(st.Payment, draft.Currency)} × {st.Rows.Count}"
                + (st.TotalInterest > 0 ? $"  ·  intereses: {Money.Format(st.TotalInterest, draft.Currency)}" : "  ·  sin intereses"),
            $"Primera cuota en el corte del {Money.Date(st.Rows[0].Cutoff)}; última el {Money.Date(st.Rows[^1].Cutoff)}."
        };
        if (st.Billed > 0)
            lines.Add($"Ya facturadas: {st.Billed} · por facturar: {Money.Format(st.RemainingToPay, draft.Currency)}.");
        if (draft.BilledBefore > 0)
            lines.Add(draft.BilledBefore == 1
                ? "1 cuota se considera ya incluida en el saldo de la tarjeta y no se vuelve a cargar."
                : $"{draft.BilledBefore} cuotas se consideran ya incluidas en el saldo de la tarjeta y no se vuelven a cargar.");
        Preview = string.Join("\n", lines);
        _ = CheckLineAsync(draft, st);
    }

    private async Task CheckLineAsync(CardInstallment draft, InstallmentStatus st)
    {
        if (_card is null || _card.InstallmentLimit <= 0)
        {
            Warning = _card is { InstallmentLimit: <= 0 } ? "Esta tarjeta no tiene monto de línea de cuotas configurado (Editar tarjeta)." : string.Empty;
            return;
        }
        try
        {
            var ledger = await planning.GetCardLedgerAsync(_card, _calendar);
            // La línea de cuotas es en RD$: los dólares se convierten con la tasa configurada.
            var others = ledger.Plans.Where(p => p.Plan.Id != draft.Id).Sum(p => Money.ToDop(p.RemainingPrincipal, p.Currency));
            var available = _card.InstallmentLimit - others;
            Warning = Money.ToDop(st.RemainingPrincipal, draft.Currency) > available
                ? $"⚠ Supera el disponible de la línea ({Money.Format(available, Currency.DOP)})."
                : string.Empty;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    protected override string? Validate()
    {
        if (_card is null) return "Tarjeta no encontrada.";
        if (!_card.Supports(CurrentCurrency)) return Options.CurrencyNotSupported(_card);
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return Fail(nameof(Amount), "Indique un monto mayor que cero.");
        if (Parse.Int(Installments) is < 1 or > 120) return Fail(nameof(Installments), "El número de cuotas debe estar entre 1 y 120.");
        if (!string.IsNullOrWhiteSpace(AnnualRate) && (!Parse.TryDecimal(AnnualRate, out var r) || r < 0 || r > 200)) return Fail(nameof(AnnualRate), "La tasa no es válida.");
        if (!string.IsNullOrWhiteSpace(BilledBefore) && Parse.Int(BilledBefore, -1) < 0) return Fail(nameof(BilledBefore), "Las cuotas ya facturadas no son válidas.");
        return null;
    }

    protected override Task SaveItemAsync()
    {
        var draft = Draft();
        draft.BilledBefore = ResolveBilledBefore(draft);
        _item.Description = draft.Description;
        _item.Amount = draft.Amount;
        _item.Currency = draft.Currency;
        _item.PurchaseDate = draft.PurchaseDate;
        _item.Installments = draft.Installments;
        _item.AnnualRate = draft.AnnualRate;
        _item.BilledBefore = draft.BilledBefore;
        _item.CategoryId = draft.CategoryId;
        return db.SaveAsync(_item);
    }

    protected override async Task<bool> DeleteItemAsync()
    {
        await db.DeleteAsync(_item);
        return true;
    }
}
