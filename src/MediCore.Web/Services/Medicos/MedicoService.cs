using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Medicos;

public class MedicoService(AppDbContext db, IAuditService auditoria, TimeProvider reloj) : IMedicoService
{
    private const string MensajeNoExiste = "El médico no existe.";
    private const string MensajeYaEsMedico = "Este usuario ya tiene un perfil de médico.";
    private const string MensajeSinEspecialidades = "Selecciona al menos una especialidad.";
    private const string MensajeEspecialidadNoExiste = "Alguna de las especialidades seleccionadas no existe.";

    // Lo que devuelve la consulta principal de la lista; las especialidades se consultan aparte (ver ListarAsync).
    private sealed record FilaMedico(int Id, string UsuarioId, string Nombre, string Correo, bool Activo, bool UsuarioActivo);

    public async Task<Paginado<MedicoResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Medicos.AsNoTracking();

        if (!incluirInactivos)
        {
            consulta = consulta.Where(m => m.Activo);
        }

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(m =>
                m.Usuario.NombreCompleto.Contains(texto)
                || m.Usuario.Email!.Contains(texto)
                || m.Especialidades.Any(e => e.Especialidad.Nombre.Contains(texto)));
        }

        var filas = await consulta
            .OrderBy(m => m.Usuario.NombreCompleto)
            .ThenBy(m => m.Id)
            .Select(m => new FilaMedico(
                m.Id, m.UsuarioId, m.Usuario.NombreCompleto, m.Usuario.Email ?? string.Empty, m.Activo, m.Usuario.Activo))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);

        // Las especialidades se consultan aparte, solo para los médicos de esta página
        // (una consulta más, pero sencilla de entender; el mismo patrón que los roles en UsuarioService).
        var porMedico = await CargarEspecialidadesAsync(filas.Elementos.Select(f => f.Id).ToList(), cancellationToken);

        return filas.Convertir(f => new MedicoResumen(
            f.Id, f.UsuarioId, f.Nombre, f.Correo, EspecialidadesDe(porMedico, f.Id), f.Activo, f.UsuarioActivo));
    }

    public async Task<MedicoResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default)
    {
        var fila = await db.Medicos
            .AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new FilaMedico(
                m.Id, m.UsuarioId, m.Usuario.NombreCompleto, m.Usuario.Email ?? string.Empty, m.Activo, m.Usuario.Activo))
            .FirstOrDefaultAsync(cancellationToken);

        if (fila is null)
        {
            return null;
        }

        var porMedico = await CargarEspecialidadesAsync([fila.Id], cancellationToken);

        return new MedicoResumen(
            fila.Id, fila.UsuarioId, fila.Nombre, fila.Correo, EspecialidadesDe(porMedico, fila.Id), fila.Activo, fila.UsuarioActivo);
    }

    public async Task<MedicoResumen?> ObtenerPorUsuarioAsync(string usuarioId, CancellationToken cancellationToken = default)
    {
        var id = await db.Medicos
            .AsNoTracking()
            .Where(m => m.UsuarioId == usuarioId)
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return id is null ? null : await ObtenerAsync(id.Value, cancellationToken);
    }

    public async Task<IReadOnlyList<MedicoResumen>> ListarActivosAsync(CancellationToken cancellationToken = default)
    {
        var filas = await db.Medicos
            .AsNoTracking()
            .Where(m => m.Activo)
            .OrderBy(m => m.Usuario.NombreCompleto)
            .ThenBy(m => m.Id)
            .Select(m => new FilaMedico(
                m.Id, m.UsuarioId, m.Usuario.NombreCompleto, m.Usuario.Email ?? string.Empty, m.Activo, m.Usuario.Activo))
            .ToListAsync(cancellationToken);

        var porMedico = await CargarEspecialidadesAsync(filas.Select(f => f.Id).ToList(), cancellationToken);

        return filas
            .Select(f => new MedicoResumen(
                f.Id, f.UsuarioId, f.Nombre, f.Correo, EspecialidadesDe(porMedico, f.Id), f.Activo, f.UsuarioActivo))
            .ToList();
    }

    public Task<int> ContarDadosDeBajaAsync(CancellationToken cancellationToken = default) =>
        db.Medicos.CountAsync(m => !m.Activo, cancellationToken);

    public async Task<IReadOnlyList<UsuarioDisponible>> ListarUsuariosDisponiblesAsync(
        CancellationToken cancellationToken = default) =>
        await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.Medico
                      && u.Activo
                      && !db.Medicos.Any(m => m.UsuarioId == u.Id)
                orderby u.NombreCompleto
                select new UsuarioDisponible(u.Id, u.NombreCompleto, u.Email ?? string.Empty))
            .ToListAsync(cancellationToken);

    public async Task<Resultado> CrearAsync(NuevoMedico datos, string actorId)
    {
        var usuario = string.IsNullOrWhiteSpace(datos.UsuarioId)
            ? null
            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == datos.UsuarioId);

        if (usuario is null)
        {
            return Resultado.Falla("El usuario no existe.");
        }

        if (!usuario.Activo)
        {
            return Resultado.Falla("El usuario está desactivado.");
        }

        if (!await TieneRolMedicoAsync(usuario.Id))
        {
            return Resultado.Falla("El usuario seleccionado no tiene el rol de Médico.");
        }

        if (await db.Medicos.AnyAsync(m => m.UsuarioId == usuario.Id))
        {
            return Resultado.Falla(MensajeYaEsMedico);
        }

        var ids = datos.EspecialidadIds.Distinct().ToList();
        var (especialidades, error) = await ValidarEspecialidadesNuevasAsync(ids, exigirAlMenosUna: true);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        try
        {
            // Crear el perfil y auditarlo es una sola operación (RNF-05).
            await using var transaccion = await db.Database.BeginTransactionAsync();

            var medico = new Medico
            {
                UsuarioId = usuario.Id,
                Especialidades = especialidades.Select(e => new MedicoEspecialidad { EspecialidadId = e.Id }).ToList(),
            };
            db.Medicos.Add(medico);
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.MedicoCreado,
                "Medico",
                medico.Id.ToString(),
                $"{usuario.NombreCompleto} - {Nombres(especialidades)}");

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (DbUpdateException)
        {
            // Si dos personas vinculan al mismo usuario en el mismo instante, ambas pasan la revisión de arriba,
            // pero el índice único de la base de datos rechaza a la segunda: se convierte en un mensaje claro.
            db.ChangeTracker.Clear();

            if (await db.Medicos.AnyAsync(m => m.UsuarioId == usuario.Id))
            {
                return Resultado.Falla(MensajeYaEsMedico);
            }

            throw;
        }
    }

    public async Task<Resultado> CambiarEspecialidadesAsync(EdicionMedico datos, string actorId)
    {
        var medico = await db.Medicos
            .Include(m => m.Especialidades).ThenInclude(me => me.Especialidad)
            .FirstOrDefaultAsync(m => m.Id == datos.Id);
        if (medico is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var ids = datos.EspecialidadIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            // Quitar la última especialidad dejaría a un médico sin especialidad. Si de verdad ya no atiende, se le da de baja.
            return Resultado.Falla("Un médico debe tener al menos una especialidad. Si ya no atiende, dalo de baja.");
        }

        var actuales = medico.Especialidades.Select(me => me.EspecialidadId).ToHashSet();
        var porAgregarIds = ids.Where(id => !actuales.Contains(id)).ToList();
        var porQuitar = medico.Especialidades.Where(me => !ids.Contains(me.EspecialidadId)).ToList();

        // Elegir exactamente lo que ya tenía no es un error, pero tampoco debe ensuciar la auditoría.
        if (porAgregarIds.Count == 0 && porQuitar.Count == 0)
        {
            return Resultado.Ok();
        }

        // Solo las que se AGREGAN deben estar activas: las que ya tenía se conservan tal cual.
        var (porAgregar, error) = await ValidarEspecialidadesNuevasAsync(porAgregarIds, exigirAlMenosUna: false);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        await using var transaccion = await db.Database.BeginTransactionAsync();

        db.MedicoEspecialidades.RemoveRange(porQuitar);
        foreach (var especialidad in porAgregar)
        {
            medico.Especialidades.Add(new MedicoEspecialidad { MedicoId = medico.Id, EspecialidadId = especialidad.Id });
        }

        var cambios = new List<string>();
        if (porAgregar.Count > 0)
        {
            cambios.Add($"agregó {Nombres(porAgregar)}");
        }
        if (porQuitar.Count > 0)
        {
            cambios.Add($"quitó {string.Join(", ", porQuitar.Select(me => me.Especialidad.Nombre).Order())}");
        }

        await auditoria.RegistrarAsync(
            actorId,
            AccionesAuditoria.MedicoEspecialidadesCambiadas,
            "Medico",
            medico.Id.ToString(),
            string.Join("; ", cambios));

        await transaccion.CommitAsync();
        return Resultado.Ok();
    }

    public async Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId)
    {
        var medico = await db.Medicos.FirstOrDefaultAsync(m => m.Id == id);
        if (medico is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
        if (medico.Activo == activo)
        {
            return Resultado.Ok();
        }

        if (activo)
        {
            // Un médico activo debe tener especialidades y todas activas; si no, el catálogo quedaría incoherente.
            var nombres = await db.MedicoEspecialidades
                .Where(me => me.MedicoId == id)
                .Select(me => new { me.Especialidad.Nombre, me.Especialidad.Activa })
                .ToListAsync();

            if (nombres.Count == 0)
            {
                return Resultado.Falla("No se puede reactivar: el médico no tiene especialidades. Asígnale una en Editar.");
            }

            var desactivadas = nombres.Where(n => !n.Activa).Select(n => n.Nombre).Order().ToList();
            if (desactivadas.Count > 0)
            {
                var una = desactivadas.Count == 1;
                return Resultado.Falla(
                    $"No se puede reactivar: {(una ? "la especialidad" : "las especialidades")} {string.Join(", ", desactivadas)} " +
                    $"{(una ? "está desactivada" : "están desactivadas")}. " +
                    $"Reactívala desde Especialidades o quítala del médico en Editar.");
            }
        }
        else
        {
            // Dar de baja a un médico con citas por venir las dejaría sin quien las atienda: se bloquea (docs/decisiones.md, sección 4).
            var futuras = await db.Citas
                .Where(c => c.MedicoId == id)
                .Futuras(reloj.GetLocalNow().DateTime)
                .CountAsync();

            if (futuras > 0)
            {
                return Resultado.Falla(
                    $"No se puede dar de baja al médico: tiene {Agenda.DescribirFuturas(futuras)}. Cancélalas o reprográmalas primero.");
            }
        }

        var nombre = await db.Users
            .Where(u => u.Id == medico.UsuarioId)
            .Select(u => u.NombreCompleto)
            .FirstAsync();

        await using var transaccion = await db.Database.BeginTransactionAsync();

        medico.Activo = activo;
        await auditoria.RegistrarAsync(
            actorId,
            activo ? AccionesAuditoria.MedicoActivado : AccionesAuditoria.MedicoDesactivado,
            "Medico",
            medico.Id.ToString(),
            nombre);

        await transaccion.CommitAsync();
        return Resultado.Ok();
    }

    /// <summary>
    /// Comprueba que las especialidades existan y estén activas. Devuelve las encontradas (ordenadas por nombre)
    /// o el mensaje del primer problema.
    /// </summary>
    private async Task<(List<Especialidad> Especialidades, string? Error)> ValidarEspecialidadesNuevasAsync(
        List<int> ids, bool exigirAlMenosUna)
    {
        if (ids.Count == 0)
        {
            return (new List<Especialidad>(), exigirAlMenosUna ? MensajeSinEspecialidades : null);
        }

        var encontradas = await db.Especialidades
            .AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .OrderBy(e => e.Nombre)
            .ToListAsync();

        if (encontradas.Count != ids.Count)
        {
            return (new List<Especialidad>(), MensajeEspecialidadNoExiste);
        }

        var desactivada = encontradas.FirstOrDefault(e => !e.Activa);
        if (desactivada is not null)
        {
            return (new List<Especialidad>(), $"La especialidad {desactivada.Nombre} está desactivada.");
        }

        return (encontradas, null);
    }

    private async Task<Dictionary<int, List<EspecialidadResumen>>> CargarEspecialidadesAsync(
        List<int> medicoIds, CancellationToken cancellationToken)
    {
        var filas = await db.MedicoEspecialidades
            .AsNoTracking()
            .Where(me => medicoIds.Contains(me.MedicoId))
            .OrderBy(me => me.Especialidad.Nombre)
            .Select(me => new { me.MedicoId, me.EspecialidadId, me.Especialidad.Nombre, me.Especialidad.Activa })
            .ToListAsync(cancellationToken);

        return filas
            .GroupBy(f => f.MedicoId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(f => new EspecialidadResumen(f.EspecialidadId, f.Nombre, f.Activa)).ToList());
    }

    private static IReadOnlyList<EspecialidadResumen> EspecialidadesDe(
        Dictionary<int, List<EspecialidadResumen>> porMedico, int medicoId)
    {
        if (porMedico.TryGetValue(medicoId, out var lista))
        {
            return lista;
        }

        return new List<EspecialidadResumen>();
    }

    private static string Nombres(IEnumerable<Especialidad> especialidades) =>
        string.Join(", ", especialidades.Select(e => e.Nombre));

    private Task<bool> TieneRolMedicoAsync(string usuarioId) =>
        (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ur.UserId == usuarioId && r.Name == Roles.Medico
            select ur.UserId
        ).AnyAsync();
}
