using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Services.Habitaciones;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediCore.Web.ViewModels.Habitaciones;

/// <summary>Sirve para crear (Id = 0) y para editar los datos de una habitación: su código y su tipo.</summary>
public class HabitacionFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Ingresa el código de la habitación.")]
    [StringLength(HabitacionConfiguration.LongitudMaximaCodigo, ErrorMessage = "El código es demasiado largo.")]
    [Display(Name = "Código")]
    public string Codigo { get; set; } = string.Empty;

    /// <summary>El tipo elegido (tabla TiposHabitacion). 0 significa "todavía no eligió".</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Elige un tipo de habitación.")]
    [Display(Name = "Tipo")]
    public int TipoHabitacionId { get; set; }

    /// <summary>
    /// Los tipos que se ofrecen en la lista desplegable. NO se reciben del navegador: el controlador los vuelve a leer de la base de datos
    /// cada vez que dibuja el formulario.
    /// </summary>
    [BindNever]
    public IReadOnlyList<TipoHabitacionResumen> Tipos { get; set; } = [];

    /// <summary>Los tipos para el &lt;select&gt;: el valor es el Id del tipo y el texto es su nombre ("Cuidados intensivos").</summary>
    public IEnumerable<SelectListItem> OpcionesDeTipo() =>
        Tipos.Select(tipo => new SelectListItem(tipo.Activo ? tipo.Nombre : $"{tipo.Nombre} (de baja)", tipo.Id.ToString()));
}
