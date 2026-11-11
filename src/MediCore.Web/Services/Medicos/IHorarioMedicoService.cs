using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Medicos;

public record BloqueHorario(int Id, DayOfWeek Dia, TimeOnly Inicio, TimeOnly Fin);

/// <summary>
/// Horario de atención semanal de cada médico (RF-07). Cada bloque empieza y termina en punto o y media
/// (igual que las citas, que duran 30 minutos). Un día puede tener varios bloques si no se empalman.
/// </summary>
public interface IHorarioMedicoService
{
    /// <summary>Bloques del médico ordenados de lunes a domingo y, dentro del día, por hora de inicio.</summary>
    Task<IReadOnlyList<BloqueHorario>> ListarAsync(int medicoId, CancellationToken cancellationToken = default);

    Task<Resultado> AgregarAsync(int medicoId, DayOfWeek dia, TimeOnly inicio, TimeOnly fin);

    /// <summary>Elimina un bloque. Solo si pertenece al médico indicado.</summary>
    Task<Resultado> EliminarAsync(int medicoId, int bloqueId);
}
