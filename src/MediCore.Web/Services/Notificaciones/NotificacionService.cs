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
        // La segunda línea es el índice único filtrado de la tabla Notificaciones: si dos procesos compiten exactamente al mismo
        // tiempo (el segundo pasa esta revisión antes de que el primero guarde), la base de datos rechaza al segundo. Eso no es un
        // error: significa que la notificación ya existe, así que se responde "no se creó", igual que en la primera línea.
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

        var notificacion = new Notificacion
        {
            UsuarioDestinoId = usuarioDestinoId,
            Tipo = tipo,
            Mensaje = mensaje,
            Fecha = reloj.GetLocalNow().DateTime,
            Leida = false,
            ClaveDeduplicacion = claveDeduplicacion,
            EntidadTipo = entidadTipo,
            EntidadId = entidadId,
        };
        db.Notificaciones.Add(notificacion);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception excepcion) when (claveDeduplicacion is not null && Concurrencia.EsClaveDuplicada(excepcion))
        {
            // Solo se atiende el duplicado (2601/2627); un bloqueo mutuo (1205) sigue saliendo como error porque, si quien nos llamó
            // tiene una transacción abierta, ya fue deshecha. La fila rechazada se olvida para que, si este contexto se sigue usando
            // (el proceso de alertas crea muchas), no intente guardarla otra vez en la siguiente llamada.
            db.Entry(notificacion).State = EntityState.Detached;
            return false;
        }
    }

    public Task<int> ContarSinLeerAsync(string usuarioId, CancellationToken cancellationToken = default) =>
        db.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId && !n.Leida && !n.Descartada, cancellationToken);

    public async Task<Paginado<NotificacionResumen>> ListarAsync(
        string usuarioId, bool soloSinLeer, int pagina, CancellationToken cancellationToken = default)
    {
        // Siempre se filtra por el destinatario: nadie puede ver la bandeja de otra persona. Las descartadas ya no se muestran.
        var consulta = db.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioDestinoId == usuarioId && !n.Descartada);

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
            .FirstOrDefaultAsync(n => n.Id == notificacionId && n.UsuarioDestinoId == usuarioId && !n.Descartada, cancellationToken);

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
            .Where(n => n.UsuarioDestinoId == usuarioId && !n.Leida && !n.Descartada)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.Leida, true), cancellationToken);

    public async Task<Resultado> DescartarAsync(long notificacionId, string usuarioId, CancellationToken cancellationToken = default)
    {
        // Igual que al marcar como leída: se busca por Id Y por destinatario, así nadie descarta las de otra persona.
        var notificacion = await db.Notificaciones
            .FirstOrDefaultAsync(n => n.Id == notificacionId && n.UsuarioDestinoId == usuarioId && !n.Descartada, cancellationToken);

        if (notificacion is null)
        {
            return Resultado.Falla("La notificación no existe.");
        }

        // Baja lógica: la fila se queda (la deduplicación RN-06 y los avisos de inventario dependen de recordarla).
        notificacion.Descartada = true;
        await db.SaveChangesAsync(cancellationToken);

        return Resultado.Ok();
    }
}
