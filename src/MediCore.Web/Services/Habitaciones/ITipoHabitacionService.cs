using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Habitaciones;

/// <summary>Un tipo de habitación. <see cref="HabitacionesActivas"/> cuenta las habitaciones activas que lo usan hoy.</summary>
public record TipoHabitacionResumen(int Id, string Nombre, bool Activo, int HabitacionesActivas);

/// <summary>Catálogo de tipos de habitación (RF-17, T-49). Solo el Administrador lo modifica; las bajas se auditan (RF-34).</summary>
public interface ITipoHabitacionService
{
    /// <summary>Lista ordenada por nombre. Por defecto solo los activos; <paramref name="busqueda"/> filtra por parte del nombre.</summary>
    Task<Paginado<TipoHabitacionResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default);

    Task<TipoHabitacionResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Todos los tipos activos ordenados por nombre, para llenar la lista desplegable de una habitación.
    /// <paramref name="incluirIds"/> agrega además esos tipos aunque estén dados de baja (por ejemplo el que ya tiene la habitación que se edita).
    /// </summary>
    Task<IReadOnlyList<TipoHabitacionResumen>> ListarActivosAsync(
        IReadOnlyCollection<int>? incluirIds = null, CancellationToken cancellationToken = default);

    /// <summary>Crea un tipo activo. El nombre no puede repetirse.</summary>
    Task<Resultado> CrearAsync(string nombre, CancellationToken cancellationToken = default);

    /// <summary>Cambia el nombre de un tipo (también si está de baja). Las habitaciones que lo usan pasan a verse con el nombre nuevo.</summary>
    Task<Resultado> RenombrarAsync(int id, string nombre, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de baja (baja lógica) o reactiva un tipo y lo deja en la auditoría.
    /// No se puede dar de baja un tipo que usen habitaciones activas: antes hay que cambiarles el tipo o darlas de baja.
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId, CancellationToken cancellationToken = default);
}
