using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;

namespace MediCore.Web.ViewModels.Habitaciones;

public class ListaTiposHabitacionViewModel
{
    public required Paginado<TipoHabitacionResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivos { get; init; }
}
