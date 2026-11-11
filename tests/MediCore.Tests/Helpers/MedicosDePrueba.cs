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
}
