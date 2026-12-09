using SQLite;

namespace FinanceApp.Services;

/// <summary>
/// Migraciones del esquema, numeradas y guardadas en <c>PRAGMA user_version</c>.
/// </summary>
/// <remarks>
/// <para>
/// sqlite-net agrega solo las columnas nuevas (<c>CreateTable</c>); en los registros que ya existían quedan
/// en NULL. Al leer, sqlite-net omite los NULL y la propiedad conserva su valor inicial de C#, pero cualquier
/// filtro o cálculo hecho en SQL (<c>Table&lt;T&gt;().Where(x =&gt; x.IsActive)</c>, <c>SUM</c>, consultas a mano)
/// ve NULL y los excluye. Esto pasa al actualizar la app y al restaurar un respaldo de una versión anterior.
/// </para>
/// <para>
/// Las migraciones también sirven para cambios de datos que <c>CreateTable</c> no hace: renombrar o
/// mover columnas, calcular un valor a partir de otros, corregir datos.
/// </para>
/// <para>
/// REGLA: al agregar a una entidad una propiedad cuyo valor por defecto no sea 0 / false / null
/// (ej. <c>= true</c>, <c>= 30</c>, un enum distinto del primero), agregue al final de <see cref="All"/>
/// una migración con el siguiente número que rellene ese valor con <see cref="Fill"/>.
/// No modifique ni reordene migraciones ya publicadas.
/// </para>
/// </remarks>
public static class DatabaseMigrations
{
    public record Migration(int Version, string Description, string[] Sql);

    /// <summary>"UPDATE tabla SET columna = valor WHERE columna IS NULL": solo toca registros sin valor.</summary>
    public static string Fill(string table, string column, object value) =>
        $"UPDATE {table} SET {column} = {value} WHERE {column} IS NULL";

    public static IReadOnlyList<Migration> All { get; } =
    [
        new(1, "Valores por defecto de columnas agregadas antes de existir las migraciones",
        [
            Fill("AccountMovements", "IsConfirmed", 1),
            Fill("CreditCards", "CutoffDay", 15),
            Fill("CreditCards", "PaymentDueDays", 20),
            Fill("CreditCards", "ReminderDaysBefore", 2),
            Fill("CardInstallments", "Installments", 12),
            Fill("Loans", "TermMonths", 12),
            Fill("Loans", "PaymentDay", 15),
            Fill("Loans", "SecondPaymentDay", 30),
            Fill("Loans", "ReminderDaysBefore", 2),
            Fill("Incomes", "Frequency", 4), // Frequency.Monthly
            Fill("Incomes", "Day1", 15),
            Fill("Incomes", "Day2", 30),
            Fill("Incomes", "IsActive", 1),
            Fill("Incomes", "ReminderDaysBefore", 1),
            Fill("RecurringExpenses", "Frequency", 4),
            Fill("RecurringExpenses", "Day1", 15),
            Fill("RecurringExpenses", "Day2", 30),
            Fill("RecurringExpenses", "IsActive", 1),
            Fill("RecurringExpenses", "ReminderDaysBefore", 1),
            Fill("Debts", "PaymentDay", 30),
            Fill("Debts", "ReminderDaysBefore", 1),
            Fill("Investments", "AutoFrequency", 4),
            Fill("Investments", "AutoDay1", 15),
            Fill("Investments", "AutoDay2", 30),
            Fill("Investments", "AutoConfirm", 1),
            Fill("Investments", "ReminderDaysBefore", -1),
            Fill("Budgets", "IsActive", 1),
            Fill("Budgets", "AlertsEnabled", 1)
        ]),
        new(2, "Avisos de vencimiento y de valor de las inversiones",
        [
            Fill("Investments", "MaturityReminderDays", 7),
            Fill("Investments", "ValuationReminderDays", 30)
        ]),
        new(3, "Ingresos y gastos recurrentes de monto variable",
        [
            Fill("Incomes", "EstimateFromHistory", 1),
            Fill("RecurringExpenses", "EstimateFromHistory", 1)
        ])
    ];

    public static int Latest => All[^1].Version;

    public static int GetVersion(SQLiteConnection c) => c.ExecuteScalar<int>("PRAGMA user_version");

    /// <summary>
    /// Aplica, en una transacción, las migraciones posteriores a la versión de la base. Las tablas deben
    /// existir ya (después de <c>CreateTable</c>). Devuelve las versiones aplicadas.
    /// Una base de una versión más nueva de la app se deja como está.
    /// </summary>
    public static List<int> Apply(SQLiteConnection c)
    {
        var current = GetVersion(c);
        var pending = All.Where(m => m.Version > current).OrderBy(m => m.Version).ToList();
        if (pending.Count == 0) return [];
        c.RunInTransaction(() =>
        {
            foreach (var m in pending)
                foreach (var sql in m.Sql)
                    c.Execute(sql);
            // PRAGMA no admite parámetros; el número sale de la lista, no de datos externos.
            c.Execute($"PRAGMA user_version = {pending[^1].Version}");
        });
        return pending.Select(m => m.Version).ToList();
    }
}
