using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Medicos;

namespace MediCore.Web.ViewModels.Medicos;

public class ListaMedicosViewModel
{
    public required Paginado<MedicoResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivos { get; init; }

    /// <summary>
    /// Cuántos médicos dados de baja NO se están mostrando. Es cero cuando la lista ya los incluye.
    /// Sirve para avisar que "desaparecieron" por el filtro y no porque se perdieran.
    /// </summary>
    public int DadosDeBajaOcultos { get; init; }
}
