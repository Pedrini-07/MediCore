using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Notificaciones;

/// <summary>Una notificación tal como la ve su destinatario en la bandeja.</summary>
public record NotificacionResumen(long Id, string Tipo, string Mensaje, DateTime Fecha, bool Leida);

public interface INotificacionService
{
    /// <summary>
    /// Crea una notificación interna para un usuario.
    /// Si se indica <paramref name="claveDeduplicacion"/> y ese usuario ya tiene una notificación SIN LEER con la
    /// misma clave, no crea otra y devuelve <c>false</c> (RN-06). Devuelve <c>true</c> si la creó.
    /// También devuelve <c>false</c> si otro proceso la creó justo al mismo tiempo (lo rechaza el índice único de la base de datos).
    /// El mensaje no debe contener datos clínicos innecesarios (RNF-03).
    /// </summary>
    Task<bool> CrearAsync(
        string usuarioDestinoId,
        string tipo,
        string mensaje,
        string? claveDeduplicacion = null,
        string? entidadTipo = null,
        string? entidadId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Cuántas notificaciones sin leer tiene el usuario (para el contador del menú). Las descartadas no cuentan.</summary>
    Task<int> ContarSinLeerAsync(string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// La bandeja del usuario, de la más reciente a la más antigua (RF-30). Solo trae las SUYAS y no las que ya descartó.
    /// Con <paramref name="soloSinLeer"/> se omiten las que ya marcó como leídas.
    /// </summary>
    Task<Paginado<NotificacionResumen>> ListarAsync(
        string usuarioId, bool soloSinLeer, int pagina, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marca una notificación como leída. Solo funciona con las del propio usuario: pedir la de otra persona
    /// responde igual que si no existiera. Marcar una que ya estaba leída no es un error.
    /// </summary>
    Task<Resultado> MarcarLeidaAsync(long notificacionId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>Marca como leídas todas las notificaciones pendientes del usuario (sin contar las descartadas) y dice cuántas eran.</summary>
    Task<int> MarcarTodasLeidasAsync(string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Descarta (baja lógica) una notificación: desaparece de la bandeja del usuario, pero la fila se conserva (ver
    /// <c>Notificacion.Descartada</c>). Solo funciona con las del propio usuario: pedir la de otra persona responde igual que si no
    /// existiera. Descartar una que ya estaba descartada responde que no existe, porque para el usuario ya no está.
    /// </summary>
    Task<Resultado> DescartarAsync(long notificacionId, string usuarioId, CancellationToken cancellationToken = default);
}
