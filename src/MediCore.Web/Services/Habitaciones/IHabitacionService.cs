using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Habitaciones;

/// <summary>
/// Una habitación en la lista. <see cref="TipoTexto"/> es el nombre de su tipo, tal como se lee en pantalla.
/// <see cref="CamasEnServicio"/> cuenta las camas activas de una habitación activa.
/// </summary>
public record HabitacionResumen(int Id, string Codigo, int TipoHabitacionId, string TipoTexto, bool Activa, int TotalCamas, int CamasEnServicio);

/// <summary>Una cama dentro del detalle de su habitación. <see cref="Activa"/> es la de la cama; <see cref="Ocupada"/>, si tiene un paciente hospitalizado.</summary>
public record CamaDeHabitacion(int Id, string Codigo, bool Activa, bool Ocupada);

/// <summary>Una habitación con todas sus camas, para la pantalla de administración.</summary>
public record DetalleDeHabitacion(int Id, string Codigo, int TipoHabitacionId, string TipoTexto, bool Activa, IReadOnlyList<CamaDeHabitacion> Camas)
{
    /// <summary>El estado de una de sus camas: una habitación dada de baja deja todas sus camas fuera de servicio.</summary>
    public EstadoDeCama EstadoDe(CamaDeHabitacion cama) => DescripcionDeCama.Estado(cama.Ocupada, Activa && cama.Activa);
}

/// <summary>Lo que se edita de una cama: solo su código (la cama no cambia de habitación).</summary>
public record CamaParaEditar(int Id, int HabitacionId, string HabitacionCodigo, string Codigo);

/// <summary>Datos para crear o editar una habitación. El servicio los limpia y valida; no confía en el formulario.</summary>
public record DatosHabitacion(string Codigo, int TipoHabitacionId);

/// <summary>Administración de habitaciones y camas (RF-17). Solo el Administrador las modifica; las bajas se auditan (RF-34).</summary>
public interface IHabitacionService
{
    /// <summary>Lista ordenada por código. Por defecto solo las activas; <paramref name="busqueda"/> filtra por parte del código.</summary>
    Task<Paginado<HabitacionResumen>> ListarAsync(
        string? busqueda, bool incluirInactivas, int pagina, CancellationToken cancellationToken = default);

    Task<DetalleDeHabitacion?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Crea una habitación activa, sin camas. El código no puede repetirse y el tipo debe existir y estar activo.</summary>
    Task<Resultado> CrearAsync(DatosHabitacion datos, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cambia el código y el tipo de una habitación (también si está de baja). Si el tipo no cambia, no importa que esté dado de baja;
    /// si cambia, el nuevo debe estar activo.
    /// </summary>
    Task<Resultado> ActualizarAsync(int id, DatosHabitacion datos, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de baja (baja lógica) o reactiva una habitación y lo deja en la auditoría. No se puede dar de baja una habitación con
    /// pacientes hospitalizados: primero se registra su egreso.
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activa, string actorId, CancellationToken cancellationToken = default);

    /// <summary>Agrega una cama en servicio a la habitación. El código no puede repetirse dentro de esa habitación.</summary>
    Task<Resultado> AgregarCamaAsync(int habitacionId, string codigo, CancellationToken cancellationToken = default);

    Task<CamaParaEditar?> ObtenerCamaAsync(int camaId, CancellationToken cancellationToken = default);

    Task<Resultado> RenombrarCamaAsync(int camaId, string codigo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saca una cama de servicio (<paramref name="activa"/> = false) o la vuelve a poner, y lo deja en la auditoría. No se puede sacar de
    /// servicio una cama con un paciente hospitalizado: primero se registra su egreso.
    /// </summary>
    Task<Resultado> CambiarEstadoDeCamaAsync(int camaId, bool activa, string actorId, CancellationToken cancellationToken = default);
}
