using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Catalogos;

public record EspecialidadResumen(int Id, string Nombre, bool Activa);

/// <summary>Catálogo de especialidades (RF-06).</summary>
public interface IEspecialidadService
{
    /// <summary>Lista ordenada por nombre. Por defecto solo las activas; <paramref name="busqueda"/> filtra por parte del nombre.</summary>
    Task<Paginado<EspecialidadResumen>> ListarAsync(
        string? busqueda, bool incluirInactivas, int pagina, CancellationToken cancellationToken = default);

    Task<EspecialidadResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    Task<Resultado> CrearAsync(string nombre, CancellationToken cancellationToken = default);

    Task<Resultado> RenombrarAsync(int id, string nombre, CancellationToken cancellationToken = default);

    /// <summary>Activa o desactiva (baja lógica) una especialidad y lo deja en la auditoría.</summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activa, string actorId, CancellationToken cancellationToken = default);
}
