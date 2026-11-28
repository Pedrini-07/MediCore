using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Inventario de farmacia de demostración, pensado para ver TODOS los estados que muestran las pantallas y las alertas:
/// stock normal, stock bajo, sin existencias, lotes por caducar, lotes vencidos, un medicamento con todo su stock vencido, un
/// medicamento dado de baja y movimientos de los tres tipos (entrada, salida y ajuste con motivo).
///
/// Cada lote nace con su entrada "Alta del lote" y después recibe los movimientos indicados. Las existencias NO se guardan: son la
/// suma de los movimientos (T-38), así que lo que muestre el sistema sale de estas listas.
/// </summary>
internal static class DemostracionDeFarmacia
{
    /// <summary><c>Cantidad</c> va con el signo con que se guarda: positiva suma (entrada o ajuste), negativa resta (salida o ajuste).</summary>
    private sealed record MovimientoDemo(TipoMovimiento Tipo, int Cantidad, int HaceDias, string? Motivo = null);

    /// <summary>
    /// <c>DiasParaCaducar</c> negativo = lote ya vencido. <c>AltaHaceDias</c> debe ser mayor que el <c>HaceDias</c> de sus movimientos
    /// (nadie saca nada de un lote antes de que exista).
    /// </summary>
    private sealed record LoteDemo(string Numero, int DiasParaCaducar, int Inicial, int AltaHaceDias, MovimientoDemo[] Movimientos);

    private sealed record MedicamentoDemo(string Nombre, int StockMinimo, LoteDemo[] Lotes, bool Activo = true);

    private static readonly MedicamentoDemo[] Medicamentos =
    [
        // Normal: 390 disponibles, mínimo 100.
        new("Paracetamol 500 mg tabletas", 100,
        [
            new("L-PAR-2601", 420, 500, 60, [new(TipoMovimiento.Salida, -120, 40), new(TipoMovimiento.Salida, -80, 15)]),
            new("L-PAR-2507", 95, 200, 150, [new(TipoMovimiento.Salida, -60, 100), new(TipoMovimiento.Salida, -50, 30)]),
        ]),

        // Normal, pero con un lote vencido (12 unidades que hay que retirar con un ajuste) y otro por caducar (12 días).
        new("Ibuprofeno 400 mg tabletas", 80,
        [
            new("L-IBU-2403", -20, 100, 400, [new(TipoMovimiento.Salida, -88, 300)]),
            new("L-IBU-2511", 12, 60, 200, [new(TipoMovimiento.Salida, -30, 90)]),
            new("L-IBU-2607", 300, 150, 30, []),
        ]),

        // Stock bajo: 50 disponibles con mínimo 60.
        new("Amoxicilina 500 mg cápsulas", 60,
        [
            new("L-AMX-2602", 200, 120, 45, [new(TipoMovimiento.Salida, -70, 20)]),
        ]),

        // Sin existencias: el único lote se agotó.
        new("Omeprazol 20 mg cápsulas", 40,
        [
            new("L-OME-2512", 150, 60, 90, [new(TipoMovimiento.Salida, -45, 30), new(TipoMovimiento.Salida, -15, 7)]),
        ]),

        // Normal, con un ajuste por conteo físico.
        new("Metformina 850 mg tabletas", 50,
        [
            new("L-MET-2606", 360, 240, 70, [new(TipoMovimiento.Salida, -60, 20)]),
            new("L-MET-2512", 80, 100, 200,
                [new(TipoMovimiento.Salida, -40, 100), new(TipoMovimiento.Ajuste, -5, 10, "Conteo físico: faltante de 5 unidades")]),
        ]),

        // Un lote por caducar (20 días) y otro vigente.
        new("Losartán 50 mg tabletas", 50,
        [
            new("L-LOS-2511", 20, 90, 180, [new(TipoMovimiento.Salida, -30, 60)]),
            new("L-LOS-2609", 330, 100, 25, []),
        ]),

        new("Salbutamol 100 mcg inhalador", 15,
        [
            new("L-SAL-2608", 260, 40, 50, [new(TipoMovimiento.Salida, -8, 12)]),
        ]),

        // Todo su stock está vencido: disponible 0 (aparece sin existencias) aunque haya 25 unidades en el estante.
        new("Suero fisiológico 0.9% 500 ml", 30,
        [
            new("L-SUE-2409", -35, 60, 380, [new(TipoMovimiento.Salida, -35, 200)]),
        ]),

        // Stock mínimo 0: solo avisaría al agotarse.
        new("Loratadina 10 mg tabletas", 0,
        [
            new("L-LOR-2612", 400, 80, 20, [new(TipoMovimiento.Salida, -35, 5)]),
        ]),

        // Stock bajo (8 con mínimo 10) y además caduca en 25 días.
        new("Insulina NPH 100 UI/ml frasco", 10,
        [
            new("L-INS-2512", 25, 30, 100, [new(TipoMovimiento.Salida, -22, 35)]),
        ]),

        // Dado de baja: ya no tiene unidades (se retiraron con un ajuste), que es lo que permite darlo de baja.
        new("Cefalexina 500 mg cápsulas", 30,
        [
            new("L-CEF-2512", 60, 40, 120,
                [new(TipoMovimiento.Salida, -30, 60), new(TipoMovimiento.Ajuste, -10, 14, "Medicamento descontinuado: se retira del inventario")]),
        ],
        Activo: false),

        // Normal, con un reabasto reciente (entrada).
        new("Ketorolaco 30 mg/ml ampolleta", 20,
        [
            new("L-KET-2610", 280, 100, 40,
                [new(TipoMovimiento.Salida, -25, 10), new(TipoMovimiento.Entrada, 50, 3, "Reabasto del almacén central")]),
        ]),
    ];

