using FinanceApp.Models;

namespace FinanceApp.Services;

/// <summary>
/// Genera los feriados oficiales de República Dominicana para un año.
/// Aplica la Ley 139-97 (traslado de ciertos feriados al lunes). Verifique siempre
/// contra el calendario oficial del Ministerio de Trabajo; puede editar la lista en Ajustes.
/// </summary>
public static class HolidayGenerator
{
    public static IEnumerable<Holiday> DominicanRepublic(int year)
    {
        var easter = EasterSunday(year);

        yield return New(new DateTime(year, 1, 1), "Año Nuevo");
        yield return New(Movable(new DateTime(year, 1, 6)), "Día de Reyes");
        yield return New(new DateTime(year, 1, 21), "Día de la Altagracia");
        yield return New(Movable(new DateTime(year, 1, 26)), "Día de Duarte");
        yield return New(new DateTime(year, 2, 27), "Día de la Independencia");
        yield return New(easter.AddDays(-2), "Viernes Santo");
        yield return New(Movable(new DateTime(year, 5, 1)), "Día del Trabajo");
        yield return New(easter.AddDays(60), "Corpus Christi");
        yield return New(Movable(new DateTime(year, 8, 16)), "Día de la Restauración");
        yield return New(new DateTime(year, 9, 24), "Día de las Mercedes");
        yield return New(Movable(new DateTime(year, 11, 6)), "Día de la Constitución");
        yield return New(new DateTime(year, 12, 25), "Navidad");
    }

    private static Holiday New(DateTime date, string name) => new() { Date = date.Date, Name = name };

    /// <summary>Martes/miércoles → lunes anterior; jueves/viernes → lunes siguiente.</summary>
    private static DateTime Movable(DateTime d) => d.DayOfWeek switch
    {
        DayOfWeek.Tuesday => d.AddDays(-1),
        DayOfWeek.Wednesday => d.AddDays(-2),
        DayOfWeek.Thursday => d.AddDays(4),
        DayOfWeek.Friday => d.AddDays(3),
        _ => d
    };

    /// <summary>Domingo de Pascua (algoritmo anónimo gregoriano).</summary>
    public static DateTime EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100;
        int d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31;
        int day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }
}
