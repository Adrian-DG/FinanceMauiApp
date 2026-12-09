using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Compra en cuotas cargada a la línea de cuotas de una tarjeta.</summary>
public partial class CardInstallmentEditViewModel(Database db, PlanningService planning) : EditViewModelBase
{
    private CardInstallment _item = new();
    private CreditCard? _card;
    private BusinessCalendar? _calendar;
    private int _cardId;

    public CategorySelector Categories { get; } = new();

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
        Title = IsExisting ? "Compra en cuotas" : "Nueva compra en cuotas";
        CardName = _card?.ToString() ?? string.Empty;
        Description = _item.Description;
        Amount = _item.Amount > 0 ? Parse.Text(_item.Amount) : string.Empty;
        PurchaseDate = _item.PurchaseDate;
        Installments = _item.Installments.ToString();
        AnnualRate = _item.AnnualRate > 0 ? Parse.Text(_item.AnnualRate) : string.Empty;
        BilledBefore = IsExisting ? _item.BilledBefore.ToString() : string.Empty;
        await Categories.LoadAsync(db, CategoryKind.Expense, _item.CategoryId);
        UpdatePreview();
    }

    private CardInstallment Draft() => new()
    {
        Id = _item.Id,
        CreditCardId = _item.CreditCardId,
        Description = Description.Trim(),
        Amount = Parse.Decimal(Amount),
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
            $"Cuota: {Money.Format(st.Payment, Currency.DOP)} × {st.Rows.Count}"
                + (st.TotalInterest > 0 ? $"  ·  intereses: {Money.Format(st.TotalInterest, Currency.DOP)}" : "  ·  sin intereses"),
            $"Primera cuota en el corte del {Money.Date(st.Rows[0].Cutoff)}; última el {Money.Date(st.Rows[^1].Cutoff)}."
        };
        if (st.Billed > 0)
            lines.Add($"Ya facturadas: {st.Billed} · por facturar: {Money.Format(st.RemainingToPay, Currency.DOP)}.");
        if (draft.BilledBefore > 0)
            lines.Add($"{draft.BilledBefore} cuota(s) se consideran ya incluidas en el saldo de la tarjeta y no se vuelven a cargar.");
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
            var others = ledger.Plans.Where(p => p.Plan.Id != draft.Id).Sum(p => p.RemainingPrincipal);
            var available = _card.InstallmentLimit - others;
            Warning = st.RemainingPrincipal > available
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
        if (!Parse.TryDecimal(Amount, out var a) || a <= 0) return "Indique un monto mayor que cero.";
        if (Parse.Int(Installments) is < 1 or > 120) return "El número de cuotas debe estar entre 1 y 120.";
        if (!string.IsNullOrWhiteSpace(AnnualRate) && (!Parse.TryDecimal(AnnualRate, out var r) || r < 0 || r > 200)) return "La tasa no es válida.";
        if (!string.IsNullOrWhiteSpace(BilledBefore) && Parse.Int(BilledBefore, -1) < 0) return "Las cuotas ya facturadas no son válidas.";
        return null;
    }

    protected override Task SaveItemAsync()
    {
        var draft = Draft();
        draft.BilledBefore = ResolveBilledBefore(draft);
        _item.Description = draft.Description;
        _item.Amount = draft.Amount;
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
