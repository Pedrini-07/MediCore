using System.Net;
using MediCore.Web.Authorization;
using MediCore.Web.Data.Seed;
using MediCore.Web.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Helpers;

/// <summary>Utilidades para crear usuarios e iniciar sesión en las pruebas.</summary>
public static class UsuariosDePrueba
{
    /// <summary>Cumple la política de contraseñas (mínimo 8, mayúscula, minúscula y número).</summary>
    public const string ContrasenaValida = "Prueba123";

    /// <summary>Un correo distinto en cada llamada, para que las pruebas no choquen entre sí.</summary>
    public static string CorreoUnico() => $"usuario-{Guid.NewGuid():N}@medicore.test";

    public static async Task<ApplicationUser> CrearAsync(
        IServiceProvider servicios,
        string correo,
        string rol = Roles.Recepcion,
        string contrasena = ContrasenaValida,
        bool activo = true,
        string nombre = "Usuario de prueba")
    {
        using var alcance = servicios.CreateScope();
        var roleManager = alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await IdentitySeeder.SembrarRolesAsync(roleManager);

        var usuario = new ApplicationUser
        {
            UserName = correo,
            Email = correo,
            NombreCompleto = nombre,
            Activo = activo,
        };

        var creacion = await userManager.CreateAsync(usuario, contrasena);
        if (!creacion.Succeeded)
        {
            throw new InvalidOperationException(
                "No se pudo crear el usuario de prueba: " + string.Join("; ", creacion.Errors.Select(e => e.Description)));
        }

        var asignacion = await userManager.AddToRoleAsync(usuario, rol);
        if (!asignacion.Succeeded)
        {
            throw new InvalidOperationException(
                "No se pudo asignar el rol de prueba: " + string.Join("; ", asignacion.Errors.Select(e => e.Description)));
        }

        return usuario;
    }

    /// <summary>
    /// Cliente HTTP que NO sigue las redirecciones: así las pruebas pueden ver la redirección en sí
    /// (por ejemplo "te mando al login" o "acceso denegado") en lugar de la página a la que lleva.
    /// </summary>
    public static HttpClient CrearCliente(MediCoreFactory fabrica) =>
        fabrica.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>
    /// Hace lo mismo que un navegador: pide la página de login, toma el token antifalsificación del formulario
    /// y envía el formulario. El cliente debe conservar las cookies (es lo normal en los clientes de la fábrica).
    /// </summary>
    public static Task<HttpResponseMessage> IniciarSesionAsync(HttpClient cliente, string correo, string contrasena) =>
        FormulariosHttp.EnviarAsync(cliente, "/Account/Login", "/Account/Login", new Dictionary<string, string>
        {
            ["Correo"] = correo,
            ["Contrasena"] = contrasena,
        });

    /// <summary>Crea un usuario con el rol indicado, inicia sesión con él y devuelve el cliente ya autenticado.</summary>
    public static async Task<(HttpClient Cliente, ApplicationUser Usuario)> IniciarSesionComoAsync(
        MediCoreFactory fabrica, string rol)
    {
        var correo = CorreoUnico();
        var usuario = await CrearAsync(fabrica.Services, correo, rol);
        var cliente = CrearCliente(fabrica);

        var login = await IniciarSesionAsync(cliente, correo, ContrasenaValida);
        if (login.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"No se pudo iniciar sesión como {rol} (respuesta {(int)login.StatusCode}).");
        }

        return (cliente, usuario);
    }
}
