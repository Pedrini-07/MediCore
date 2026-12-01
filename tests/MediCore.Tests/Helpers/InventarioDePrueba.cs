using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Helpers;

/// <summary>
/// Prepara medicamentos, lotes y movimientos escribiendo directo en la base de datos (sin pasar por los servicios), para que cada prueba parta
/// de la situación que necesita sin depender de las reglas que se están probando.
/// </summary>
public static class InventarioDePrueba
{
    /// <summary>Texto único para meter en los nombres de los medicamentos de una prueba: buscándolo se encuentra solo a esos medicamentos.</summary>
    public static string MarcaUnica() => Guid.NewGuid().ToString("N");

    /// <summary>Un nombre distinto en cada llamada; con <paramref name="marca"/> varios medicamentos de una prueba comparten la misma marca.</summary>
    public static string NombreUnico(string? marca = null) => $"Medicamento {marca ?? MarcaUnica()} {Guid.NewGuid():N}"[..60];

    /// <summary>Un número de lote distinto en cada llamada (cabe en los 50 del número de lote).</summary>
    public static string NumeroUnico() => $"L{Guid.NewGuid():N}"[..12];

    // ---------- Para pruebas de servicios (base de datos temporal) ----------

    public static async Task<Medicamento> CrearMedicamentoAsync(
        TestDatabase db, string? nombre = null, int stockMinimo = 10, bool activo = true)
    {
        await using var contexto = db.CrearContexto();
        return await GuardarMedicamentoAsync(contexto, nombre, stockMinimo, activo);
    }

    /// <summary>Un lote con su entrada inicial por <paramref name="unidades"/>, tal como lo deja el servicio. No valida nada (acepta lotes ya vencidos).</summary>
    public static async Task<Lote> CrearLoteAsync(
        TestDatabase db, int medicamentoId, string actorId, DateOnly caducidad, int unidades, string? numero = null)
    {
        await using var contexto = db.CrearContexto();
        return await GuardarLoteAsync(contexto, medicamentoId, actorId, caducidad, unidades, numero);
    }

    /// <summary>Inserta un movimiento tal cual, sin validar nada (para preparar situaciones que el servicio no permitiría).</summary>
    public static async Task<MovimientoInventario> AgregarMovimientoAsync(
        TestDatabase db, int loteId, string actorId, TipoMovimiento tipo, int cantidad, string? observacion = null)
    {
        await using var contexto = db.CrearContexto();
        return await GuardarMovimientoAsync(contexto, loteId, actorId, tipo, cantidad, observacion);
    }

    // ---------- Para pruebas por HTTP (la aplicación ya está arrancada) ----------

    public static async Task<Medicamento> CrearMedicamentoAsync(
        IServiceProvider servicios, string? nombre = null, int stockMinimo = 10, bool activo = true)
    {
        using var alcance = servicios.CreateScope();
        return await GuardarMedicamentoAsync(alcance.ServiceProvider.GetRequiredService<AppDbContext>(), nombre, stockMinimo, activo);
    }

    public static async Task<Lote> CrearLoteAsync(
        IServiceProvider servicios, int medicamentoId, string actorId, DateOnly caducidad, int unidades, string? numero = null)
    {
        using var alcance = servicios.CreateScope();
        return await GuardarLoteAsync(
            alcance.ServiceProvider.GetRequiredService<AppDbContext>(), medicamentoId, actorId, caducidad, unidades, numero);
    }

    private static async Task<Medicamento> GuardarMedicamentoAsync(AppDbContext contexto, string? nombre, int stockMinimo, bool activo)
    {
        var medicamento = new Medicamento { Nombre = nombre ?? NombreUnico(), StockMinimo = stockMinimo, Activo = activo };
        contexto.Medicamentos.Add(medicamento);
        await contexto.SaveChangesAsync();
        return medicamento;
    }

    private static async Task<Lote> GuardarLoteAsync(
        AppDbContext contexto, int medicamentoId, string actorId, DateOnly caducidad, int unidades, string? numero)
    {
        var lote = new Lote
        {
            MedicamentoId = medicamentoId,
            NumeroLote = numero ?? NumeroUnico(),
            FechaCaducidad = caducidad,
            CantidadInicial = unidades,
        };
        lote.Movimientos.Add(new MovimientoInventario
        {
            Tipo = TipoMovimiento.Entrada,
            Cantidad = unidades,
            Fecha = new DateTime(2026, 11, 1, 9, 0, 0),
            UsuarioId = actorId,
            Observacion = "Alta del lote",
        });
        contexto.Lotes.Add(lote);
        await contexto.SaveChangesAsync();
        return lote;
    }

    private static async Task<MovimientoInventario> GuardarMovimientoAsync(
        AppDbContext contexto, int loteId, string actorId, TipoMovimiento tipo, int cantidad, string? observacion)
    {
        var movimiento = new MovimientoInventario
        {
            LoteId = loteId,
            Tipo = tipo,
            Cantidad = cantidad,
            Fecha = new DateTime(2026, 11, 2, 9, 0, 0),
            UsuarioId = actorId,
            Observacion = observacion,
        };
        contexto.MovimientosInventario.Add(movimiento);
        await contexto.SaveChangesAsync();
        return movimiento;
    }
}
