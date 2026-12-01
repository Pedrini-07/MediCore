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

public class MedicamentoService(AppDbContext db, IAuditService auditoria, TimeProvider reloj, IOptions<InventarioOpciones> opciones)
    : IMedicamentoService
{
    private const string MensajeNoExiste = "El medicamento no existe.";
    private const string MensajeDuplicado = "Ya existe un medicamento con ese nombre.";

    private const string MensajeConflicto =
        "Otra persona modificó este medicamento (o registró un movimiento) al mismo tiempo. Revisa cómo quedó e inténtalo de nuevo.";

    public async Task<Paginado<MedicamentoResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Medicamentos.AsNoTracking();

        if (!incluirInactivos)
        {
            consulta = consulta.Where(m => m.Activo);
        }

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(m => m.Nombre.Contains(texto));
        }

        var resultados = await consulta
            .OrderBy(m => m.Nombre)
            .Select(m => new { m.Id, m.Nombre, m.StockMinimo, m.Activo })
            .PaginarAsync(pagina, cancellationToken: cancellationToken);

        // Las existencias se calculan solo para los medicamentos de esta página: una consulta, no una por renglón.
        var ids = resultados.Elementos.Select(m => m.Id).ToList();
        var lotes = await LecturaDeExistencias.LeerLotesAsync(db, l => ids.Contains(l.MedicamentoId), cancellationToken);
        var porMedicamento = lotes.ToLookup(l => l.MedicamentoId);

        var hoy = ReglasDeInventario.Hoy(reloj);
        var diasAviso = opciones.Value.DiasAvisoEfectivos;

        return resultados.Convertir(m =>
        {
            var suyos = porMedicamento[m.Id].ToList();
            var (disponible, vencidas) = ReglasDeInventario.Sumar(suyos, hoy);
            var porCaducar = suyos.Count(l => l.Unidades > 0 && ReglasDeInventario.EstadoDe(l.FechaCaducidad, hoy, diasAviso) == EstadoDeLote.PorCaducar);

            return new MedicamentoResumen(m.Id, m.Nombre, m.StockMinimo, m.Activo, disponible, vencidas, porCaducar);
        });
    }

    public async Task<DetalleDeMedicamento?> ObtenerAsync(
        int id, int paginaMovimientos, bool incluirAgotados, CancellationToken cancellationToken = default)
    {
        var medicamento = await db.Medicamentos
            .AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new { m.Id, m.Nombre, m.StockMinimo, m.Activo })
            .FirstOrDefaultAsync(cancellationToken);

        if (medicamento is null)
        {
            return null;
        }

        var hoy = ReglasDeInventario.Hoy(reloj);
        var diasAviso = opciones.Value.DiasAvisoEfectivos;

        var todos = await LecturaDeExistencias.LeerLotesAsync(db, l => l.MedicamentoId == id, cancellationToken);
        var (disponible, vencidas) = ReglasDeInventario.Sumar(todos, hoy);
        var sugerido = ReglasDeInventario.ElegirLoteParaSurtir(todos, hoy);

        var lotes = todos
            .Where(l => incluirAgotados || l.Unidades > 0)
            .Select(l => new LoteDeMedicamento(
                l.Id,
                l.NumeroLote,
                l.FechaCaducidad,
                l.CantidadInicial,
                l.Unidades,
                ReglasDeInventario.EstadoDe(l.FechaCaducidad, hoy, diasAviso),
                l.Id == sugerido?.Id))
            .ToList();

        var movimientos = await db.MovimientosInventario
            .AsNoTracking()
            .Where(m => m.Lote.MedicamentoId == id)
            .OrderByDescending(m => m.Fecha)
            .ThenByDescending(m => m.Id)
            .Select(m => new MovimientoDeLista(m.Id, m.Fecha, m.Lote.NumeroLote, m.Tipo, m.Cantidad, m.Usuario.NombreCompleto, m.Observacion))
            .PaginarAsync(paginaMovimientos, cancellationToken: cancellationToken);

        return new DetalleDeMedicamento(
            medicamento.Id, medicamento.Nombre, medicamento.StockMinimo, medicamento.Activo,
            disponible, vencidas, diasAviso, incluirAgotados, lotes, movimientos);
    }

    public async Task<Resultado> CrearAsync(DatosMedicamento datos, CancellationToken cancellationToken = default)
    {
        var nombre = Texto.Normalizar(datos.Nombre);

        var error = Validar(nombre, datos.StockMinimo);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Medicamentos.AnyAsync(m => m.Nombre == nombre, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        db.Medicamentos.Add(new Medicamento { Nombre = nombre, StockMinimo = datos.StockMinimo });
        return await GuardarAsync(cancellationToken);
    }

    public async Task<Resultado> ActualizarAsync(int id, DatosMedicamento datos, CancellationToken cancellationToken = default)
    {
        var medicamento = await db.Medicamentos.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (medicamento is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var nombre = Texto.Normalizar(datos.Nombre);

        var error = Validar(nombre, datos.StockMinimo);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Medicamentos.AnyAsync(m => m.Nombre == nombre && m.Id != id, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        medicamento.Nombre = nombre;
        medicamento.StockMinimo = datos.StockMinimo;
        return await GuardarAsync(cancellationToken);
    }

    public async Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            // Serializable: la revisión "ya no hay unidades" y el cambio van juntos. Si alguien registra una entrada en el mismo instante,
            // SQL Server hace que una de las dos operaciones espere o falle, y el medicamento nunca queda de baja con unidades dentro.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var medicamento = await db.Medicamentos.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
            if (medicamento is null)
            {
                return Resultado.Falla(MensajeNoExiste);
            }

            // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
            if (medicamento.Activo == activo)
            {
                return Resultado.Ok();
            }

            if (!activo)
            {
                // Se cuentan TODAS las unidades físicas, también las de lotes vencidos: mientras sigan en el estante, el medicamento no está "terminado".
                var unidades = await db.MovimientosInventario
                    .Where(m => m.Lote.MedicamentoId == id)
                    .SumAsync(m => (int?)m.Cantidad, cancellationToken) ?? 0;

                if (unidades > 0)
                {
                    var cuantas = unidades == 1 ? "1 unidad" : $"{unidades} unidades";
                    return Resultado.Falla(
                        $"No se puede dar de baja {medicamento.Nombre}: aún tiene {cuantas} en existencia (incluidos los lotes vencidos). Descártalas primero con un ajuste.");
                }
            }

            medicamento.Activo = activo;
            await db.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync(
                actorId,
                activo ? AccionesAuditoria.MedicamentoActivado : AccionesAuditoria.MedicamentoDesactivado,
                "Medicamento",
                medicamento.Id.ToString(),
                medicamento.Nombre,
                cancellationToken);

            await transaccion.CommitAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflicto);
        }
    }

    private static string? Validar(string nombre, int stockMinimo)
    {
        if (nombre.Length == 0)
        {
            return "Ingresa el nombre del medicamento.";
        }

        if (nombre.Length > MedicamentoConfiguration.LongitudMaximaNombre)
        {
            return $"El nombre no puede pasar de {MedicamentoConfiguration.LongitudMaximaNombre} caracteres.";
        }

        if (stockMinimo < 0 || stockMinimo > MedicamentoConfiguration.UnidadesMaximas)
        {
            return $"El stock mínimo debe ser un número entre 0 y {MedicamentoConfiguration.UnidadesMaximas.ToString("N0", CultureInfo.InvariantCulture)}.";
        }

        return null;
    }

    /// <summary>
    /// Guarda los cambios pendientes. Si dos personas crean el mismo nombre en el mismo instante, ambas pasan la revisión previa, pero el
    /// índice único de la base de datos rechaza a la segunda: aquí se convierte en un mensaje claro y no en una pantalla de error.
    /// </summary>
    private async Task<Resultado> GuardarAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflicto(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeDuplicado);
        }
    }
}
