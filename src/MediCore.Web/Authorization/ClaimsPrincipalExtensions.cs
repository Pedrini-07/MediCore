using System.Security.Claims;

namespace MediCore.Web.Authorization;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Id del usuario que tiene la sesión abierta. Se usa en el controlador: User.ObtenerIdUsuario().</summary>
    public static string ObtenerIdUsuario(this ClaimsPrincipal usuario) =>
        usuario.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("No hay un usuario con sesión iniciada.");

    /// <summary>
    /// ¿Tiene la persona alguno de estos roles? Acepta el mismo texto que [Authorize(Roles = ...)] (roles separados por comas),
    /// por ejemplo <see cref="GruposDeRoles.ConsultaPacientes"/>. Así el menú y las pantallas usan exactamente la misma lista que los controladores.
    /// Ocultar algo con esto NO protege nada: cada controlador valida el rol por su cuenta.
    /// </summary>
    public static bool EstaEnAlgunRol(this ClaimsPrincipal usuario, string rolesSeparadosPorComas) =>
        rolesSeparadosPorComas
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(usuario.IsInRole);
}
