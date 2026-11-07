using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Services.Usuarios;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// RF-03 y RF-02: desactivar un usuario o cambiarle el rol surte efecto de inmediato, aunque ya tenga la sesión abierta.
/// Depende de SecurityStampValidatorOptions.ValidationInterval = 0 en Program.cs.
/// </summary>
public class SesionesTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Desactivar_a_un_usuario_le_cierra_la_sesion_que_ya_tenia_abierta()
    {
        await using var fabrica = db.CrearFabrica();
        var (clienteDelAdmin, admin) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (clienteDeRecepcion, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        Assert.Equal(HttpStatusCode.OK, (await clienteDeRecepcion.GetAsync("/Especialidades")).StatusCode); // sesión válida

        using (var alcance = fabrica.Services.CreateScope())
        {
            var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
            Assert.True((await servicio.CambiarEstadoAsync(recepcion.Id, false, admin.Id)).Exito);
        }

        var despues = await clienteDeRecepcion.GetAsync("/Especialidades");
        Assert.Equal(HttpStatusCode.Redirect, despues.StatusCode);
        Assert.Contains("/Account/Login", despues.Headers.Location!.OriginalString);

        // El administrador, que no fue desactivado, sigue con su sesión.
        Assert.Equal(HttpStatusCode.OK, (await clienteDelAdmin.GetAsync("/Usuarios")).StatusCode);
    }

    [Fact]
    public async Task Cambiar_el_rol_de_un_usuario_surte_efecto_en_su_siguiente_peticion_sin_volver_a_entrar()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, admin) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var antes = await cliente.GetAsync("/Especialidades/Create");
        Assert.Equal(HttpStatusCode.Redirect, antes.StatusCode); // Recepción no puede crear especialidades
        Assert.Contains("/Account/AccessDenied", antes.Headers.Location!.OriginalString);

        using (var alcance = fabrica.Services.CreateScope())
        {
            var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
            var cambio = await servicio.EditarAsync(new EdicionUsuario(usuario.Id, "Usuario de prueba", Roles.Administrador), admin.Id);
            Assert.True(cambio.Exito);
        }

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/Especialidades/Create")).StatusCode);
    }
}
