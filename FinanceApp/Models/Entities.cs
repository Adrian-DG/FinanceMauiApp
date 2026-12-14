using SQLite;

namespace FinanceApp.Models;

public enum Currency
{
    DOP = 0,
    USD = 1
}

/// <summary>Frecuencia para ingresos y gastos recurrentes.</summary>
public enum Frequency
{
    Once = 0,        // Una sola vez
    Weekly = 1,      // Semanal
    Biweekly = 2,    // Cada 14 días
    SemiMonthly = 3, // Quincenal (dos días fijos del mes)
    Monthly = 4,     // Mensual
    Yearly = 5       // Anual
}

/// <summary>Qué hacer cuando una fecha cae en fin de semana o feriado.</summary>
public enum DateAdjustment
{
    NextBusinessDay = 0,
    PreviousBusinessDay = 1
}

public enum LoanFrequency
{
    Monthly = 0,
    SemiMonthly = 1
}

/// <summary>Cómo calcula el banco los intereses de cada cuota.</summary>
public enum LoanInterestMethod
{
    /// <summary>Tasa anual / 12 (o / 24) por cuota, sin importar los días (30/360).</summary>
    PeriodRate = 0,
    /// <summary>
    /// Días reales entre fechas de pago / 360 (estándar de la banca en RD, p. ej. BHD). Las fechas son las del día
    /// de pago aunque caiga en fin de semana, y la cuota fija es la menor (en centavos) que salda el préstamo.
    /// </summary>
    ActualDays360 = 1
}

/// <summary>Tipo de movimiento de una tarjeta de crédito.</summary>
/// <summary>Medio de pago de un movimiento. CreditCard solo se usa en el formulario (se registra en la tarjeta).</summary>
public enum PaymentMethod
{
    Transfer = 0, // Transferencia / débito
    Cash = 1,     // Efectivo
    CreditCard = 2
}

/// <summary>Cómo se eligió el monto de un pago de tarjeta.</summary>
public enum CardPaymentKind
{
    Other = 0,            // Otro monto (indicado por el usuario)
    StatementBalance = 1, // Saldo al corte
    CurrentBalance = 2,   // Saldo actual
    Minimum = 3           // Pago mínimo del estado de cuenta
}

public enum TransactionType
{
    Charge = 0,  // Consumo
    Payment = 1  // Pago / abono
}

public enum AccountType
{
    Savings = 0,  // Ahorro
    Checking = 1, // Corriente
    Cash = 2      // Efectivo / billetera
}

public enum CategoryKind
{
    Expense = 0,
    Income = 1
}

/// <summary>Tipo de movimiento de una cuenta.</summary>
public enum MovementType
{
    Expense = 0,     // Gasto
    Income = 1,      // Ingreso / depósito
    Withdrawal = 2,  // Retiro de cajero
    Transfer = 3,    // Transferencia entre cuentas
    CardPayment = 4, // Pago de tarjeta de crédito desde la cuenta
    InvestmentContribution = 5, // Aporte a una inversión (sale de la cuenta)
    InvestmentWithdrawal = 6    // Retiro / rescate de una inversión (entra a la cuenta)
}

public enum InvestmentKind
{
    Fund = 0,                 // Fondo de inversión (AFI)
    ComplementarySavings = 1, // Ahorro complementario / programado
    Other = 2
}

public enum FundIncomeType
{
    Fixed = 0,    // Renta fija
    Variable = 1  // Renta variable
}

public enum FundStructure
{
    Open = 0,   // Abierto
    Closed = 1  // Cerrado
}

public enum InvestmentEntryType
{
    Contribution = 0, // Aporte
    Withdrawal = 1,   // Retiro / rescate
    Valuation = 2,    // Valor actualizado (según estado de cuenta)
    Distribution = 3  // Rendimiento pagado (dividendo / interés recibido)
}

