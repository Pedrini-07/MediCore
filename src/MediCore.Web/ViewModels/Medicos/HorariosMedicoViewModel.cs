using MediCore.Web.Services.Medicos;

namespace MediCore.Web.ViewModels.Medicos;

/// <summary>Datos para dibujar la pantalla del horario semanal de un médico.</summary>
public class HorariosMedicoViewModel
{
    public required MedicoResumen Medico { get; init; }

    public required IReadOnlyList<BloqueHorario> Bloques { get; init; }

    /// <summary>Solo el Administrador agrega y elimina bloques; los demás roles únicamente consultan.</summary>
    public bool PuedeModificar { get; init; }
}
