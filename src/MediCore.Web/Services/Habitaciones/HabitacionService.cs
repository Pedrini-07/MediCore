using System.Data;
using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Habitaciones;

public class HabitacionService(AppDbContext db, IAuditService auditoria) : IHabitacionService
{
    private const string MensajeHabitacionNoExiste = "La habitación no existe.";
    private const string MensajeCamaNoExiste = "La cama no existe.";
    private const string MensajeHabitacionDuplicada = "Ya existe una habitación con ese código.";
    private const string MensajeCamaDuplicada = "Esa habitación ya tiene una cama con ese código.";

    private const string MensajeConflicto =
        "Otra persona modificó esto al mismo tiempo, o se ingresó un paciente en ese instante. Revisa cómo quedó e inténtalo de nuevo.";

    public async Task<Paginado<HabitacionResumen>> ListarAsync(
        string? busqueda, bool incluirInactivas, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Habitaciones.AsNoTracking();

        if (!incluirInactivas)
        {
            consulta = consulta.Where(h => h.Activa);
        }

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(h => h.Codigo.Contains(texto));
        }

        return await consulta
            .OrderBy(h => h.Codigo)
            .Select(h => new HabitacionResumen(
                h.Id,
                h.Codigo,
                h.TipoHabitacionId,
                h.Tipo.Nombre,
                h.Activa,
                h.Camas.Count(),
                h.Camas.Count(c => c.Activa && h.Activa)))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);
    }

    public async Task<DetalleDeHabitacion?> ObtenerAsync(int id, CancellationToken cancellationToken = default)
    {
        var habitacion = await db.Habitaciones
            .AsNoTracking()
            .Where(h => h.Id == id)
            .Select(h => new { h.Id, h.Codigo, h.TipoHabitacionId, TipoNombre = h.Tipo.Nombre, h.Activa })
            .FirstOrDefaultAsync(cancellationToken);

        if (habitacion is null)
        {
            return null;
        }

        var camas = await db.Camas
            .AsNoTracking()
            .Where(c => c.HabitacionId == id)
            .OrderBy(c => c.Codigo)
            .Select(c => new CamaDeHabitacion(c.Id, c.Codigo, c.Activa, c.Hospitalizaciones.Any(x => x.FechaEgreso == null)))
            .ToListAsync(cancellationToken);

        return new DetalleDeHabitacion(
            habitacion.Id, habitacion.Codigo, habitacion.TipoHabitacionId, habitacion.TipoNombre, habitacion.Activa, camas);
    }

    public async Task<Resultado> CrearAsync(DatosHabitacion datos, CancellationToken cancellationToken = default)
    {
        var codigo = Texto.Normalizar(datos.Codigo);

        var error = ValidarCodigo(codigo, "habitación", HabitacionConfiguration.LongitudMaximaCodigo)
            ?? await ValidarTipoAsync(datos.TipoHabitacionId, tipoActualId: null, cancellationToken);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Habitaciones.AnyAsync(h => h.Codigo == codigo, cancellationToken))
        {
            return Resultado.Falla(MensajeHabitacionDuplicada);
        }

        db.Habitaciones.Add(new Habitacion { Codigo = codigo, TipoHabitacionId = datos.TipoHabitacionId });
        return await GuardarAsync(MensajeHabitacionDuplicada, cancellationToken);
    }

    public async Task<Resultado> ActualizarAsync(int id, DatosHabitacion datos, CancellationToken cancellationToken = default)
    {
        var habitacion = await db.Habitaciones.FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (habitacion is null)
        {
            return Resultado.Falla(MensajeHabitacionNoExiste);
        }

        var codigo = Texto.Normalizar(datos.Codigo);

        var error = ValidarCodigo(codigo, "habitación", HabitacionConfiguration.LongitudMaximaCodigo)
            ?? await ValidarTipoAsync(datos.TipoHabitacionId, habitacion.TipoHabitacionId, cancellationToken);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Habitaciones.AnyAsync(h => h.Codigo == codigo && h.Id != id, cancellationToken))
        {
            return Resultado.Falla(MensajeHabitacionDuplicada);
        }

        habitacion.Codigo = codigo;
        habitacion.TipoHabitacionId = datos.TipoHabitacionId;
        return await GuardarAsync(MensajeHabitacionDuplicada, cancellationToken);
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int id, bool activa, string actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            // Serializable: la revisión "no hay pacientes" y el cambio van juntos. Si alguien ingresa a un paciente en una cama de esta
            // habitación en el mismo instante, SQL Server hace que una de las dos operaciones espere o falle (RN-03).
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var habitacion = await db.Habitaciones.FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
            if (habitacion is null)
            {
                return Resultado.Falla(MensajeHabitacionNoExiste);
            }

            // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
            if (habitacion.Activa == activa)
            {
                return Resultado.Ok();
            }

            if (!activa)
            {
                var pacientes = await db.Hospitalizaciones.CountAsync(
                    h => h.FechaEgreso == null && h.Cama.HabitacionId == id, cancellationToken);

                if (pacientes > 0)
                {
                    var cuantos = pacientes == 1 ? "1 paciente hospitalizado" : $"{pacientes} pacientes hospitalizados";
                    return Resultado.Falla(
                        $"No se puede dar de baja la habitación {habitacion.Codigo}: tiene {cuantos}. Registra primero su egreso (Hospitalización).");
                }
            }

            habitacion.Activa = activa;
            await db.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync(
                actorId,
                activa ? AccionesAuditoria.HabitacionActivada : AccionesAuditoria.HabitacionDesactivada,
                "Habitacion",
                habitacion.Id.ToString(),
                $"Habitación {habitacion.Codigo}",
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

    public async Task<Resultado> AgregarCamaAsync(int habitacionId, string codigo, CancellationToken cancellationToken = default)
    {
        var limpio = Texto.Normalizar(codigo);

        var error = ValidarCodigo(limpio, "cama", CamaConfiguration.LongitudMaximaCodigo);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (!await db.Habitaciones.AnyAsync(h => h.Id == habitacionId, cancellationToken))
        {
            return Resultado.Falla(MensajeHabitacionNoExiste);
        }

        if (await db.Camas.AnyAsync(c => c.HabitacionId == habitacionId && c.Codigo == limpio, cancellationToken))
        {
            return Resultado.Falla(MensajeCamaDuplicada);
        }

        db.Camas.Add(new Cama { HabitacionId = habitacionId, Codigo = limpio });
        return await GuardarAsync(MensajeCamaDuplicada, cancellationToken);
    }

    public Task<CamaParaEditar?> ObtenerCamaAsync(int camaId, CancellationToken cancellationToken = default) =>
        db.Camas
            .AsNoTracking()
            .Where(c => c.Id == camaId)
            .Select(c => new CamaParaEditar(c.Id, c.HabitacionId, c.Habitacion.Codigo, c.Codigo))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Resultado> RenombrarCamaAsync(int camaId, string codigo, CancellationToken cancellationToken = default)
    {
        var cama = await db.Camas.FirstOrDefaultAsync(c => c.Id == camaId, cancellationToken);
        if (cama is null)
        {
            return Resultado.Falla(MensajeCamaNoExiste);
        }

        var limpio = Texto.Normalizar(codigo);

        var error = ValidarCodigo(limpio, "cama", CamaConfiguration.LongitudMaximaCodigo);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Camas.AnyAsync(c => c.HabitacionId == cama.HabitacionId && c.Codigo == limpio && c.Id != camaId, cancellationToken))
        {
            return Resultado.Falla(MensajeCamaDuplicada);
        }

        cama.Codigo = limpio;
        return await GuardarAsync(MensajeCamaDuplicada, cancellationToken);
    }

    public async Task<Resultado> CambiarEstadoDeCamaAsync(
        int camaId, bool activa, string actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            // Serializable por la misma razón que al dar de baja una habitación: ver CambiarEstadoAsync.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var cama = await db.Camas.Include(c => c.Habitacion).FirstOrDefaultAsync(c => c.Id == camaId, cancellationToken);
            if (cama is null)
            {
                return Resultado.Falla(MensajeCamaNoExiste);
            }

            if (cama.Activa == activa)
            {
                return Resultado.Ok();
            }

            var nombre = DescripcionDeCama.Nombre(cama.Habitacion.Codigo, cama.Codigo);

            if (!activa && await db.Hospitalizaciones.AnyAsync(h => h.CamaId == camaId && h.FechaEgreso == null, cancellationToken))
            {
                return Resultado.Falla(
                    $"No se puede sacar de servicio la cama {nombre}: tiene un paciente hospitalizado. Registra primero su egreso (Hospitalización).");
            }

            cama.Activa = activa;
            await db.SaveChangesAsync(cancellationToken);

            await auditoria.RegistrarAsync(
                actorId,
                activa ? AccionesAuditoria.CamaEnServicio : AccionesAuditoria.CamaFueraDeServicio,
                "Cama",
                cama.Id.ToString(),
                $"Cama {nombre}",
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

    /// <summary>
    /// El tipo debe existir y estar activo. Una habitación que ya tiene un tipo dado de baja puede conservarlo al editarse
    /// (<paramref name="tipoActualId"/>), pero no se le puede asignar uno dado de baja.
    /// </summary>
    private async Task<string?> ValidarTipoAsync(int tipoId, int? tipoActualId, CancellationToken cancellationToken)
    {
        var tipo = await db.TiposHabitacion
            .AsNoTracking()
            .Where(t => t.Id == tipoId)
            .Select(t => new { t.Activo })
            .FirstOrDefaultAsync(cancellationToken);

        if (tipo is null)
        {
            return "Elige un tipo de habitación válido.";
        }

        return !tipo.Activo && tipoId != tipoActualId
            ? "Ese tipo de habitación está dado de baja. Elige otro, o actívalo primero en «Tipos de habitación»."
            : null;
    }

    private static string? ValidarCodigo(string codigo, string sujeto, int maximo)
    {
        if (codigo.Length == 0)
        {
            return $"Ingresa el código de la {sujeto}.";
        }

        return codigo.Length > maximo ? $"El código no puede pasar de {maximo} caracteres." : null;
    }

    /// <summary>
    /// Guarda los cambios pendientes. Si dos personas crean el mismo código en el mismo instante, ambas pasan la revisión previa,
    /// pero el índice único de la base de datos rechaza a la segunda: aquí se convierte en un mensaje claro y no en una pantalla de error.
    /// </summary>
    private async Task<Resultado> GuardarAsync(string mensajeDuplicado, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflicto(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(mensajeDuplicado);
        }
    }
}
