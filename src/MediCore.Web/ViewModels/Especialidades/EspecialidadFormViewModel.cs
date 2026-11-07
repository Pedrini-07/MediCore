using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Especialidades;

/// <summary>Sirve para crear (Id = 0) y para renombrar una especialidad.</summary>
public class EspecialidadFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Ingresa el nombre de la especialidad.")]
    [StringLength(EspecialidadConfiguration.LongitudMaximaNombre, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre")]
    public string Nombre { get; set; } = string.Empty;
}
