using MediCore.Web.Services.Habitaciones;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediCore.Web.ViewModels.Habitaciones;

/// <summary>
/// La pantalla de editar una habitación: el formulario de sus datos y, debajo, sus camas. <see cref="Detalle"/> NO se recibe del
/// navegador (por eso <see cref="BindNeverAttribute"/>): el controlador lo vuelve a leer del servidor cada vez que dibuja la pantalla.
/// </summary>
public class EditarHabitacionViewModel : HabitacionFormViewModel
{
    [BindNever]
    public DetalleDeHabitacion? Detalle { get; set; }
}
