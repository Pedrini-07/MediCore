using System.Data;
using System.Globalization;
using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediCore.Web.Services.Inventario;

public class InventarioService(AppDbContext db, IAuditService auditoria, TimeProvider reloj, IOptions<InventarioOpciones> opciones)
    : IInventarioService
{
    private const string MensajeLoteNoExiste = "El lote no existe.";
    private const string MensajeMedicamentoNoExiste = "El medicamento no existe.";
    private const string MotivoAltaDeLote = "Alta del lote";

    private const string MensajeConflictoDeLote =
        "Ese lote ya existe o cambió mientras lo registrabas (otra persona lo modificó). Revisa el inventario e inténtalo de nuevo.";

    private const string MensajeConflictoDeMovimiento =
        "Otra persona registró un movimiento en este lote al mismo tiempo. Revisa las existencias actuales e inténtalo de nuevo.";

    private static string Fecha(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>El tope de unidades escrito igual en todas las computadoras ("1,000,000"), sin depender de la configuración regional.</summary>
    private static readonly string TopeDeUnidades = MedicamentoConfiguration.UnidadesMaximas.ToString("N0", CultureInfo.InvariantCulture);

    public async Task<DetalleDeLote?> ObtenerLoteAsync(int loteId, CancellationToken cancellationToken = default)
    {
        var lote = await db.Lotes
            .AsNoTracking()
            .Where(l => l.Id == loteId)
            .Select(l => new
            {
                l.Id,
                l.MedicamentoId,
                MedicamentoNombre = l.Medicamento.Nombre,
                MedicamentoActivo = l.Medicamento.Activo,
                l.NumeroLote,
                l.FechaCaducidad,
                Unidades = l.Movimientos.Sum(m => (int?)m.Cantidad) ?? 0,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (lote is null)
        {
            return null;
        }

        var estado = ReglasDeInventario.EstadoDe(lote.FechaCaducidad, ReglasDeInventario.Hoy(reloj), opciones.Value.DiasAvisoEfectivos);

        return new DetalleDeLote(
            lote.Id, lote.MedicamentoId, lote.MedicamentoNombre, lote.MedicamentoActivo, lote.NumeroLote, lote.FechaCaducidad, lote.Unidades, estado);
    }

    public async Task<Resultado> RegistrarLoteAsync(DatosDeLote datos, string actorId, CancellationToken cancellationToken = default)
    {
        var numero = Texto.Normalizar(datos.NumeroLote);

        var error = ValidarLote(numero, datos.FechaCaducidad, datos.Unidades);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        var caducidad = datos.FechaCaducidad!.Value;

        // RN-05: no tiene sentido dar de alta un lote que ya caducó. Si llegó vencido, se rechaza en lugar de guardarlo para luego ignorarlo.
        if (ReglasDeInventario.EstaVencido(caducidad, ReglasDeInventario.Hoy(reloj)))
        {
            return Resultado.Falla($"El lote ya está vencido (caducó el {Fecha(caducidad)}): no se registra. Revisa la fecha de caducidad.");
        }

        try
        {
            // Serializable: la revisión del número repetido y el alta van juntas.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var medicamento = await db.Medicamentos.FirstOrDefaultAsync(m => m.Id == datos.MedicamentoId, cancellationToken);
            if (medicamento is null)
            {
                return Resultado.Falla(MensajeMedicamentoNoExiste);
            }

            if (!medicamento.Activo)
            {
                return Resultado.Falla($"{medicamento.Nombre} está dado de baja. Reactívalo para poder registrarle lotes.");
            }

            if (await db.Lotes.AnyAsync(l => l.MedicamentoId == medicamento.Id && l.NumeroLote == numero, cancellationToken))
            {
                return Resultado.Falla($"{medicamento.Nombre} ya tiene un lote con el número {numero}.");
            }

            // El lote y su primera entrada se guardan juntos: nunca existe un lote "sin entrada" (RF-23, RF-25).
            var lote = new Lote
            {
                MedicamentoId = medicamento.Id,
                NumeroLote = numero,
                FechaCaducidad = caducidad,
                CantidadInicial = datos.Unidades,
            };
            lote.Movimientos.Add(new MovimientoInventario
            {
                Tipo = TipoMovimiento.Entrada,
                Cantidad = datos.Unidades,
                Fecha = ReglasDeInventario.Ahora(reloj),
                UsuarioId = actorId,
                Observacion = MotivoAltaDeLote,
            });

            db.Lotes.Add(lote);
            await db.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.LoteRegistrado,
                "Lote",
                lote.Id.ToString(),
                $"{medicamento.Nombre} · lote {numero} · caduca {Fecha(caducidad)} · {datos.Unidades} unidades",
                cancellationToken);

            await transaccion.CommitAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDeLote);
        }
    }

    public async Task<Resultado> RegistrarMovimientoAsync(
        int loteId, OperacionDeInventario operacion, int unidades, string? observacion, string actorId, CancellationToken cancellationToken = default)
    {
        var motivo = Texto.Normalizar(observacion);

        var error = ValidarMovimiento(operacion, unidades, motivo);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        var suma = operacion is OperacionDeInventario.Entrada or OperacionDeInventario.AjusteAumenta;
        var tipo = operacion switch
        {
            OperacionDeInventario.Entrada => TipoMovimiento.Entrada,
            OperacionDeInventario.Salida => TipoMovimiento.Salida,
            _ => TipoMovimiento.Ajuste,
        };

        try
        {
            // Serializable: la lectura de cuántas unidades hay y el registro del movimiento van juntos. Si dos personas intentan retirar del
            // mismo lote al mismo tiempo, SQL Server hace que una espere o falle (RN-04): el lote nunca queda con unidades negativas.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var lote = await db.Lotes.Include(l => l.Medicamento).FirstOrDefaultAsync(l => l.Id == loteId, cancellationToken);
            if (lote is null)
            {
                return Resultado.Falla(MensajeLoteNoExiste);
            }

            var medicamento = lote.Medicamento;
            if (!medicamento.Activo)
            {
                return Resultado.Falla($"{medicamento.Nombre} está dado de baja. Reactívalo para poder registrar movimientos.");
            }

            // RN-05: un lote vencido no se surte ni recibe entradas. Lo único que admite es un ajuste para descartar (o corregir) lo que quede.
            var vencido = ReglasDeInventario.EstaVencido(lote.FechaCaducidad, ReglasDeInventario.Hoy(reloj));
            if (vencido && tipo != TipoMovimiento.Ajuste)
            {
                return Resultado.Falla(
                    $"El lote {lote.NumeroLote} de {medicamento.Nombre} venció el {Fecha(lote.FechaCaducidad)}: ya no admite entradas ni salidas. " +
                    "Para retirarlo del inventario registra un ajuste.");
            }

            var actuales = await db.MovimientosInventario
                .Where(m => m.LoteId == loteId)
                .SumAsync(m => (int?)m.Cantidad, cancellationToken) ?? 0;

            // RN-04, primera capa: nunca se retira más de lo que hay en ESTE lote (el stock se controla por lote).
            if (!suma && unidades > actuales)
            {
                var accion = tipo == TipoMovimiento.Salida ? "retirar" : "restar";
                return Resultado.Falla(
                    $"No se pueden {accion} {unidades} unidades: el lote {lote.NumeroLote} de {medicamento.Nombre} solo tiene {actuales}.");
            }

            if (suma && (long)actuales + unidades > MedicamentoConfiguration.UnidadesMaximas)
            {
                return Resultado.Falla($"Un lote no puede pasar de {TopeDeUnidades} unidades.");
            }

            var cantidad = suma ? unidades : -unidades;

            db.MovimientosInventario.Add(new MovimientoInventario
            {
                LoteId = lote.Id,
                Tipo = tipo,
                Cantidad = cantidad,
                Fecha = ReglasDeInventario.Ahora(reloj),
                UsuarioId = actorId,
                Observacion = motivo.Length > 0 ? motivo : null,
            });
            await db.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync(
                actorId,
                AccionDeAuditoria(tipo),
                "Lote",
                lote.Id.ToString(),
                DetalleDeAuditoria(medicamento.Nombre, lote.NumeroLote, cantidad, motivo),
                cancellationToken);

            await transaccion.CommitAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDeMovimiento);
        }
    }

    private static string AccionDeAuditoria(TipoMovimiento tipo) => tipo switch
    {
        TipoMovimiento.Entrada => AccionesAuditoria.EntradaDeInventario,
        TipoMovimiento.Salida => AccionesAuditoria.SalidaDeInventario,
        _ => AccionesAuditoria.AjusteDeInventario,
    };

    /// <summary>Medicamento, lote y cuántas unidades (con signo). Nada de pacientes: las salidas no se ligan a ninguno (RNF-03).</summary>
    private static string DetalleDeAuditoria(string medicamento, string lote, int cantidad, string motivo)
    {
        var texto = $"{medicamento} · lote {lote} · {(cantidad > 0 ? "+" : string.Empty)}{cantidad} unidades";
        return motivo.Length > 0 ? $"{texto} · {motivo}" : texto;
    }

    private static string? ValidarLote(string numero, DateOnly? caducidad, int unidades)
    {
        if (numero.Length == 0)
        {
            return "Ingresa el número de lote.";
        }

        if (numero.Length > LoteConfiguration.LongitudMaximaNumero)
        {
            return $"El número de lote no puede pasar de {LoteConfiguration.LongitudMaximaNumero} caracteres.";
        }

        if (caducidad is null)
        {
            return "Ingresa la fecha de caducidad.";
        }

        return ValidarUnidades(unidades);
    }

    private static string? ValidarMovimiento(OperacionDeInventario operacion, int unidades, string motivo)
    {
        if (!Enum.IsDefined(operacion))
        {
            return "Elige una operación válida.";
        }

        var error = ValidarUnidades(unidades);
        if (error is not null)
        {
            return error;
        }

        if (motivo.Length > MovimientoInventarioConfiguration.LongitudMaximaObservacion)
        {
            return $"La observación no puede pasar de {MovimientoInventarioConfiguration.LongitudMaximaObservacion} caracteres.";
        }

        var esAjuste = operacion is OperacionDeInventario.AjusteAumenta or OperacionDeInventario.AjusteDisminuye;
        return esAjuste && motivo.Length == 0 ? "Escribe el motivo del ajuste." : null;
    }

    private static string? ValidarUnidades(int unidades) =>
        (unidades is >= 1 and <= MedicamentoConfiguration.UnidadesMaximas)
            ? null
            : $"Las unidades deben ser un número entero entre 1 y {TopeDeUnidades}.";
}
