using System.ComponentModel.DataAnnotations;
using MediCore.Web.Services.Usuarios;

namespace MediCore.Web.ViewModels.Usuarios;

/// <summary>Cambiar el nombre de un rol personalizado.</summary>
public class RolFormViewModel
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa el nombre del rol.")]
    [StringLength(RolService.LongitudMaximaNombre, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre del rol")]
    public string Nombre { get; set; } = string.Empty;
}
