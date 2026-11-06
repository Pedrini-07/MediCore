using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;

namespace MediCore.Web.Services.Auditoria;

public class AuditService(AppDbContext db, TimeProvider reloj) : IAuditService
{
    // Debe coincidir con el largo definido en RegistroAuditoriaConfiguration.
    private const int LongitudMaximaDetalle = 2000;

    public async Task RegistrarAsync(
        string? usuarioId,
        string accion,
        string entidad,
        string? entidadId = null,
        string? detalle = null,
        CancellationToken cancellationToken = default)
    {
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            UsuarioId = usuarioId,
            Accion = accion,
            Entidad = entidad,
            EntidadId = entidadId,
            Fecha = reloj.GetLocalNow().DateTime,
            // Un detalle demasiado largo no debe hacer fallar la operación que se está auditando.
            Detalle = detalle is { Length: > LongitudMaximaDetalle } ? detalle[..LongitudMaximaDetalle] : detalle,
        });

        // Si quien llama está dentro de una transacción explícita (RNF-05), este guardado forma parte de ella:
        // la acción y su registro de auditoría se confirman o se deshacen juntos.
        await db.SaveChangesAsync(cancellationToken);
    }
}
