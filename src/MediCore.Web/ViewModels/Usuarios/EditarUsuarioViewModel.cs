using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Usuarios;

public class EditarUsuarioViewModel
{
    [Required]
    public string Id { get; set; } = string.Empty;

    /// <summary>Solo se muestra; el correo no se puede cambiar.</summary>
    [Display(Name = "Correo electrónico")]
    public string Correo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa el nombre completo.")]
    [StringLength(ApplicationUserConfiguration.LongitudMaximaNombreCompleto, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre completo")]
    public string NombreCompleto { get; set; } = string.Empty;

    [Required(ErrorMessage = "Selecciona un rol.")]
    [Display(Name = "Rol")]
    public string Rol { get; set; } = string.Empty;

    /// <summary>Solo para dibujar la pantalla: nadie puede cambiar su propio rol. El servidor lo recalcula en cada petición.</summary>
    public bool EsUsuarioActual { get; set; }
}
