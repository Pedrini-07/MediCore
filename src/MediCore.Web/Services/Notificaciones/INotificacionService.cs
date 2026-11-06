namespace MediCore.Web.Services.Notificaciones;

public interface INotificacionService
{
    /// <summary>
    /// Crea una notificación interna para un usuario.
    /// Si se indica <paramref name="claveDeduplicacion"/> y ese usuario ya tiene una notificación SIN LEER con la
    /// misma clave, no crea otra y devuelve <c>false</c> (RN-06). Devuelve <c>true</c> si la creó.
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
}
