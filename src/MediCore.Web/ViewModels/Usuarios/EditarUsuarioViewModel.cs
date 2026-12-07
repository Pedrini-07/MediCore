using System.ComponentModel.DataAnnotations;
using MediCore.Web.Authorization;
using MediCore.Web.Data.Configurations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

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

    /// <summary>
    /// Los roles que se ofrecen en la lista desplegable (los seis del sistema y los personalizados, T-49). NO se reciben del navegador:
    /// el controlador los vuelve a leer de la base de datos cada vez que dibuja el formulario.
    /// </summary>
    [BindNever]
    public IReadOnlyList<string> RolesDisponibles { get; set; } = [];

    /// <summary>Los roles para el &lt;select&gt;: el valor es el nombre guardado, el texto es el nombre con acentos.</summary>
    public IEnumerable<SelectListItem> OpcionesDeRol() =>
        RolesDisponibles.Select(rol => new SelectListItem(Roles.NombreVisible(rol), rol));
}
