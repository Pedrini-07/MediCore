using System.ComponentModel.DataAnnotations;
using MediCore.Web.Services.Consultas;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediCore.Web.ViewModels.Consultas;

/// <summary>
/// El formulario de "Editar diagnóstico" (T-51). Aquí solo se revisa que haya texto; el largo, los repetidos y quién puede editar los
/// revisa ConsultaService.
/// </summary>
public class EditarDiagnosticoViewModel
{
    /// <summary>
    /// El diagnóstico que se muestra (paciente, cita). NO se recibe del navegador: el controlador lo vuelve a leer del servidor
    /// (por eso <see cref="BindNeverAttribute"/>), igual que la cita en "Registrar consulta".
    /// </summary>
    [BindNever]
    public DiagnosticoParaEditar? Diagnostico { get; set; }

    [Required(ErrorMessage = "Escribe el diagnóstico.")]
    [Display(Name = "Diagnóstico")]
    public string? Descripcion { get; set; }
}