    public static async Task CargarAsync(
        AppDbContext db, ApplicationUser farmacia, DateTime ahora, ResumenDeDemostracion resumen, CancellationToken cancellationToken)
    {
        var hoy = DateOnly.FromDateTime(ahora);

        foreach (var demo in Medicamentos)
        {
            var nombre = demo.Nombre;
            if (await db.Medicamentos.AnyAsync(m => m.Nombre == nombre, cancellationToken))
            {
                continue; // ya existe (por ejemplo, creado a mano): no se toca
            }

            var medicamento = new Medicamento { Nombre = demo.Nombre, StockMinimo = demo.StockMinimo, Activo = demo.Activo };

            foreach (var datosDeLote in demo.Lotes)
            {
                var lote = new Lote
                {
                    NumeroLote = datosDeLote.Numero,
                    FechaCaducidad = hoy.AddDays(datosDeLote.DiasParaCaducar),
                    CantidadInicial = datosDeLote.Inicial,
                };

                lote.Movimientos.Add(Movimiento(
                    farmacia, TipoMovimiento.Entrada, datosDeLote.Inicial, ahora.AddDays(-datosDeLote.AltaHaceDias), "Alta del lote"));

                // Del más antiguo al más reciente, para que el historial quede en orden.
                foreach (var movimiento in datosDeLote.Movimientos.OrderByDescending(m => m.HaceDias))
                {
                    lote.Movimientos.Add(Movimiento(
                        farmacia, movimiento.Tipo, movimiento.Cantidad, ahora.AddDays(-movimiento.HaceDias), movimiento.Motivo));
                }

                medicamento.Lotes.Add(lote);
                resumen.Lotes++;
                resumen.Movimientos += lote.Movimientos.Count;
            }

            db.Medicamentos.Add(medicamento);
            resumen.Medicamentos++;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static MovimientoInventario Movimiento(
        ApplicationUser usuario, TipoMovimiento tipo, int cantidad, DateTime fecha, string? observacion) =>
        new() { Tipo = tipo, Cantidad = cantidad, Fecha = fecha, UsuarioId = usuario.Id, Observacion = observacion };
}
