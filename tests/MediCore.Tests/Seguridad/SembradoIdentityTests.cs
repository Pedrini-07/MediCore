using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Data.Seed;
using MediCore.Web.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// RF-02 (roles), RNF-01 (contraseñas con hash) y la política de contraseñas configurada en Program.cs.
/// </summary>
public class SembradoIdentityTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Se_crean_los_seis_roles_y_repetir_el_sembrado_no_los_duplica()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var roleManager = alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        await IdentitySeeder.SembrarRolesAsync(roleManager);
        await IdentitySeeder.SembrarRolesAsync(roleManager); // la segunda vez no debe fallar ni duplicar

        var nombres = await roleManager.Roles.Select(r => r.Name!).ToListAsync();
        Assert.Equal(6, Roles.Todos.Count);
        foreach (var rol in Roles.Todos)
        {
            Assert.Equal(1, nombres.Count(n => n == rol));
        }
    }

    [Fact]
    public async Task El_administrador_se_crea_con_rol_Administrador_y_la_contrasena_nunca_se_guarda_en_texto_plano()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var roleManager = alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var correo = UsuariosDePrueba.CorreoUnico();

        await IdentitySeeder.SembrarRolesAsync(roleManager);
        await IdentitySeeder.SembrarAdministradorAsync(userManager, correo, "Administrador de prueba", "Prueba123");

        var administrador = await userManager.FindByEmailAsync(correo);
        Assert.NotNull(administrador);
        Assert.True(administrador.Activo);
        Assert.True(await userManager.IsInRoleAsync(administrador, Roles.Administrador));

        // RNF-01: lo guardado es un hash, no la contraseña; aun así la contraseña correcta se verifica.
        Assert.False(string.IsNullOrEmpty(administrador.PasswordHash));
        Assert.NotEqual("Prueba123", administrador.PasswordHash);
        Assert.DoesNotContain("Prueba123", administrador.PasswordHash);
        Assert.True(await userManager.CheckPasswordAsync(administrador, "Prueba123"));
    }

    [Fact]
    public async Task Repetir_el_sembrado_no_duplica_al_administrador_ni_cambia_su_contrasena()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var roleManager = alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var correo = UsuariosDePrueba.CorreoUnico();

        await IdentitySeeder.SembrarRolesAsync(roleManager);
        await IdentitySeeder.SembrarAdministradorAsync(userManager, correo, "Administrador de prueba", "Prueba123");
        await IdentitySeeder.SembrarAdministradorAsync(userManager, correo, "Administrador de prueba", "OtraClave456");

        await using var contexto = db.CrearContexto();
        Assert.Equal(1, await contexto.Users.CountAsync(u => u.Email == correo));

        var administrador = await userManager.FindByEmailAsync(correo);
        Assert.True(await userManager.CheckPasswordAsync(administrador!, "Prueba123"));
        Assert.False(await userManager.CheckPasswordAsync(administrador!, "OtraClave456"));
    }

    [Fact]
    public async Task Si_falta_la_contrasena_inicial_el_sembrado_falla_con_un_mensaje_claro()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            IdentitySeeder.SembrarAdministradorAsync(userManager, UsuariosDePrueba.CorreoUnico(), "Sin clave", null));

        Assert.Contains("user-secrets", error.Message);
    }

    [Theory]
    [InlineData("corta1A")]        // menos de 8 caracteres
    [InlineData("sinmayuscula1")]  // sin mayúscula
    [InlineData("SINMINUSCULA1")]  // sin minúscula
    [InlineData("SinNumeroAqui")]  // sin dígito
    public async Task Las_contrasenas_debiles_son_rechazadas(string contrasena)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var correo = UsuariosDePrueba.CorreoUnico();
        var usuario = new ApplicationUser { UserName = correo, Email = correo, NombreCompleto = "Prueba" };

        var resultado = await userManager.CreateAsync(usuario, contrasena);

        Assert.False(resultado.Succeeded);
    }
}
