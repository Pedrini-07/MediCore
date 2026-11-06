using System.ComponentModel.DataAnnotations;

namespace MediCore.Web.ViewModels.Account;

/// <summary>
/// Datos del formulario de inicio de sesión. Es un "ViewModel": solo lleva lo que la pantalla necesita,
/// sin exponer la entidad ApplicationUser completa.
/// </summary>
public class LoginViewModel
{
    [Required(ErrorMessage = "Ingresa tu correo electrónico.")]
    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    [StringLength(256, ErrorMessage = "El correo es demasiado largo.")]
    [Display(Name = "Correo electrónico")]
    public string Correo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa tu contraseña.")]
    [StringLength(128, ErrorMessage = "La contraseña es demasiado larga.")]
    [DataType(DataType.Password)]
    [Display(Name = "Contraseña")]
    public string Contrasena { get; set; } = string.Empty;

    /// <summary>Página a la que volver tras iniciar sesión (la que el usuario intentaba abrir).</summary>
    public string? ReturnUrl { get; set; }
}
