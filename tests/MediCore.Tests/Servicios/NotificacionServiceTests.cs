using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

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

    [Fact]
    public async Task Un_duplicado_rechazado_por_la_base_de_datos_se_reconoce_como_clave_duplicada()
    {
        var usuarioId = await CrearUsuarioAsync();

        await using var contexto = db.CrearContexto();
        contexto.Notificaciones.AddRange(
            NuevaNotificacion(usuarioId, "STOCK_MINIMO:5"),
            NuevaNotificacion(usuarioId, "STOCK_MINIMO:5"));

        var error = await Assert.ThrowsAnyAsync<DbUpdateException>(() => contexto.SaveChangesAsync());

        Assert.True(Concurrencia.EsClaveDuplicada(error));
        Assert.True(Concurrencia.EsConflicto(error));
    }

    [Fact]
    public void Otros_errores_no_se_confunden_con_una_clave_duplicada()
    {
        Assert.False(Concurrencia.EsClaveDuplicada(new InvalidOperationException("otro error")));
        Assert.False(Concurrencia.EsClaveDuplicada(new DbUpdateException("sin detalle de SQL", new InvalidOperationException())));
    }

    [Fact]
    public async Task Si_otro_proceso_la_crea_justo_entre_la_revision_y_el_guardado_responde_false_sin_fallar()
    {
        // La carrera que RN-06 deja a la base de datos: el servicio revisa y NO la encuentra, pero antes de que guarde, otro proceso la guarda.
        // Se provoca a propósito: el interceptor inserta la notificación competidora justo cuando el servicio está por guardar la suya.
        var usuarioId = await CrearUsuarioAsync();
        const string clave = "STOCK_MINIMO:6";

        var competidor = new InsertaAntesDeGuardar(async () =>
        {
            await using var otroProceso = db.CrearContexto();
            otroProceso.Notificaciones.Add(NuevaNotificacion(usuarioId, clave));
            await otroProceso.SaveChangesAsync();
        });
        var opciones = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(db.ConnectionString).AddInterceptors(competidor).Options;

        await using var contexto = new AppDbContext(opciones);

        var creada = await CrearAsync(contexto, usuarioId, clave);

        Assert.False(creada);
        Assert.True(competidor.Ejecutado);
        Assert.Equal(1, await contexto.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId && n.ClaveDeduplicacion == clave));

        // La fila rechazada no se queda pendiente en el contexto: si se sigue usando, la siguiente notificación se guarda sin problema.
        Assert.Empty(contexto.ChangeTracker.Entries<Notificacion>());
        Assert.True(await CrearAsync(contexto, usuarioId, "STOCK_MINIMO:7"));
        Assert.Equal(2, await contexto.Notificaciones.CountAsync(n => n.UsuarioDestinoId == usuarioId));
    }

    /// <summary>Ejecuta una acción justo antes del primer guardado del contexto: sirve para simular a "otro proceso" que se adelanta.</summary>
    private sealed class InsertaAntesDeGuardar(Func<Task> accion) : SaveChangesInterceptor
    {
        public bool Ejecutado { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Ejecutado)
            {
                Ejecutado = true;
                await accion();
            }

            return result;
        }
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
