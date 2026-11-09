using System.Globalization;

namespace MediCore.Web.Services.Medicos;

/// <summary>
/// Ayudas para mostrar y ordenar los días de la semana. .NET cuenta la semana desde el domingo (DayOfWeek.Sunday = 0),
/// pero en el hospital la semana empieza el lunes.
/// </summary>
public static class DiasSemana
{
    /// <summary>Los siete días en el orden en que se muestran: lunes primero, domingo al final.</summary>
    public static readonly IReadOnlyList<DayOfWeek> Orden =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    public static int Posicion(DayOfWeek dia) => ((int)dia + 6) % 7; // lunes = 0 ... domingo = 6

    public static string Nombre(DayOfWeek dia) => dia switch
    {
        DayOfWeek.Monday => "Lunes",
        DayOfWeek.Tuesday => "Martes",
        DayOfWeek.Wednesday => "Miércoles",
        DayOfWeek.Thursday => "Jueves",
        DayOfWeek.Friday => "Viernes",
        DayOfWeek.Saturday => "Sábado",
        DayOfWeek.Sunday => "Domingo",
        _ => dia.ToString(),
    };

    /// <summary>Formato "08:30" sin importar la cultura de la máquina.</summary>
    public static string Hora(TimeOnly hora) => hora.ToString("HH:mm", CultureInfo.InvariantCulture);
}
