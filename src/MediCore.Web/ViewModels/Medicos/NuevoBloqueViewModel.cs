using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MediCore.Web.Services.Medicos;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediCore.Web.ViewModels.Medicos;

/// <summary>Formulario para agregar un bloque de horario. Las horas viajan como texto "HH:mm" (por ejemplo "08:30").</summary>
public class NuevoBloqueViewModel
{
    public int MedicoId { get; set; }

    [Required(ErrorMessage = "Selecciona el día.")]
    public DayOfWeek? Dia { get; set; }

    [Required(ErrorMessage = "Selecciona la hora de inicio.")]
    public string? HoraInicio { get; set; }

    [Required(ErrorMessage = "Selecciona la hora de fin.")]
    public string? HoraFin { get; set; }
}

/// <summary>Opciones de las listas desplegables del horario: días (lunes primero) y horas cada 30 minutos.</summary>
public static class OpcionesDeHorario
{
    public static IEnumerable<SelectListItem> Dias() =>
        DiasSemana.Orden.Select(dia => new SelectListItem(
            DiasSemana.Nombre(dia),
            ((int)dia).ToString(CultureInfo.InvariantCulture)));

    /// <summary>De 00:00 a 23:30 cada 30 minutos. (Un bloque no puede terminar a las 24:00; el último fin posible es 23:30.)</summary>
    public static IEnumerable<SelectListItem> Horas() =>
        Enumerable.Range(0, 48)
            .Select(i => DiasSemana.Hora(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(30 * i))))
            .Select(hora => new SelectListItem(hora, hora));

    public static bool TryParseHora(string? texto, out TimeOnly hora) =>
        TimeOnly.TryParseExact(texto, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out hora);
}
