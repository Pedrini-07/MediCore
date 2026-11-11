using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Catalogos;

public class EspecialidadService(AppDbContext db, IAuditService auditoria) : IEspecialidadService
{
    private const string MensajeNoExiste = "La especialidad no existe.";
    private const string MensajeDuplicada = "Ya existe una especialidad con ese nombre.";

    public async Task<Paginado<EspecialidadResumen>> ListarAsync(
        string? busqueda, bool incluirInactivas, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Especialidades.AsNoTracking();

        if (!incluirInactivas)
        {
            consulta = consulta.Where(e => e.Activa);
        }

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(e => e.Nombre.Contains(texto));
        }

        return await consulta
            .OrderBy(e => e.Nombre)
            .Select(e => new EspecialidadResumen(e.Id, e.Nombre, e.Activa))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);
    }

    public Task<EspecialidadResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default) =>
        db.Especialidades
            .AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new EspecialidadResumen(e.Id, e.Nombre, e.Activa))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<EspecialidadResumen>> ListarActivasAsync(
        IReadOnlyCollection<int>? incluirIds = null, CancellationToken cancellationToken = default)
    {
        var extra = incluirIds?.ToList() ?? new List<int>();

        return await db.Especialidades
            .AsNoTracking()
            .Where(e => e.Activa || extra.Contains(e.Id))
            .OrderBy(e => e.Nombre)
            .Select(e => new EspecialidadResumen(e.Id, e.Nombre, e.Activa))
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

        if (await db.Especialidades.AnyAsync(e => e.Nombre == limpio, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicada);
        }

        db.Especialidades.Add(new Especialidad { Nombre = limpio });
        return await GuardarAsync(limpio, idExcluido: 0, cancellationToken);
    }

    public async Task<Resultado> RenombrarAsync(int id, string nombre, CancellationToken cancellationToken = default)
    {
        var especialidad = await db.Especialidades.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (especialidad is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var limpio = Texto.Normalizar(nombre);

        var error = ValidarNombre(limpio);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        if (await db.Especialidades.AnyAsync(e => e.Nombre == limpio && e.Id != id, cancellationToken))
        {
            return Resultado.Falla(MensajeDuplicada);
        }

        especialidad.Nombre = limpio;
        return await GuardarAsync(limpio, idExcluido: id, cancellationToken);
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int id, bool activa, string actorId, CancellationToken cancellationToken = default)
    {
        var especialidad = await db.Especialidades.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (especialidad is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
        if (especialidad.Activa == activa)
        {
            return Resultado.Ok();
        }

        // Un médico activo no puede quedarse con una especialidad desactivada.
        if (!activa)
        {
            var medicosActivos = await db.MedicoEspecialidades.CountAsync(
                me => me.EspecialidadId == id && me.Medico.Activo, cancellationToken);
            if (medicosActivos > 0)
            {
                var cuantos = medicosActivos == 1 ? "1 médico activo" : $"{medicosActivos} médicos activos";
                return Resultado.Falla(
                    $"No se puede desactivar: tiene {cuantos}. Quita esta especialidad de esos médicos (Médicos, Editar) o dalos de baja primero.");
            }
        }

        // Transacción explícita (RNF-05): el cambio y su registro de auditoría se confirman juntos o ninguno.
        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        especialidad.Activa = activa;
        await auditoria.RegistrarAsync(
            actorId,
            activa ? AccionesAuditoria.EspecialidadActivada : AccionesAuditoria.EspecialidadDesactivada,
            "Especialidad",
            especialidad.Id.ToString(),
            especialidad.Nombre,
            cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return Resultado.Ok();
    }

    private static string? ValidarNombre(string nombre)
    {
        if (nombre.Length == 0)
        {
            return "Ingresa el nombre de la especialidad.";
        }

        if (nombre.Length > EspecialidadConfiguration.LongitudMaximaNombre)
        {
            return $"El nombre no puede pasar de {EspecialidadConfiguration.LongitudMaximaNombre} caracteres.";
        }

        return null;
    }

    /// <summary>
    /// Guarda los cambios pendientes. Si dos personas crean el mismo nombre en el mismo instante, ambas pasan la
    /// revisión previa, pero el índice único de la base de datos rechaza a la segunda: aquí se convierte en un
    /// mensaje claro en lugar de una pantalla de error.
    /// <paramref name="idExcluido"/> es la especialidad que se está renombrando (0 al crear), para no compararla consigo misma.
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

            if (await db.Especialidades.AnyAsync(e => e.Nombre == nombre && e.Id != idExcluido, cancellationToken))
            {
                return Resultado.Falla(MensajeDuplicada);
            }

            throw;
        }
    }
}
