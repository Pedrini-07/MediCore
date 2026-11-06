namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Una fila de la bitácora de auditoría (RF-34, RNF-11): quién hizo qué, sobre qué y cuándo.
/// </summary>
public class RegistroAuditoria
{
    public long Id { get; set; }

    /// <summary>Quién lo hizo. Es nulo cuando no hay usuario identificado (p. ej. un correo desconocido en el login).</summary>
    public string? UsuarioId { get; set; }
    public ApplicationUser? Usuario { get; set; }

    /// <summary>Código de la acción, por ejemplo "LOGIN_FALLIDO". Ver <c>AccionesAuditoria</c>.</summary>
    public string Accion { get; set; } = string.Empty;

    /// <summary>Tipo de dato afectado, por ejemplo "Cita" o "Usuario".</summary>
    public string Entidad { get; set; } = string.Empty;

    /// <summary>Identificador del dato afectado (texto, porque unas tablas usan números y otras texto).</summary>
    public string? EntidadId { get; set; }

    /// <summary>Hora local del servidor (el sistema es de un solo hospital, sin husos horarios).</summary>
    public DateTime Fecha { get; set; }

    public string? Detalle { get; set; }
}
