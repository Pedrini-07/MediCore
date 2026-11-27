using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Pacientes;

namespace MediCore.Web.ViewModels.Hospitalizaciones;

/// <summary>Pantalla de ingreso: ya se eligió la cama en el tablero; aquí se busca y elige al paciente.</summary>
public class IngresarViewModel
{
    public required CamaParaIngresar Cama { get; init; }

    public string? Busqueda { get; init; }

    /// <summary>Pacientes activos que coinciden con la búsqueda (los dados de baja no pueden ingresar).</summary>
    public required Paginado<PacienteResumen> Pacientes { get; init; }
}
