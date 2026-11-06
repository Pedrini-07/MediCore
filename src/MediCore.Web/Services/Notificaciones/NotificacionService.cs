using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Notificaciones;

public class NotificacionService(AppDbContext db, TimeProvider reloj) : INotificacionService
{
    public async Task<bool> CrearAsync(
        string usuarioDestinoId,
        string tipo,
        string mensaje,
        string? claveDeduplicacion = null,
        string? entidadTipo = null,
        string? entidadId = null,
        CancellationToken cancellationToken = default)
    {
        // Primera línea de defensa (RN-06): revisar si ya hay una igual sin leer.
        // La segunda línea es el índice único filtrado de la tabla Notificaciones.
        // Pendiente para la etapa de alertas: si dos procesos compiten exactamente al mismo tiempo, el segundo
        // recibiría un error de la base de datos; se tratará cuando exista el proceso en segundo plano.
        if (claveDeduplicacion is not null)
        {
            var yaExiste = await db.Notificaciones.AnyAsync(
                n => n.UsuarioDestinoId == usuarioDestinoId
                     && n.ClaveDeduplicacion == claveDeduplicacion
                     && !n.Leida,
                cancellationToken);

            if (yaExiste)
            {
                return false;
            }
        }

        db.Notificaciones.Add(new Notificacion
        {
            UsuarioDestinoId = usuarioDestinoId,
            Tipo = tipo,
            Mensaje = mensaje,
            Fecha = reloj.GetLocalNow().DateTime,
            Leida = false,
            ClaveDeduplicacion = claveDeduplicacion,
            EntidadTipo = entidadTipo,
            EntidadId = entidadId,
        });

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