/// <summary>Origen programado de un movimiento (para confirmar ocurrencias).</summary>
public enum RecurringKind
{
    None = 0,
    Income = 1,
    Expense = 2,
    Loan = 3,
    Card = 4,
    Debt = 5,
    Investment = 6 // Aporte automático a una inversión
}

public enum DebtDirection
{
    IOwe = 0,      // Yo debo
    OwedToMe = 1   // Me deben
}

public interface IEntity
{
    int Id { get; set; }
}

public abstract class EntityBase : IEntity
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
}

[Table("Banks")]
public class Bank : EntityBase
{
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

[Table("SavingsAccounts")]
public class SavingsAccount : EntityBase
{
    [Indexed]
    public int BankId { get; set; }
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public string? AccountNumber { get; set; }
    public Currency Currency { get; set; }
    public AccountType Type { get; set; }

    /// <summary>Saldo inicial de la cuenta (antes de los movimientos registrados).</summary>
    [Column("Balance")]
    public decimal OpeningBalance { get; set; }

    public override string ToString() => Name;
}

[Table("Categories")]
public class Category : EntityBase
{
    [NotNull]
    public string Name { get; set; } = string.Empty;
    /// <summary>0 = categoría principal; si no, Id de la categoría padre.</summary>
    [Indexed]
    public int ParentId { get; set; }
    public CategoryKind Kind { get; set; }

    public override string ToString() => Name;
}

[Table("AccountMovements")]
public class AccountMovement : EntityBase
{
    [Indexed]
    public int AccountId { get; set; }
    public MovementType Type { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }
    /// <summary>Comisión (retiros y transferencias); se descuenta de la cuenta origen.</summary>
    public decimal Fee { get; set; }
    public int CategoryId { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Cuenta destino (transferencia o retiro hacia efectivo).</summary>
    public int ToAccountId { get; set; }
    /// <summary>Monto acreditado en la cuenta destino (si las monedas difieren).</summary>
    public decimal ToAmount { get; set; }

    /// <summary>Tarjeta pagada (pago de tarjeta) y movimiento generado en la tarjeta.</summary>
    public int CreditCardId { get; set; }
    public int CardTransactionId { get; set; }
    /// <summary>Tipo de pago de tarjeta elegido (saldo al corte, actual, mínimo u otro).</summary>
    public CardPaymentKind CardPaymentKind { get; set; }
    /// <summary>Medio con que se pagó o recibió (transferencia/débito o efectivo).</summary>
    public PaymentMethod PaymentMethod { get; set; }

    /// <summary>Inversión a la que corresponde (aporte, retiro o rendimiento recibido).</summary>
    public int InvestmentId { get; set; }
    public int InvestmentEntryId { get; set; }

    /// <summary>false = pendiente / programado (aún no se ha realizado).</summary>
    public bool IsConfirmed { get; set; } = true;

    /// <summary>Deuda a la que corresponde (abono o cobro).</summary>
    public int DebtId { get; set; }

    public RecurringKind RecurringKind { get; set; }
    public int RecurringId { get; set; }
    public DateTime? OccurrenceDate { get; set; }
}

/// <summary>Ocurrencia de un ingreso/gasto/cuota que el usuario decidió omitir.</summary>
[Table("SkippedOccurrences")]
public class SkippedOccurrence : EntityBase
{
    public RecurringKind Kind { get; set; }
    public int ItemId { get; set; }
    public DateTime Date { get; set; }
}

/// <summary>Ocurrencia movida a otra fecha (p. ej. un ingreso que llegará después de lo programado).</summary>
[Table("PostponedOccurrences")]
public class PostponedOccurrence : EntityBase
{
    public RecurringKind Kind { get; set; }
    public int ItemId { get; set; }
    /// <summary>Fecha programada original (identifica la ocurrencia).</summary>
    public DateTime Date { get; set; }
    /// <summary>Nueva fecha esperada.</summary>
    public DateTime NewDate { get; set; }
}

/// <summary>Puntualidad de un movimiento respecto a la fecha programada de su ocurrencia.</summary>
public static class Timing
{
    /// <summary>"Adelantado", "Atrasado" o vacío si coincide o no viene de algo programado.</summary>
    public static string Text(DateTime actual, DateTime? scheduled) =>
        scheduled is not { } s ? string.Empty
        : actual.Date < s.Date ? "Adelantado"
        : actual.Date > s.Date ? "Atrasado"
        : string.Empty;
}

[Table("CreditCards")]
public class CreditCard : EntityBase
{
    [Indexed]
    public int BankId { get; set; }
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public string? LastFourDigits { get; set; }

