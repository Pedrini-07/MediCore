using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediCore.Web.ViewModels.Habitaciones;

/// <summary>Cambiar el código de una cama. La cama no cambia de habitación; por eso los datos de la habitación solo se muestran.</summary>
public class EditarCamaViewModel
{
    public int Id { get; set; }

    [BindNever]
    public int HabitacionId { get; set; }

    [BindNever]
    public string HabitacionCodigo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa el código de la cama.")]
    [StringLength(CamaConfiguration.LongitudMaximaCodigo, ErrorMessage = "El código es demasiado largo.")]
    [Display(Name = "Código de la cama")]
    public string Codigo { get; set; } = string.Empty;
}
