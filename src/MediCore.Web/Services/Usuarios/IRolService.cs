using MediCore.Web.Authorization;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Usuarios;

/// <summary>
/// Un rol y cuántos usuarios lo tienen. <see cref="EsDelSistema"/> es verdadero para los seis roles de la matriz de permisos (RN-07):
/// esos no se renombran ni se eliminan, porque el código decide qué puede hacer cada uno POR SU NOMBRE.
/// </summary>
public record RolResumen(string Id, string Nombre, bool EsDelSistema, int Usuarios)
{
    /// <summary>El nombre con acentos para la pantalla ("Médico"). Para un rol personalizado es el mismo nombre.</summary>
    public string NombreVisible => Roles.NombreVisible(Nombre);
}

/// <summary>
/// Administración de roles (T-49): el Administrador puede agregar, renombrar y eliminar roles PERSONALIZADOS desde la pantalla de usuarios.
/// Un rol personalizado se puede asignar a un usuario, pero NO da permisos por sí mismo: la matriz de permisos (RN-07) está escrita en el
/// código para los seis roles del sistema. Todas las operaciones se auditan (RF-34).
/// </summary>
public interface IRolService
{
    /// <summary>Todos los roles: primero los seis del sistema (en su orden de siempre) y después los personalizados, por nombre.</summary>
    Task<IReadOnlyList<RolResumen>> ListarAsync(CancellationToken cancellationToken = default);

    /// <summary>Los nombres de todos los roles, en el mismo orden que <see cref="ListarAsync"/>, para llenar listas desplegables.</summary>
    Task<IReadOnlyList<string>> ListarNombresAsync(CancellationToken cancellationToken = default);

    Task<RolResumen?> ObtenerAsync(string? id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Crea un rol personalizado. El nombre no puede repetirse (sin distinguir mayúsculas ni acentos: «Médico» choca con «Medico») y hay
    /// un máximo de roles personalizados.
    /// </summary>
    Task<Resultado> CrearAsync(string nombre, string actorId, CancellationToken cancellationToken = default);

    /// <summary>Cambia el nombre de un rol personalizado. Los seis roles del sistema no se pueden renombrar.</summary>
    Task<Resultado> RenombrarAsync(string? id, string nombre, string actorId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Elimina un rol personalizado. No se puede si algún usuario lo tiene (primero hay que cambiarle el rol) ni con los seis roles del sistema.
    /// </summary>
    Task<Resultado> EliminarAsync(string? id, string actorId, CancellationToken cancellationToken = default);
}
