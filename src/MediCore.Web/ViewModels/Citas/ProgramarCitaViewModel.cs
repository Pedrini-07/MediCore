using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Medicos;
using MediCore.Web.Services.Pacientes;

namespace MediCore.Web.ViewModels.Citas;

/// <summary>Segundo paso de programar una cita: ya se eligió médico y hora en el calendario; falta elegir al paciente.</summary>
public class ProgramarCitaViewModel
{
    public required MedicoResumen Medico { get; init; }

    public required DateTime Inicio { get; init; }

    public string? Busqueda { get; init; }

    /// <summary>Pacientes activos que coinciden con la búsqueda (los dados de baja no pueden recibir citas).</summary>
    public required Paginado<PacienteResumen> Pacientes { get; init; }
}
