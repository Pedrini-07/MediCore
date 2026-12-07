using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Habitaciones;

/// <summary>Sirve para crear (Id = 0) y para renombrar un tipo de habitación.</summary>
public class TipoHabitacionFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Ingresa el nombre del tipo de habitación.")]
    [StringLength(TipoHabitacionConfiguration.LongitudMaximaNombre, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre")]
    public string Nombre { get; set; } = string.Empty;
}
