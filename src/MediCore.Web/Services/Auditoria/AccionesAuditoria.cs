namespace MediCore.Web.Services.Auditoria;

/// <summary>
/// Códigos de las acciones que se registran en la auditoría. Se agregan aquí a medida que cada módulo
/// necesite registrar algo (citas, ingresos, movimientos de inventario...).
/// </summary>
public static class AccionesAuditoria
{
    public const string LoginFallido = "LOGIN_FALLIDO";
}
