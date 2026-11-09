using System.ComponentModel.DataAnnotations;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Medicos;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediCore.Web.ViewModels.Medicos;

public class CrearMedicoViewModel
{
    // Es string? para que "no seleccionó nada" llegue como nulo y salga nuestro mensaje en español,
    // en lugar de un error de conversión en inglés.
    [Required(ErrorMessage = "Selecciona el usuario.")]
    [Display(Name = "Usuario con rol Médico")]
    public string? UsuarioId { get; set; }

    // Las casillas marcadas llegan todas con el mismo nombre ("EspecialidadIds") y MVC las junta en esta lista.
    // Si no se marca ninguna, la lista queda vacía y falla MinLength.
    [MinLength(1, ErrorMessage = "Selecciona al menos una especialidad.")]
    [Display(Name = "Especialidades")]
    public List<int> EspecialidadIds { get; set; } = [];

    // Las opciones de las listas las llena el controlador; nunca se aceptan del formulario.
    [BindNever]
    public IReadOnlyList<UsuarioDisponible> UsuariosDisponibles { get; set; } = [];

    [BindNever]
    public IReadOnlyList<EspecialidadResumen> Especialidades { get; set; } = [];

    public IEnumerable<SelectListItem> OpcionesDeUsuarios() =>
        UsuariosDisponibles.Select(u => new SelectListItem($"{u.Nombre} ({u.Correo})", u.Id));
}
