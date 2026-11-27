using MediCore.Web.Domain.Entities;

namespace MediCore.Web.Services.Citas;

/// <summary>
/// Reglas de tiempo compartidas por la agenda y los horarios de los médicos. Están en un solo lugar para que
/// "una cita dura 30 minutos" no se escriba en tres sitios distintos.
/// </summary>
public static class Agenda
{
    /// <summary>Duración de una cita (valor por defecto aprobado, docs/decisiones.md sección 4). Los horarios y las citas se miden en esta cuadrícula.</summary>
    public const int MinutosPorCita = 30;

    /// <summary>¿La hora cae justo en la cuadrícula de la agenda (en punto o y media, sin segundos)?</summary>
    public static bool EstaEnLaCuadricula(DateTime hora) =>
        hora.Second == 0 && hora.Millisecond == 0 && hora.Minute % MinutosPorCita == 0;

    /// <summary>Citas que todavía no ocurren y siguen en pie: programadas con inicio de este momento en adelante.</summary>
    public static IQueryable<Cita> Futuras(this IQueryable<Cita> citas, DateTime ahora) =>
        citas.Where(c => c.Estado == EstadoCita.Programada && c.Inicio >= ahora);

    /// <summary>"1 cita programada a futuro" / "3 citas programadas a futuro", para los mensajes de baja bloqueada.</summary>
    public static string DescribirFuturas(int cantidad) =>
        cantidad == 1 ? "1 cita programada a futuro" : $"{cantidad} citas programadas a futuro";
}
