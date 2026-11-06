namespace MediCore.Web.Services.Auditoria;

public interface IAuditService
{
    /// <summary>
    /// Registra una acción crítica (RF-34): usuario, acción, entidad, fecha y detalle.
    /// </summary>
    /// <param name="usuarioId">Quién la hizo; nulo si no hay usuario identificado.</param>
    /// <param name="accion">Código de la acción (ver <see cref="AccionesAuditoria"/>).</param>
    /// <param name="entidad">Tipo de dato afectado, por ejemplo "Cita".</param>
    /// <param name="entidadId">Identificador del dato afectado.</param>
    /// <param name="detalle">Descripción breve. Sin datos clínicos innecesarios (RNF-03).</param>
    Task RegistrarAsync(
        string? usuarioId,
        string accion,
        string entidad,
        string? entidadId = null,
        string? detalle = null,
        CancellationToken cancellationToken = default);
}
