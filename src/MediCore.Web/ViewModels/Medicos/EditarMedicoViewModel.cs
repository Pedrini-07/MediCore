using System.ComponentModel.DataAnnotations;
using MediCore.Web.Services.Catalogos;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediCore.Web.ViewModels.Medicos;

public class EditarMedicoViewModel
{
    public int Id { get; set; }

    /// <summary>Solo se muestran; vienen del usuario vinculado y no se pueden cambiar aquí.</summary>
    [BindNever]
    public string Nombre { get; set; } = string.Empty;

    [BindNever]
    public string Correo { get; set; } = string.Empty;

    /// <summary>El conjunto completo de especialidades que debe quedar (las casillas marcadas).</summary>
    [MinLength(1, ErrorMessage = "Selecciona al menos una especialidad.")]
    [Display(Name = "Especialidades")]
    public List<int> EspecialidadIds { get; set; } = [];

    /// <summary>Las activas más las que el médico ya tiene (aunque estén desactivadas, para poder quitárselas).</summary>
    [BindNever]
    public IReadOnlyList<EspecialidadResumen> Especialidades { get; set; } = [];
}