    /// <summary>Día del mes en que corta la tarjeta (1-31).</summary>
    public int CutoffDay { get; set; } = 15;
    /// <summary>Días después del corte para la fecha límite de pago.</summary>
    public int PaymentDueDays { get; set; } = 20;
    /// <summary>Sin uso: el corte nunca se mueve (se conserva la columna por compatibilidad).</summary>
    public DateAdjustment CutoffAdjustment { get; set; } = DateAdjustment.NextBusinessDay;
    /// <summary>Si la fecha de pago cae en fin de semana o feriado, se corre según esta regla.</summary>
    public DateAdjustment PaymentAdjustment { get; set; } = DateAdjustment.NextBusinessDay;

    public decimal LimitDop { get; set; }
    public decimal LimitUsd { get; set; }

    /// <summary>Opera en pesos: tiene límite en RD$ (o no se indicó ningún límite).</summary>
    [Ignore] public bool SupportsDop => LimitDop > 0 || LimitUsd <= 0;
    /// <summary>Opera en dólares: tiene límite en US$.</summary>
    [Ignore] public bool SupportsUsd => LimitUsd > 0;
    /// <summary>Doble saldo (pesos y dólares).</summary>
    [Ignore] public bool IsDualCurrency => SupportsDop && SupportsUsd;
    public bool Supports(Currency c) => c == Currency.USD ? SupportsUsd : SupportsDop;
    /// <summary>Moneda única de la tarjeta (si no es de doble saldo).</summary>
    [Ignore] public Currency MainCurrency => SupportsDop ? Currency.DOP : Currency.USD;

    /// <summary>Pago mínimo del último estado de cuenta (lo indica el usuario), válido para el corte <see cref="MinimumPaymentCutoff"/>.</summary>
    public decimal MinimumPaymentDop { get; set; }
    public decimal MinimumPaymentUsd { get; set; }
    public DateTime? MinimumPaymentCutoff { get; set; }

    /// <summary>Tasa de interés anual en % sobre el saldo financiado (0 = no indicada). Se usa en la estrategia de pago de deudas.</summary>
    public decimal AnnualRate { get; set; }

    /// <summary>Línea de crédito aparte para compras en cuotas (RD$; 0 = no tiene).</summary>
    public decimal InstallmentLimit { get; set; }

    /// <summary>Días antes de la fecha de pago para recordar (-1 = sin recordatorio).</summary>
    public int ReminderDaysBefore { get; set; } = 2;

    // ---- Puntos / millas (RewardsSpendDop = 0 → la tarjeta no acumula)
    /// <summary>Nombre del beneficio: "Puntos" o "Millas".</summary>
    public string? RewardsUnit { get; set; }
    /// <summary>Monto en RD$ que genera <see cref="RewardsPerSpend"/> puntos (ej. cada RD$100).</summary>
    public decimal RewardsSpendDop { get; set; }
    /// <summary>Monto en US$ que genera <see cref="RewardsPerSpend"/> puntos (0 = se convierte a pesos con la tasa).</summary>
    public decimal RewardsSpendUsd { get; set; }
    /// <summary>Puntos que se generan por cada tramo de consumo.</summary>
    public decimal RewardsPerSpend { get; set; }
    /// <summary>Saldo de puntos a la fecha <see cref="RewardsBalanceDate"/> (según el estado de cuenta).</summary>
    public decimal RewardsBalance { get; set; }
    /// <summary>Fecha del saldo anterior: cuentan los consumos posteriores a ella.</summary>
    public DateTime? RewardsBalanceDate { get; set; }
    /// <summary>Puntos canjeados después de <see cref="RewardsBalanceDate"/>.</summary>
    public decimal RewardsRedeemed { get; set; }
    /// <summary>Valor estimado de cada punto en RD$ (opcional).</summary>
    public decimal RewardsValueDop { get; set; }

