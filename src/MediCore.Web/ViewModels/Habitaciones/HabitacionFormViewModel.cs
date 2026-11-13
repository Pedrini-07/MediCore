using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Habitaciones;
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

    [Display(Name = "Tipo")]
    public TipoHabitacion Tipo { get; set; } = TipoHabitacion.General;

    /// <summary>Los tipos para el &lt;select&gt;: el valor es el nombre guardado ("CuidadosIntensivos"), el texto es el que se lee ("Cuidados intensivos").</summary>
    public IEnumerable<SelectListItem> OpcionesDeTipo() =>
        TiposDeHabitacion.Todos.Select(tipo => new SelectListItem(TiposDeHabitacion.Nombre(tipo), tipo.ToString()));
}
