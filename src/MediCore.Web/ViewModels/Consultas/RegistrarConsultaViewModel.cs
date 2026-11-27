using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Services.Consultas;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediCore.Web.ViewModels.Consultas;

/// <summary>
/// El formulario de "Registrar consulta". Aquí solo se revisa lo básico (notas obligatorias y su largo); las reglas de negocio
/// (diagnósticos, cita atendible, una consulta por cita) las revisa ConsultaService.
/// </summary>
public class RegistrarConsultaViewModel : IValidatableObject
{
    /// <summary>
    /// La cita que se muestra arriba del formulario. NO se recibe del navegador: el controlador la vuelve a leer del servidor
    /// (por eso <see cref="BindNeverAttribute"/>); así nadie puede inventar el nombre del paciente ni la fecha enviando datos de más.
    /// </summary>
    [BindNever]
    public CitaParaConsulta? Cita { get; set; }

    [Required(ErrorMessage = "Escribe las notas de la consulta.")]
    [Display(Name = "Notas de la consulta")]
    public string? Notas { get; set; }

    /// <summary>Una entrada por cada caja de diagnóstico del formulario (todas se llaman "Diagnosticos"). Las vacías las ignora el servicio.</summary>
    public List<string?> Diagnosticos { get; set; } = [];

    /// <summary>
    /// El largo de las notas se cuenta igual que en ConsultaService: un salto de línea vale UN carácter (el navegador envía dos, y
    /// contarlos así haría fallar notas que sí caben en el límite que ve la persona).
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var largo = (Notas ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim().Length;

        if (largo > ConsultaConfiguration.LongitudMaximaNotas)
        {
            yield return new ValidationResult(
                $"Las notas no pueden tener más de {ConsultaConfiguration.LongitudMaximaNotas} caracteres.",
                [nameof(Notas)]);
        }
    }
}