    [Ignore] public bool HasRewards => RewardsSpendDop > 0 && RewardsPerSpend > 0;
    [Ignore] public string RewardsName => string.IsNullOrWhiteSpace(RewardsUnit) ? "Puntos" : RewardsUnit;

    public override string ToString() =>
        string.IsNullOrWhiteSpace(LastFourDigits) ? Name : $"{Name} ****{LastFourDigits}";
}

[Table("CardTransactions")]
public class CardTransaction : EntityBase
{
    [Indexed]
    public int CreditCardId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public TransactionType Type { get; set; }
    public int CategoryId { get; set; }

    /// <summary>Origen programado (p. ej. una suscripción cargada a la tarjeta).</summary>
    public RecurringKind RecurringKind { get; set; }
    public int RecurringId { get; set; }
    public DateTime? OccurrenceDate { get; set; }

    /// <summary>No genera puntos (avances de efectivo, impuestos, saldo inicial…).</summary>
    public bool ExcludeFromRewards { get; set; }

    /// <summary>Cuota facturada de una compra en cuotas (generada, no se guarda).</summary>
    [Ignore] public int InstallmentPlanId { get; set; }
    [Ignore] public bool IsInstallment => InstallmentPlanId != 0;
}

/// <summary>Compra a cuotas cargada a la línea de cuotas de una tarjeta: factura una cuota en cada corte.</summary>
[Table("CardInstallments")]
public class CardInstallment : EntityBase
{
    [Indexed]
    public int CreditCardId { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime PurchaseDate { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }
    /// <summary>Moneda de la compra (las cuotas se facturan en esta moneda). Por defecto pesos.</summary>
    public Currency Currency { get; set; }
    public int Installments { get; set; } = 12;
    /// <summary>Tasa anual en % (0 = sin intereses).</summary>
    public decimal AnnualRate { get; set; }
    /// <summary>Cuotas que ya estaban facturadas al registrarla (ya incluidas en el saldo de la tarjeta).</summary>
    public int BilledBefore { get; set; }
    public int CategoryId { get; set; }
}

[Table("Loans")]
public class Loan : EntityBase
{
    public int BankId { get; set; }
    /// <summary>Cuenta desde la que se pagan las cuotas.</summary>
    public int AccountId { get; set; }
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public Currency Currency { get; set; }
    public decimal Principal { get; set; }
    /// <summary>Tasa de interés anual en porcentaje (ej. 14.5).</summary>
    public decimal AnnualRate { get; set; }
    public int TermMonths { get; set; } = 12;
    public DateTime StartDate { get; set; } = DateTime.Today;
    public LoanFrequency Frequency { get; set; } = LoanFrequency.Monthly;
    /// <summary>Día de pago (1-31).</summary>
    public int PaymentDay { get; set; } = 15;
    /// <summary>Segundo día de pago para préstamos quincenales.</summary>
    public int SecondPaymentDay { get; set; } = 30;
    public int ReminderDaysBefore { get; set; } = 2;

    /// <summary>
    /// Cambios de tasa durante el plazo, como "mes=tasa" separados por ";" (ej. "37=20.5").
    /// <see cref="AnnualRate"/> aplica desde el mes 1 hasta el primer cambio. Ver LoanCalculator.RateChanges.
    /// </summary>
    public string? RateChanges { get; set; }

