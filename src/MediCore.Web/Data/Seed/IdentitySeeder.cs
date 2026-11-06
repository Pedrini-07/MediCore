using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Crea los datos mínimos para poder entrar al sistema: los seis roles y un administrador.
/// Es "idempotente": se puede ejecutar muchas veces y el resultado es el mismo (no duplica nada).
/// </summary>
public static class IdentitySeeder
{
    public static async Task SembrarRolesAsync(RoleManager<IdentityRole> roleManager)
    {
        foreach (var rol in Roles.Todos)
        {
            if (await roleManager.RoleExistsAsync(rol))
            {
                continue;
            }

            var resultado = await roleManager.CreateAsync(new IdentityRole(rol));
            if (!resultado.Succeeded)
            {
                throw new InvalidOperationException($"No se pudo crear el rol '{rol}': {Describir(resultado)}");
            }
        }
    }

    /// <summary>
    /// Crea el administrador inicial si no existe. Si ya existe, no toca su contraseña.
    /// La contraseña viene de la configuración (User Secrets), nunca del código fuente.
    /// </summary>
    public static async Task SembrarAdministradorAsync(
        UserManager<ApplicationUser> userManager,
        string correo,
        string nombreCompleto,
        string? contrasena)
    {
        var administrador = await userManager.FindByEmailAsync(correo);

        if (administrador is null)
        {
            if (string.IsNullOrWhiteSpace(contrasena))
            {
                throw new InvalidOperationException(
                    "Todavía no existe el usuario administrador y falta su contraseña inicial. " +
                    "Configúrala con: dotnet user-secrets set \"Seed:AdminPassword\" \"<contraseña>\" --project src/MediCore.Web");
            }

            administrador = new ApplicationUser
            {
                UserName = correo,
                Email = correo,
                EmailConfirmed = true,
                NombreCompleto = nombreCompleto,
                Activo = true,
            };

            var creacion = await userManager.CreateAsync(administrador, contrasena);
            if (!creacion.Succeeded)
            {
                throw new InvalidOperationException(
                    $"No se pudo crear el administrador: {Describir(creacion)}. " +
                    "Si el motivo es la contraseña, revisa que 'Seed:AdminPassword' tenga mínimo 8 caracteres con mayúscula, " +
                    "minúscula y número (puedes ver lo guardado con: dotnet user-secrets list --project src/MediCore.Web).");
            }
        }

        if (!await userManager.IsInRoleAsync(administrador, Roles.Administrador))
        {
            var asignacion = await userManager.AddToRoleAsync(administrador, Roles.Administrador);
            if (!asignacion.Succeeded)
            {
                throw new InvalidOperationException($"No se pudo asignar el rol de administrador: {Describir(asignacion)}");
            }
        }
    }

    private static string Describir(IdentityResult resultado) =>
        string.Join("; ", resultado.Errors.Select(e => $"{e.Code}: {e.Description}"));
}
