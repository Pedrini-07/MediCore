namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Perfil de médico (RF-05). Cada médico está vinculado a exactamente un usuario del sistema (el que inicia sesión con rol Médico)
/// y tiene una o más especialidades (<see cref="Especialidades"/>). Su nombre y su correo son los del usuario, para no guardarlos dos veces.
/// No se borra: se da de baja con <see cref="Activo"/> = false porque las citas y consultas lo referencian.
/// </summary>
public class Medico
{
    public int Id { get; set; }

    public string UsuarioId { get; set; } = string.Empty;
    public ApplicationUser Usuario { get; set; } = null!;

    public bool Activo { get; set; } = true;

    /// <summary>Sus especialidades. Un médico activo siempre tiene al menos una (lo exige el servicio).</summary>
    public List<MedicoEspecialidad> Especialidades { get; set; } = [];

    public List<HorarioMedico> Horarios { get; set; } = [];
}
