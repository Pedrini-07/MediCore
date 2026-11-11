using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Pacientes;

namespace MediCore.Web.ViewModels.Pacientes;

public class ListaPacientesViewModel
{
    public required Paginado<PacienteResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivos { get; init; }

    /// <summary>
    /// Cuántos pacientes dados de baja que coinciden con la búsqueda NO se están mostrando. Es cero cuando la lista ya los incluye.
    /// Sirve para avisar que "desaparecieron" por el filtro y no porque se perdieran.
    /// </summary>
    public int DadosDeBajaOcultos { get; init; }
}
