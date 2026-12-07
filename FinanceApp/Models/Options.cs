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
        new((int)MovementType.Withdrawal, "Retiro cajero"),
        new((int)MovementType.Transfer, "Transferencia"),
        new((int)MovementType.CardPayment, "Pago tarjeta")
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
    public static string MovementName(MovementType t) => Find(MovementTypes, (int)t).Name;
    public static string AccountTypeName(AccountType t) => Find(AccountTypes, (int)t).Name;
}
