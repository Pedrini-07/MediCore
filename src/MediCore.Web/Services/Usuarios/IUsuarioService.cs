using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Usuarios;

public record UsuarioResumen(string Id, string NombreCompleto, string Correo, string Rol, bool Activo);

/// <summary>Datos para crear un usuario. La contraseña inicial la define el administrador (decisión T-07).</summary>
public record NuevoUsuario(string NombreCompleto, string Correo, string Rol, string Contrasena);

/// <summary>Lo que se puede editar de un usuario existente: su nombre y su rol. El correo no cambia.</summary>
public record EdicionUsuario(string Id, string NombreCompleto, string Rol);

/// <summary>Gestión de usuarios y roles (RF-02, RF-03). Todas las operaciones de escritura se auditan (RF-34).</summary>
public interface IUsuarioService
{
    /// <summary>Lista ordenada por nombre; <paramref name="busqueda"/> filtra por parte del nombre o del correo.</summary>
    Task<Paginado<UsuarioResumen>> ListarAsync(string? busqueda, int pagina, CancellationToken cancellationToken = default);

    Task<UsuarioResumen?> ObtenerAsync(string? id);

    /// <param name="actorId">Administrador que realiza la operación (queda en la auditoría).</param>
    Task<Resultado> CrearAsync(NuevoUsuario datos, string actorId);

    /// <summary>Cambia nombre y rol. Nadie puede cambiar su propio rol.</summary>
    Task<Resultado> EditarAsync(EdicionUsuario datos, string actorId);

    /// <summary>
    /// Activa o desactiva un usuario. Al desactivarlo su sesión abierta deja de funcionar en la siguiente petición.
    /// Nadie puede desactivarse a sí mismo.
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(string? id, bool activo, string actorId);
}