    /// <summary>
    /// Cuotas ya pagadas al registrar un préstamo con tiempo (las primeras N se consideran pagadas).
    /// null = no indicado: se consideran pagadas las cuotas anteriores al período de seguimiento.
    /// </summary>
    public int? PaidInstallments { get; set; }

    /// <summary>
    /// Cuota que cobra el banco por pago (incluye seguros y cargos). 0 = no indicada.
    /// La diferencia con la cuota de capital e intereses (calculada con la tasa) son los seguros/cargos:
    /// salen de la cuenta pero no reducen la deuda. Ver LoanCalculator.ChargesPerPayment.
    /// </summary>
    public decimal BankPayment { get; set; }

    /// <summary>Consumo (por defecto), vehicular o hipotecario.</summary>
    public FinanceApp.Services.LoanType LoanType { get; set; }

    public LoanInterestMethod InterestMethod { get; set; }
}

/// <summary>
/// Abono extraordinario a capital realizado (y autorizado) por el usuario. Reduce el saldo antes de la cuota
/// <see cref="BeforeInstallment"/> y, según <see cref="Strategy"/>, acorta el plazo o baja la cuota.
/// El dinero sale de la cuenta con el movimiento <see cref="MovementId"/>.
/// </summary>
[Table("LoanPrepayments")]
public class LoanPrepayment : EntityBase
{
    [Indexed]
    public int LoanId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }
    /// <summary>Primera cuota pendiente al registrar el abono: se aplica antes de ella.</summary>
    public int BeforeInstallment { get; set; } = 1;
    public FinanceApp.Services.ExtraPaymentStrategy Strategy { get; set; }
    public int AccountId { get; set; }
    public int MovementId { get; set; }
    public string Notes { get; set; } = string.Empty;
}

/// <summary>Base común para ingresos y gastos recurrentes.</summary>
public abstract class RecurringItem : EntityBase
{
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Currency Currency { get; set; }
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    /// <summary>Fecha de inicio / fecha ancla (y fecha única si es "Una vez").</summary>
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime? EndDate { get; set; }
    /// <summary>Día del mes (mensual / primer día quincenal).</summary>
    public int Day1 { get; set; } = 15;
    /// <summary>Segundo día del mes (quincenal).</summary>
    public int Day2 { get; set; } = 30;
    /// <summary>Quincenal: el monto es mensual y se divide entre las dos quincenas.</summary>
    public bool SplitSemiMonthly { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Cuenta asociada (donde entra el ingreso o de donde sale el gasto).</summary>
    public int AccountId { get; set; }
    public int CategoryId { get; set; }
    /// <summary>Días antes para recordar (-1 = sin recordatorio).</summary>
    public int ReminderDaysBefore { get; set; } = 1;
    /// <summary>Registrar automáticamente cuando llegue la fecha (cargos automáticos).</summary>
    public bool AutoConfirm { get; set; }

    /// <summary>
    /// Monto variable (comisiones, cashback, descuentos): <see cref="Amount"/> es una estimación y el monto
    /// real se pide al confirmar cada ocurrencia. No se registra automáticamente.
    /// </summary>
    public bool IsVariable { get; set; }
    /// <summary>Monto variable: estimar con el promedio de los últimos registros (si hay) en vez de <see cref="Amount"/>.</summary>
    public bool EstimateFromHistory { get; set; } = true;
}

public static class RecurringItemExtensions
{
    /// <summary>Tipo de ocurrencia (no se guarda en la base de datos).</summary>
    public static RecurringKind KindOf(this RecurringItem item) =>
        item is Income ? RecurringKind.Income : RecurringKind.Expense;

    /// <summary>Monto de una ocurrencia: si es quincenal dividido, la mitad (la segunda quincena lleva el centavo sobrante).</summary>
    public static decimal AmountOn(this RecurringItem item, DateTime occurrence)
    {
        if (item.Frequency != Frequency.SemiMonthly || !item.SplitSemiMonthly || item.Day1 == item.Day2) return item.Amount;
        var first = Math.Round(item.Amount / 2, 2, MidpointRounding.AwayFromZero);
        var firstDay = Math.Min(item.Day1, item.Day2);
        var isFirst = occurrence.Day <= Math.Min(firstDay, DateTime.DaysInMonth(occurrence.Year, occurrence.Month));
        return isFirst ? first : item.Amount - first;
    }

