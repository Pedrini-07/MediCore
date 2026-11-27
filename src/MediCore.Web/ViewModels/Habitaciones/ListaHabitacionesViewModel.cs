using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;

namespace MediCore.Web.ViewModels.Habitaciones;

public class ListaHabitacionesViewModel
{
    public required Paginado<HabitacionResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    public bool IncluirInactivas { get; init; }
}
