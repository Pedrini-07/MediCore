using System.Security.Claims;

namespace MediCore.Web.Authorization;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Id del usuario que tiene la sesión abierta. Se usa en el controlador: User.ObtenerIdUsuario().</summary>
    public static string ObtenerIdUsuario(this ClaimsPrincipal usuario) =>
        usuario.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("No hay un usuario con sesión iniciada.");
}
