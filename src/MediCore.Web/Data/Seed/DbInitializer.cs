using MediCore.Web.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Se ejecuta al arrancar la aplicación: deja la base de datos al día y con los datos mínimos.
/// </summary>
public static class DbInitializer
{
    public static async Task InicializarAsync(IServiceProvider servicios)
    {
        var contexto = servicios.GetRequiredService<AppDbContext>();
        await contexto.Database.MigrateAsync();

        var configuracion = servicios.GetRequiredService<IConfiguration>();
        var roleManager = servicios.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = servicios.GetRequiredService<UserManager<ApplicationUser>>();

        await IdentitySeeder.SembrarRolesAsync(roleManager);

        var correo = configuracion["Seed:AdminEmail"]
            ?? throw new InvalidOperationException("Falta la configuración 'Seed:AdminEmail'.");
        var nombre = configuracion["Seed:AdminNombre"] ?? "Administrador del sistema";
        var contrasena = configuracion["Seed:AdminPassword"];

        await IdentitySeeder.SembrarAdministradorAsync(userManager, correo, nombre, contrasena);
    }
}
