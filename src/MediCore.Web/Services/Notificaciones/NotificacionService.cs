using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;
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

    public Task<int> ContarSinLeerAsync(string usuarioId, CancellationToken cancellationToken = default) =>
        db.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId && !n.Leida, cancellationToken);

    public async Task<Paginado<NotificacionResumen>> ListarAsync(
        string usuarioId, bool soloSinLeer, int pagina, CancellationToken cancellationToken = default)
    {
        // Siempre se filtra por el destinatario: nadie puede ver la bandeja de otra persona.
        var consulta = db.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioDestinoId == usuarioId);

        if (soloSinLeer)
        {
            consulta = consulta.Where(n => !n.Leida);
        }

        // El Id desempata las que se crearon en el mismo instante, para que las páginas sean estables.
        return await consulta
            .OrderByDescending(n => n.Fecha)
            .ThenByDescending(n => n.Id)
            .Select(n => new NotificacionResumen(n.Id, n.Tipo, n.Mensaje, n.Fecha, n.Leida))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);
    }

    public async Task<Resultado> MarcarLeidaAsync(long notificacionId, string usuarioId, CancellationToken cancellationToken = default)
    {
        // Se busca por Id Y por destinatario: una persona no puede tocar las notificaciones de otra aunque conozca su número.
        var notificacion = await db.Notificaciones
            .FirstOrDefaultAsync(n => n.Id == notificacionId && n.UsuarioDestinoId == usuarioId, cancellationToken);

        if (notificacion is null)
        {
            return Resultado.Falla("La notificación no existe.");
        }

        if (!notificacion.Leida)
        {
            notificacion.Leida = true;
            await db.SaveChangesAsync(cancellationToken);
        }

        return Resultado.Ok();
    }

    public Task<int> MarcarTodasLeidasAsync(string usuarioId, CancellationToken cancellationToken = default) =>
        db.Notificaciones
            .Where(n => n.UsuarioDestinoId == usuarioId && !n.Leida)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.Leida, true), cancellationToken);
}
