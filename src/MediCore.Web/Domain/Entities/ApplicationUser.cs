using Microsoft.AspNetCore.Identity;

namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Usuario del sistema. Extiende IdentityUser (que ya trae correo, hash de contraseña, bloqueo, etc.)
/// con los datos propios de MediCore.
/// </summary>
public class ApplicationUser : IdentityUser
{
    public string NombreCompleto { get; set; } = string.Empty;

    /// <summary>
    /// Baja lógica (RF-03): un usuario inactivo conserva su historial pero no puede iniciar sesión.
    /// </summary>
    public bool Activo { get; set; } = true;
}
