using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Inventario;

/// <summary>
/// Catálogo de medicamentos y sus existencias (RF-22, RF-25). Las existencias nunca se guardan: se calculan sumando los movimientos de
/// cada lote. Solo Farmacia modifica el catálogo; el Administrador lo consulta (sección 3 de docs/decisiones.md).
/// </summary>
public interface IMedicamentoService
{
    /// <summary>Lista ordenada por nombre con sus existencias. Por defecto solo los activos; <paramref name="busqueda"/> filtra por parte del nombre.</summary>
    Task<Paginado<MedicamentoResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default);

    /// <summary>
    /// Un medicamento con sus lotes con unidades (o todos, si <paramref name="incluirAgotados"/>) y el historial de movimientos paginado
    /// (el más reciente primero). Nulo si no existe.
    /// </summary>
    Task<DetalleDeMedicamento?> ObtenerAsync(
        int id, int paginaMovimientos, bool incluirAgotados, CancellationToken cancellationToken = default);

    /// <summary>Crea un medicamento activo. El nombre no puede repetirse.</summary>
    Task<Resultado> CrearAsync(DatosMedicamento datos, CancellationToken cancellationToken = default);

    /// <summary>Cambia el nombre y el stock mínimo (también si está dado de baja).</summary>
    Task<Resultado> ActualizarAsync(int id, DatosMedicamento datos, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de baja (baja lógica) o reactiva un medicamento y lo deja en la auditoría. No se puede dar de baja uno con unidades en existencia,
    /// vencidas o no: primero se descartan con un ajuste.
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId, CancellationToken cancellationToken = default);
}
