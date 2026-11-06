using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>RN-06: las notificaciones no se duplican innecesariamente (en el servicio y en la base de datos).</summary>
public class NotificacionServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 6, 9, 30, 0));

    private async Task<string> CrearUsuarioAsync()
    {
        await using var contexto = db.CrearContexto();
        var usuario = new ApplicationUser
        {
            UserName = $"destino-{Guid.NewGuid():N}@medicore.test",
            NombreCompleto = "Destinatario de prueba",
        };
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();
        return usuario.Id;
    }

    private static Task<bool> CrearAsync(AppDbContext contexto, string usuarioId, string? clave) =>
        new NotificacionService(contexto, Reloj).CrearAsync(usuarioId, "TIPO_DE_PRUEBA", "Mensaje de prueba", clave);

    [Fact]
    public async Task Sin_clave_siempre_crea_la_notificacion()
    {
        var usuarioId = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        Assert.True(await CrearAsync(contexto, usuarioId, null));
        Assert.True(await CrearAsync(contexto, usuarioId, null));

        Assert.Equal(2, await contexto.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId));
    }

    [Fact]
    public async Task No_crea_otra_mientras_exista_una_sin_leer_con_la_misma_clave()
    {
        var usuarioId = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        Assert.True(await CrearAsync(contexto, usuarioId, "STOCK_MINIMO:1"));
        Assert.False(await CrearAsync(contexto, usuarioId, "STOCK_MINIMO:1"));

        Assert.Equal(1, await contexto.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId));
    }

    [Fact]
    public async Task Vuelve_a_crearla_cuando_la_anterior_ya_fue_leida()
    {
        var usuarioId = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        Assert.True(await CrearAsync(contexto, usuarioId, "STOCK_MINIMO:2"));

        await contexto.Notificaciones
            .Where(n => n.UsuarioDestinoId == usuarioId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.Leida, true));

        Assert.True(await CrearAsync(contexto, usuarioId, "STOCK_MINIMO:2"));
        Assert.Equal(2, await contexto.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId));
    }

    [Fact]
    public async Task La_misma_clave_si_se_crea_para_otro_usuario()
    {
        var primero = await CrearUsuarioAsync();
        var segundo = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        Assert.True(await CrearAsync(contexto, primero, "STOCK_MINIMO:3"));
        Assert.True(await CrearAsync(contexto, segundo, "STOCK_MINIMO:3"));
    }

    [Fact]
    public async Task La_base_de_datos_tambien_impide_duplicados_sin_leer_aunque_se_salte_el_servicio()
    {
        var usuarioId = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        contexto.Notificaciones.AddRange(
            NuevaNotificacion(usuarioId, "STOCK_MINIMO:4"),
            NuevaNotificacion(usuarioId, "STOCK_MINIMO:4"));

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }

    private static Notificacion NuevaNotificacion(string usuarioId, string clave) => new()
    {
        UsuarioDestinoId = usuarioId,
        Tipo = "TIPO_DE_PRUEBA",
        Mensaje = "Mensaje de prueba",
        Fecha = Reloj.GetLocalNow().DateTime,
        ClaveDeduplicacion = clave,
    };
}
