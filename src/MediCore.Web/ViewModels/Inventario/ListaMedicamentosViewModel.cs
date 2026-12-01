using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Inventario;

namespace MediCore.Web.ViewModels.Inventario;

public class ListaMedicamentosViewModel
{
    public required Paginado<MedicamentoResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivos { get; init; }
}
