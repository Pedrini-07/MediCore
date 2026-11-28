using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Inventario;

/// <summary>
/// Lotes y movimientos de inventario (RF-23, RF-24, RF-26). Aquí viven RN-04 (no se retira más de lo disponible, el stock se controla por lote)
/// y RN-05 (los lotes vencidos no se surten). Todo se audita (RF-34). Solo Farmacia registra; el Administrador consulta.
/// </summary>
public interface IInventarioService
{
    Task<DetalleDeLote?> ObtenerLoteAsync(int loteId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de alta un lote y, en la misma operación, su primera entrada por las unidades iniciales. El medicamento debe estar activo, la caducidad
    /// no puede ser anterior a hoy y el número no puede repetirse dentro del medicamento.
    /// </summary>
    Task<Resultado> RegistrarLoteAsync(DatosDeLote datos, string actorId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registra una entrada, una salida o un ajuste sobre un lote. <paramref name="unidades"/> es siempre positiva: la operación decide si suma o resta.
    /// Reglas: nunca se retira más de lo que hay en el lote, ni aunque dos personas lo intenten a la vez (RN-04); un lote vencido no admite entradas ni
    /// salidas, solo ajustes para descartarlo (RN-05); un ajuste siempre lleva motivo.
    /// </summary>
    Task<Resultado> RegistrarMovimientoAsync(
        int loteId, OperacionDeInventario operacion, int unidades, string? observacion, string actorId, CancellationToken cancellationToken = default);
}
