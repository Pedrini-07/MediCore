using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Comunes;

/// <summary>Una página de resultados más los datos para dibujar la paginación (RNF-06: listados con paginación).</summary>
public sealed record Paginado<T>(IReadOnlyList<T> Elementos, int Pagina, int TamanoPagina, int Total)
{
    public int TotalPaginas => Math.Max(1, (int)Math.Ceiling(Total / (double)TamanoPagina));

    /// <summary>Convierte cada elemento (por ejemplo, de una fila de base de datos a un resumen) conservando la paginación.</summary>
    public Paginado<TDestino> Convertir<TDestino>(Func<T, TDestino> conversion) =>
        new(Elementos.Select(conversion).ToList(), Pagina, TamanoPagina, Total);
}

public static class PaginadoExtensions
{
    public const int TamanoPaginaPorDefecto = 10;
    private const int TamanoPaginaMaximo = 100;

    /// <summary>
    /// Toma solo una página de una consulta. La consulta debe venir ya ordenada (OrderBy); si no, la base de datos
    /// no garantiza que las páginas sean consistentes. Una página fuera de rango se ajusta a la primera o a la última.
    /// </summary>
    public static async Task<Paginado<T>> PaginarAsync<T>(
        this IQueryable<T> consulta,
        int pagina,
        int tamanoPagina = TamanoPaginaPorDefecto,
        CancellationToken cancellationToken = default)
    {
        tamanoPagina = Math.Clamp(tamanoPagina, 1, TamanoPaginaMaximo);

        var total = await consulta.CountAsync(cancellationToken);
        var totalPaginas = Math.Max(1, (int)Math.Ceiling(total / (double)tamanoPagina));
        pagina = Math.Clamp(pagina, 1, totalPaginas);

        var elementos = await consulta
            .Skip((pagina - 1) * tamanoPagina)
            .Take(tamanoPagina)
            .ToListAsync(cancellationToken);

        return new Paginado<T>(elementos, pagina, tamanoPagina, total);
    }
}
