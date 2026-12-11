namespace FinanceApp.Models;

/// <summary>Opción para Pickers (valor entero de un enum + texto en español).</summary>
public class PickerOption
{
    public PickerOption(int value, string name)
    {
        Value = value;
        Name = name;
    }

    public int Value { get; }
    public string Name { get; }
    public override string ToString() => Name;
}

public static class Options
{
    public static IReadOnlyList<PickerOption> Currencies { get; } =
    [
        new((int)Currency.DOP, "Pesos (RD$)"),
        new((int)Currency.USD, "Dólares (US$)")
    ];

    /// <summary>Monedas en que puede operar una tarjeta (ambas solo si tiene doble saldo).</summary>
    public static IReadOnlyList<PickerOption> CardCurrencies(CreditCard? card) =>
        card is null ? [] : Currencies.Where(o => card.Supports((Currency)o.Value)).ToList();

    public static string CurrencyNotSupported(CreditCard card) =>
        $"La tarjeta {card.Name} no tiene doble saldo: solo opera en {(card.MainCurrency == Currency.USD ? "dólares (US$)" : "pesos (RD$)")}. "
        + "Si tiene saldo en ambas monedas, indique los dos límites en la tarjeta.";

    public static string PaymentMethodName(PaymentMethod m) => m switch
    {
        PaymentMethod.Cash => "Efectivo",
        PaymentMethod.CreditCard => "Tarjeta de crédito",
        _ => "Transferencia / débito"
    };

    public static IReadOnlyList<PickerOption> Frequencies { get; } =
    [
        new((int)Frequency.Once, "Una vez"),
        new((int)Frequency.Weekly, "Semanal"),
        new((int)Frequency.Biweekly, "Cada 14 días"),
        new((int)Frequency.SemiMonthly, "Quincenal (2 días del mes)"),
        new((int)Frequency.Monthly, "Mensual"),
        new((int)Frequency.Yearly, "Anual")
    ];

    public static IReadOnlyList<PickerOption> Adjustments { get; } =
    [
        new((int)DateAdjustment.NextBusinessDay, "Día laborable siguiente"),
        new((int)DateAdjustment.PreviousBusinessDay, "Día laborable anterior")
    ];

    public static IReadOnlyList<PickerOption> LoanFrequencies { get; } =
    [
        new((int)LoanFrequency.Monthly, "Mensual"),
        new((int)LoanFrequency.SemiMonthly, "Quincenal")
    ];

    public static IReadOnlyList<PickerOption> LoanTypes { get; } =
    [
        new((int)FinanceApp.Services.LoanType.Consumer, "Personal o de consumo"),
        new((int)FinanceApp.Services.LoanType.Auto, "Vehicular"),
        new((int)FinanceApp.Services.LoanType.Mortgage, "Hipotecario")
    ];

    public static IReadOnlyList<PickerOption> LoanInterestMethods { get; } =
    [
        new((int)LoanInterestMethod.ActualDays360, "Días reales / 360 (banca en RD)"),
        new((int)LoanInterestMethod.PeriodRate, "Tasa ÷ 12 cada mes (30/360)")
    ];

    public static string LoanTypeName(FinanceApp.Services.LoanType t) => Find(LoanTypes, (int)t).Name;

    public static IReadOnlyList<PickerOption> TransactionTypes { get; } =
    [
        new((int)TransactionType.Charge, "Consumo"),
        new((int)TransactionType.Payment, "Pago")
    ];

    public static IReadOnlyList<PickerOption> AccountTypes { get; } =
    [
        new((int)AccountType.Savings, "Ahorro"),
        new((int)AccountType.Checking, "Corriente"),
        new((int)AccountType.Cash, "Efectivo")
    ];

    public static IReadOnlyList<PickerOption> CategoryKinds { get; } =
    [
        new((int)CategoryKind.Expense, "Gasto"),
        new((int)CategoryKind.Income, "Ingreso")
    ];

    public static IReadOnlyList<PickerOption> MovementTypes { get; } =
    [
        new((int)MovementType.Expense, "Gasto"),
        new((int)MovementType.Income, "Ingreso"),
        new((int)MovementType.Withdrawal, "Retiro de cajero"),
        new((int)MovementType.Transfer, "Transferencia"),
        new((int)MovementType.CardPayment, "Pago de tarjeta")
    ];

    public static IReadOnlyList<PickerOption> Reminders { get; } =
    [
        new(-1, "Sin recordatorio"),
        new(0, "El mismo día"),
        new(1, "1 día antes"),
        new(2, "2 días antes"),
        new(3, "3 días antes"),
        new(5, "5 días antes"),
        new(7, "1 semana antes")
    ];

    public static PickerOption Find(IReadOnlyList<PickerOption> list, int value) =>
        list.FirstOrDefault(o => o.Value == value) ?? list[0];

    public static string FrequencyName(Frequency f) => Find(Frequencies, (int)f).Name;
    public static string MovementName(MovementType t) => t switch
    {
        MovementType.InvestmentContribution => "Aporte a inversión",
        MovementType.InvestmentWithdrawal => "Retiro de inversión",
        _ => Find(MovementTypes, (int)t).Name
    };

    public static IReadOnlyList<PickerOption> InvestmentKinds { get; } =
    [
        new((int)InvestmentKind.Fund, "Fondo de inversión (AFI)"),
        new((int)InvestmentKind.ComplementarySavings, "Ahorro complementario"),
        new((int)InvestmentKind.Other, "Otra inversión")
    ];

    public static IReadOnlyList<PickerOption> FundIncomeTypes { get; } =
    [
        new((int)FundIncomeType.Fixed, "Renta fija"),
        new((int)FundIncomeType.Variable, "Renta variable")
    ];

    public static IReadOnlyList<PickerOption> FundStructures { get; } =
    [
        new((int)FundStructure.Open, "Abierto"),
        new((int)FundStructure.Closed, "Cerrado")
    ];

    public static IReadOnlyList<PickerOption> InvestmentEntryTypes { get; } =
    [
        new((int)InvestmentEntryType.Valuation, "Valor actualizado"),
        new((int)InvestmentEntryType.Contribution, "Aporte"),
        new((int)InvestmentEntryType.Withdrawal, "Retiro / rescate"),
        new((int)InvestmentEntryType.Distribution, "Rendimiento pagado")
    ];

    public static string EntryTypeName(InvestmentEntryType t) => Find(InvestmentEntryTypes, (int)t).Name;

    /// <summary>Descripción corta: "Fondo AFI · Renta fija · Abierto".</summary>
    public static string InvestmentDescription(Investment i) => i.Kind switch
    {
        InvestmentKind.Fund => $"Fondo · {Find(FundIncomeTypes, (int)i.IncomeType).Name} · {Find(FundStructures, (int)i.Structure).Name.ToLowerInvariant()}",
        InvestmentKind.ComplementarySavings => "Ahorro complementario",
        _ => "Inversión"
    };
    public static string AccountTypeName(AccountType t) => Find(AccountTypes, (int)t).Name;
}
