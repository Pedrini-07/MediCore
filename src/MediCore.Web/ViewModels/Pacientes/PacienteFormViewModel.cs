using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;

namespace MediCore.Web.ViewModels.Pacientes;

/// <summary>
/// Sirve para registrar (Id = 0) y para editar un paciente. Aquí solo se revisa lo básico del formulario (obligatorio, largo,
/// formato del correo); las reglas de negocio (fecha no futura, formato del teléfono) las revisa PacienteService.
/// </summary>
public class PacienteFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Ingresa el nombre.")]
    [StringLength(PacienteConfiguration.LongitudMaximaNombre, ErrorMessage = "El nombre es demasiado largo.")]
    [Display(Name = "Nombre")]
    public string Nombre { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa los apellidos.")]
    [StringLength(PacienteConfiguration.LongitudMaximaApellidos, ErrorMessage = "Los apellidos son demasiado largos.")]
    [Display(Name = "Apellidos")]
    public string Apellidos { get; set; } = string.Empty;

    /// <summary>Acepta nulo a propósito: así [Required] puede detectar el campo vacío (un DateOnly sin "?" siempre tendría valor).</summary>
    [Required(ErrorMessage = "Ingresa la fecha de nacimiento.")]
    [Display(Name = "Fecha de nacimiento")]
    public DateOnly? FechaNacimiento { get; set; }

    [Required(ErrorMessage = "Ingresa el teléfono.")]
    [StringLength(PacienteConfiguration.LongitudMaximaTelefono, ErrorMessage = "El teléfono es demasiado largo.")]
    [Display(Name = "Teléfono")]
    public string Telefono { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    [StringLength(PacienteConfiguration.LongitudMaximaCorreo, ErrorMessage = "El correo es demasiado largo.")]
    [Display(Name = "Correo electrónico (opcional)")]
    public string? Correo { get; set; }
}
