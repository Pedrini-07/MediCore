using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Habitaciones;

public class TipoHabitacionService(AppDbContext db, IAuditService auditoria) : ITipoHabitacionService
{
    private const string MensajeNoExiste = "El tipo de habitación no existe.";
    private const string MensajeDuplicado = "Ya existe un tipo de habitación con ese nombre.";

    public async Task<Paginado<TipoHabitacionResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.TiposHabitacion.AsNoTracking();

        if (!incluirInactivos)
        {
            consulta = consulta.Where(t => t.Activo);
        }

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(t => t.Nombre.Contains(texto));
        }

        return await consulta
            .OrderBy(t => t.Nombre)
            .Select(t => new TipoHabitacionResumen(t.Id, t.Nombre, t.Activo, t.Habitaciones.Count(h => h.Activa)))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);
    }

    public Task<TipoHabitacionResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default) =>
        db.TiposHabitacion
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TipoHabitacionResumen(t.Id, t.Nombre, t.Activo, t.Habitaciones.Count(h => h.Activa)))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<TipoHabitacionResumen>> ListarActivosAsync(
        IReadOnlyCollection<int>? incluirIds = null, CancellationToken cancellationToken = default)
    {
        var extra = incluirIds?.ToList() ?? new List<int>();

        return await db.TiposHabitacion
            .AsNoTracking()
            .Where(t => t.Activo || extra.Contains(t.Id))
            .OrderBy(t => t.Nombre)
            .Select(t => new TipoHabitacionResumen(t.Id, t.Nombre, t.Activo, t.Habitaciones.Count(h => h.Activa)))
            .ToListAsync(cancellationToken);
    }

    public async Task<Resultado> CrearAsync(string nombre, CancellationToken cancellationToken = default)
    {
        var limpio = Texto.Normalizar(nombre);

        var error = ValidarNombre(limpio);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.TiposHabitacion.AnyAsync(t => t.Nombre == limpio, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        db.TiposHabitacion.Add(new TipoHabitacion { Nombre = limpio });
        return await GuardarAsync(limpio, idExcluido: 0, cancellationToken);
    }

    public async Task<Resultado> RenombrarAsync(int id, string nombre, CancellationToken cancellationToken = default)
    {
        var tipo = await db.TiposHabitacion.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (tipo is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var limpio = Texto.Normalizar(nombre);

        var error = ValidarNombre(limpio);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.TiposHabitacion.AnyAsync(t => t.Nombre == limpio && t.Id != id, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        tipo.Nombre = limpio;
        return await GuardarAsync(limpio, idExcluido: id, cancellationToken);
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int id, bool activo, string actorId, CancellationToken cancellationToken = default)
    {
        var tipo = await db.TiposHabitacion.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (tipo is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
        if (tipo.Activo == activo)
        {
            return Resultado.Ok();
        }

        // Una habitación activa no puede quedarse con un tipo dado de baja.
        if (!activo)
        {
            var habitaciones = await db.Habitaciones.CountAsync(h => h.TipoHabitacionId == id && h.Activa, cancellationToken);
            if (habitaciones > 0)
            {
                var cuantas = habitaciones == 1 ? "1 habitación activa" : $"{habitaciones} habitaciones activas";
                return Resultado.Falla(
                    $"No se puede dar de baja el tipo «{tipo.Nombre}»: lo usan {cuantas}. Cámbiales el tipo (Habitaciones, Editar) o dalas de baja primero.");
            }
        }

        // Transacción explícita (RNF-05): el cambio y su registro de auditoría se confirman juntos o ninguno.
        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        tipo.Activo = activo;
        await auditoria.RegistrarAsync(
            actorId,
            activo ? AccionesAuditoria.TipoHabitacionActivado : AccionesAuditoria.TipoHabitacionDesactivado,
            "TipoHabitacion",
            tipo.Id.ToString(),
            tipo.Nombre,
            cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return Resultado.Ok();
    }

    private static string? ValidarNombre(string nombre)
    {
        if (nombre.Length == 0)
        {
            return "Ingresa el nombre del tipo de habitación.";
        }

        return nombre.Length > TipoHabitacionConfiguration.LongitudMaximaNombre
            ? $"El nombre no puede pasar de {TipoHabitacionConfiguration.LongitudMaximaNombre} caracteres."
            : null;
    }

    /// <summary>
    /// Guarda los cambios pendientes. Si dos personas crean el mismo nombre en el mismo instante, ambas pasan la revisión previa,
    /// pero el índice único de la base de datos rechaza a la segunda: aquí se convierte en un mensaje claro y no en una pantalla de error.
    /// <paramref name="idExcluido"/> es el tipo que se está renombrando (0 al crear), para no compararlo consigo mismo.
    /// </summary>
    private async Task<Resultado> GuardarAsync(string nombre, int idExcluido, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();

            if (await db.TiposHabitacion.AnyAsync(t => t.Nombre == nombre && t.Id != idExcluido, cancellationToken))
            {
                return Resultado.Falla(MensajeDuplicado);
            }

            throw;
        }
    }
}
