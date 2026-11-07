namespace MediCore.Web.ViewModels.Comunes;

/// <summary>
/// Datos de la vista parcial _Paginacion. <see cref="Filtros"/> son los parámetros de búsqueda que deben
/// conservarse al cambiar de página (por ejemplo "busqueda").
/// </summary>
public record PaginacionViewModel(
    int Pagina,
    int TotalPaginas,
    int Total,
    string Accion,
    IReadOnlyDictionary<string, string> Filtros);
