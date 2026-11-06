using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Services.Auditoria;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// RF-01 (inicio de sesión), RF-03 (usuarios inactivos), RN-08 (auditoría) y bloqueo por intentos fallidos.
/// Nota: el HTML escapa las letras con acento (á → &amp;#xE1;), por eso los mensajes se buscan por palabras sin acento.
/// </summary>
public class LoginTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static HttpClient CrearCliente(MediCoreFactory fabrica) =>
        fabrica.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Credenciales_correctas_inician_sesion_y_dan_acceso_a_las_paginas_protegidas()
    {
        await using var fabrica = db.CrearFabrica();
        var correo = UsuariosDePrueba.CorreoUnico();
        await UsuariosDePrueba.CrearAsync(fabrica.Services, correo);
        var cliente = CrearCliente(fabrica);

        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, UsuariosDePrueba.ContrasenaValida);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location!.OriginalString);

        var inicio = await cliente.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, inicio.StatusCode);
        Assert.Contains("Cerrar", await inicio.Content.ReadAsStringAsync()); // el botón "Cerrar sesión" solo aparece con sesión
    }

    [Fact]
    public async Task Contrasena_incorrecta_no_inicia_sesion_y_queda_en_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        var correo = UsuariosDePrueba.CorreoUnico();
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, correo);
        var cliente = CrearCliente(fabrica);

        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, "ContrasenaEquivocada1");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode); // vuelve a mostrar el formulario
        Assert.Contains("incorrectos", await login.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await cliente.GetAsync("/")).StatusCode); // sigue sin sesión

        await using var contexto = db.CrearContexto();
        var registro = await contexto.RegistrosAuditoria
            .SingleAsync(a => a.UsuarioId == usuario.Id && a.Accion == AccionesAuditoria.LoginFallido);
        Assert.Equal("Usuario", registro.Entidad);
    }

    [Fact]
    public async Task Un_usuario_inactivo_no_puede_iniciar_sesion_ni_con_la_contrasena_correcta()
    {
        await using var fabrica = db.CrearFabrica();
        var correo = UsuariosDePrueba.CorreoUnico();
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, correo, activo: false);
        var cliente = CrearCliente(fabrica);

        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, UsuariosDePrueba.ContrasenaValida);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("incorrectos", await login.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await cliente.GetAsync("/")).StatusCode);

        await using var contexto = db.CrearContexto();
        var registro = await contexto.RegistrosAuditoria
            .SingleAsync(a => a.UsuarioId == usuario.Id && a.Accion == AccionesAuditoria.LoginFallido);
        Assert.Equal("Usuario inactivo", registro.Detalle);
    }

    [Fact]
    public async Task Un_correo_inexistente_recibe_el_mismo_mensaje_y_se_audita_sin_usuario()
    {
        await using var fabrica = db.CrearFabrica();
        var correoInexistente = UsuariosDePrueba.CorreoUnico(); // nadie lo ha creado
        var cliente = CrearCliente(fabrica);

        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correoInexistente, UsuariosDePrueba.ContrasenaValida);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("incorrectos", await login.Content.ReadAsStringAsync());

        await using var contexto = db.CrearContexto();
        var registro = await contexto.RegistrosAuditoria.SingleAsync(a =>
            a.UsuarioId == null && a.Detalle != null && a.Detalle.Contains(correoInexistente));
        Assert.Equal(AccionesAuditoria.LoginFallido, registro.Accion);
    }

    [Fact]
    public async Task Cinco_intentos_fallidos_bloquean_la_cuenta_aunque_despues_se_use_la_contrasena_correcta()
    {
        await using var fabrica = db.CrearFabrica();
        var correo = UsuariosDePrueba.CorreoUnico();
        await UsuariosDePrueba.CrearAsync(fabrica.Services, correo);
        var cliente = CrearCliente(fabrica);

        for (var intento = 0; intento < 5; intento++)
        {
            await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, "ContrasenaEquivocada1");
        }

        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, UsuariosDePrueba.ContrasenaValida);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("bloqueada", await login.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await cliente.GetAsync("/")).StatusCode);
    }
}
