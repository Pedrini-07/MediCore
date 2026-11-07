using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.ViewModels.Especialidades;

public class ListaEspecialidadesViewModel
{
    public required Paginado<EspecialidadResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivas { get; init; }
}