    /// <summary>Monto que se recibe/paga en cada fecha (para mostrar).</summary>
    public static decimal PerOccurrence(this RecurringItem item) =>
        item.Frequency == Frequency.SemiMonthly && item.SplitSemiMonthly && item.Day1 != item.Day2 ? item.Amount / 2 : item.Amount;
}

[Table("Incomes")]
public class Income : RecurringItem
{
}

[Table("RecurringExpenses")]
public class RecurringExpense : RecurringItem
{
    /// <summary>Suscripción (Netflix, Spotify, etc.).</summary>
    public bool IsSubscription { get; set; }
    /// <summary>Tarjeta a la que se carga (0 = se paga desde la cuenta).</summary>
    public int CreditCardId { get; set; }
}

[Table("Debts")]
public class Debt : EntityBase
{
    /// <summary>Persona o entidad.</summary>
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DebtDirection Direction { get; set; }
    public Currency Currency { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    /// <summary>Fecha límite para saldarla (opcional).</summary>
    public DateTime? DueDate { get; set; }
    /// <summary>Cuota mensual acordada (0 = sin plan de pagos).</summary>
    public decimal InstallmentAmount { get; set; }
    /// <summary>Tasa de interés anual en % (0 = sin intereses). Se usa en la estrategia de pago de deudas.</summary>
    public decimal AnnualRate { get; set; }
    public int PaymentDay { get; set; } = 30;
    /// <summary>Cuenta usada para abonos o cobros.</summary>
    public int AccountId { get; set; }
    public int ReminderDaysBefore { get; set; } = 1;
}

/// <summary>Fondo de inversión, ahorro complementario u otra inversión.</summary>
[Table("Investments")]
public class Investment : EntityBase
{
    [NotNull]
    public string Name { get; set; } = string.Empty;
    /// <summary>Administradora o banco (ej. AFI Popular, BHD).</summary>
    public string? Institution { get; set; }
    public InvestmentKind Kind { get; set; }
    public Currency Currency { get; set; }
    public FundIncomeType IncomeType { get; set; }
    public FundStructure Structure { get; set; }
    public DateTime StartDate { get; set; } = DateTime.Today;
    /// <summary>Vencimiento (fondos cerrados, certificados).</summary>
    public DateTime? MaturityDate { get; set; }
    /// <summary>Tasa anual de referencia en % (en ahorro complementario se usa para estimar).</summary>
    public decimal AnnualRate { get; set; }
    public string? Notes { get; set; }
    /// <summary>Liquidada / ya no se mantiene.</summary>
    public bool IsClosed { get; set; }

    /// <summary>Días antes del vencimiento para avisar (-1 = sin aviso).</summary>
    public int MaturityReminderDays { get; set; } = 7;
    /// <summary>Pedir actualizar el valor si el último tiene más de estos días (0 = nunca).</summary>
    public int ValuationReminderDays { get; set; } = 30;

    // ---- Aporte automático (ahorro complementario)
    public decimal AutoAmount { get; set; }
    public Frequency AutoFrequency { get; set; } = Frequency.Monthly;
    public DateTime? AutoStartDate { get; set; }
    public int AutoDay1 { get; set; } = 15;
    public int AutoDay2 { get; set; } = 30;
    /// <summary>Cuenta de la que se debita el aporte.</summary>
    public int AutoAccountId { get; set; }
    /// <summary>Registrar el aporte solo al llegar la fecha (débito automático).</summary>
    public bool AutoConfirm { get; set; } = true;
    public int ReminderDaysBefore { get; set; } = -1;

