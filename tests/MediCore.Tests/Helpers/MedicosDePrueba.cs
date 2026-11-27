using System.Globalization;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Helpers;

/// <summary>
/// Prepara especialidades y médicos escribiendo directo en la base de datos (sin pasar por los servicios),
/// para que cada prueba parta de la situación que necesita sin depender de las reglas que se están probando.
/// </summary>
public static class MedicosDePrueba
{
    public static async Task<int> CrearEspecialidadAsync(IServiceProvider servicios, string? nombre = null, bool activa = true)
    {
        using var alcance = servicios.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();

        var especialidad = new Especialidad { Nombre = nombre ?? $"Esp {Guid.NewGuid():N}", Activa = activa };
        db.Especialidades.Add(especialidad);
        await db.SaveChangesAsync();

        return especialidad.Id;
    }

    /// <summary>
    /// Crea un usuario con rol Médico y su perfil de médico. Devuelve el usuario y el id del médico.
    /// <paramref name="otrasEspecialidades"/> agrega más especialidades además de la primera.
    /// </summary>
    public static async Task<(ApplicationUser Usuario, int MedicoId)> CrearMedicoAsync(
        IServiceProvider servicios,
        int especialidadId,
        string nombre = "Médico de prueba",
        bool activo = true,
        bool usuarioActivo = true,
        IEnumerable<int>? otrasEspecialidades = null)
    {
        var usuario = await UsuariosDePrueba.CrearAsync(
            servicios, UsuariosDePrueba.CorreoUnico(), Roles.Medico, activo: usuarioActivo, nombre: nombre);

        using var alcance = servicios.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();

        var medico = new Medico
        {
            UsuarioId = usuario.Id,
            Activo = activo,
            Especialidades = new[] { especialidadId }
                .Concat(otrasEspecialidades ?? Array.Empty<int>())
                .Distinct()
                .Select(id => new MedicoEspecialidad { EspecialidadId = id })
                .ToList(),
        };
        db.Medicos.Add(medico);
        await db.SaveChangesAsync();

        return (usuario, medico.Id);
    }

    /// <summary>
    /// Para pruebas de servicios (sin arrancar la aplicación): crea una especialidad, un usuario y el perfil de médico directo en la
    /// base de datos. Devuelve el id del usuario y el del médico. No crea contraseña: no sirve para iniciar sesión.
    /// </summary>
    public static async Task<(string UsuarioId, int MedicoId)> CrearDirectoAsync(
        TestDatabase db, string nombre = "Médico de prueba", bool activo = true, bool usuarioActivo = true)
    {
        await using var contexto = db.CrearContexto();

        var especialidad = new Especialidad { Nombre = $"Esp {Guid.NewGuid():N}", Activa = true };
        var usuario = new ApplicationUser
        {
            UserName = UsuariosDePrueba.CorreoUnico(),
            NombreCompleto = nombre,
            Activo = usuarioActivo,
        };
        contexto.Especialidades.Add(especialidad);
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();

        var medico = new Medico
        {
            UsuarioId = usuario.Id,
            Activo = activo,
            Especialidades = [new MedicoEspecialidad { EspecialidadId = especialidad.Id }],
        };
        contexto.Medicos.Add(medico);
        await contexto.SaveChangesAsync();

        return (usuario.Id, medico.Id);
    }

    /// <summary>Agrega un bloque de horario semanal directo en la base de datos. Las horas se escriben como "09:00".</summary>
    public static async Task AgregarBloqueAsync(TestDatabase db, int medicoId, DayOfWeek dia, string inicio, string fin)
    {
        await using var contexto = db.CrearContexto();
        contexto.HorariosMedico.Add(new HorarioMedico
        {
            MedicoId = medicoId,
            DiaSemana = dia,
            HoraInicio = TimeOnly.Parse(inicio, CultureInfo.InvariantCulture),
            HoraFin = TimeOnly.Parse(fin, CultureInfo.InvariantCulture),
        });
        await contexto.SaveChangesAsync();
    }
}