    [Ignore] public bool HasAutoContribution => AutoAmount > 0 && AutoAccountId != 0 && !IsClosed;
}

/// <summary>Movimiento de una inversión: aporte, retiro, valor actualizado o rendimiento recibido.</summary>
[Table("InvestmentEntries")]
public class InvestmentEntry : EntityBase
{
    [Indexed]
    public int InvestmentId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public InvestmentEntryType Type { get; set; }
    /// <summary>Monto (en la moneda de la inversión). En un valor actualizado: el valor total.</summary>
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    /// <summary>Movimiento de cuenta asociado (si el dinero salió o entró a una cuenta).</summary>
    public int MovementId { get; set; }
}

/// <summary>Límite mensual de gasto para una categoría (incluye sus subcategorías).</summary>
[Table("Budgets")]
public class Budget : EntityBase
{
    [Indexed]
    public int CategoryId { get; set; }
    /// <summary>Monto máximo por mes calendario.</summary>
    public decimal Amount { get; set; }
    /// <summary>Moneda del límite; los gastos en otra moneda se convierten con la tasa del dólar.</summary>
    public Currency Currency { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Avisar al llegar al 80 % y al 100 % del límite.</summary>
    public bool AlertsEnabled { get; set; } = true;
}

/// <summary>Meta de ahorro: viaje, fondo de emergencia, inicial de una casa…</summary>
[Table("SavingsGoals")]
public class SavingsGoal : EntityBase
{
    [NotNull]
    public string Name { get; set; } = string.Empty;
    public decimal TargetAmount { get; set; }
    public Currency Currency { get; set; }
    /// <summary>Fecha en que se quiere lograr (opcional).</summary>
    public DateTime? TargetDate { get; set; }
    /// <summary>Fecha desde la que se mide el avance esperado.</summary>
    public DateTime StartDate { get; set; } = DateTime.Today;
    /// <summary>Lo ahorrado al crear la meta (para medir si va en camino).</summary>
    public decimal StartAmount { get; set; }

    /// <summary>Cuenta cuyo saldo es lo ahorrado (0 = no vinculada).</summary>
    public int AccountId { get; set; }
    /// <summary>Inversión cuyo valor es lo ahorrado (0 = no vinculada).</summary>
    public int InvestmentId { get; set; }
    /// <summary>Lo ahorrado, cuando no está vinculada a una cuenta ni a una inversión.</summary>
    public decimal ManualSaved { get; set; }

    /// <summary>Es el fondo de emergencia (se usa en Salud financiera).</summary>
    public bool IsEmergencyFund { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Foto del patrimonio neto al cierre de un mes (montos en RD$, los dólares a la tasa de ese momento).</summary>
[Table("NetWorthSnapshots")]
public class NetWorthSnapshot : EntityBase
{
    /// <summary>Primer día del mes al que corresponde (la foto es al último día de ese mes).</summary>
    [Indexed]
    public DateTime Month { get; set; }
    public decimal Accounts { get; set; }
    public decimal Investments { get; set; }
    /// <summary>Deudas "me deben".</summary>
    public decimal Receivables { get; set; }
    public decimal Cards { get; set; }
    public decimal Loans { get; set; }
    /// <summary>Deudas "yo debo".</summary>
    public decimal Debts { get; set; }
    public decimal UsdRate { get; set; }
    /// <summary>Calculada después, a partir de los movimientos (no se tomó al cierre del mes).</summary>
    public bool IsReconstructed { get; set; }
    public DateTime CreatedAt { get; set; }

    [Ignore] public decimal Assets => Accounts + Investments + Receivables;
    [Ignore] public decimal Liabilities => Cards + Loans + Debts;
    [Ignore] public decimal NetWorth => Assets - Liabilities;
}

[Table("Holidays")]
public class Holiday : EntityBase
{
    [Indexed]
    public DateTime Date { get; set; }
    public string Name { get; set; } = string.Empty;

    [Ignore]
    public string DateText => Date.ToString("ddd dd/MM/yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-DO"));
}
