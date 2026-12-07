using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-30 (versión mínima): cada persona ve SUS notificaciones, la cantidad sin leer, y las marca como leídas.
/// Lo más importante es que nadie pueda ver ni tocar las de otra persona.
/// </summary>
public class NotificacionesBandejaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly DateTime Base = new(2026, 11, 6, 9, 0, 0);

    private async Task<string> CrearUsuarioAsync()
    {
        await using var contexto = db.CrearContexto();
        var usuario = new ApplicationUser
        {
            UserName = UsuariosDePrueba.CorreoUnico(),
            NombreCompleto = "Destinatario de prueba",
        };
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();
        return usuario.Id;
    }

    /// <summary>Crea una notificación como si hubiera sido <paramref name="minutos"/> minutos después de la hora base (para controlar el orden).</summary>
    private async Task<bool> CrearAsync(string usuarioId, string mensaje, int minutos = 0, string? clave = null)
    {
        await using var contexto = db.CrearContexto();
        var servicio = new NotificacionService(contexto, new RelojFijo(Base.AddMinutes(minutos)));
        return await servicio.CrearAsync(usuarioId, "TIPO_DE_PRUEBA", mensaje, clave);
    }

    private async Task<T> ConServicioAsync<T>(Func<NotificacionService, Task<T>> accion)
    {
        await using var contexto = db.CrearContexto();
        return await accion(new NotificacionService(contexto, new RelojFijo(Base)));
    }

    private async Task<long> IdDeAsync(string usuarioId, string mensaje)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Notificaciones
            .Where(n => n.UsuarioDestinoId == usuarioId && n.Mensaje == mensaje)
            .Select(n => n.Id)
            .SingleAsync();
    }

    [Fact]
    public async Task Contar_sin_leer_cuenta_solo_las_pendientes_del_propio_usuario()
    {
        var ana = await CrearUsuarioAsync();
        var beto = await CrearUsuarioAsync();
        var sinNada = await CrearUsuarioAsync();
        await CrearAsync(ana, "a1");
        await CrearAsync(ana, "a2");
        await CrearAsync(ana, "a3");
        await CrearAsync(beto, "b1");
        var idDeA1 = await IdDeAsync(ana, "a1");
        Assert.True((await ConServicioAsync(s => s.MarcarLeidaAsync(idDeA1, ana))).Exito);

        Assert.Equal(2, await ConServicioAsync(s => s.ContarSinLeerAsync(ana)));
        Assert.Equal(1, await ConServicioAsync(s => s.ContarSinLeerAsync(beto)));
        Assert.Equal(0, await ConServicioAsync(s => s.ContarSinLeerAsync(sinNada)));
    }

    [Fact]
    public async Task Listar_trae_solo_las_del_usuario_de_la_mas_reciente_a_la_mas_antigua()
    {
        var ana = await CrearUsuarioAsync();
        var beto = await CrearUsuarioAsync();
        await CrearAsync(ana, "primera", minutos: 0);
        await CrearAsync(ana, "tercera", minutos: 20);
        await CrearAsync(ana, "segunda", minutos: 10);
        await CrearAsync(beto, "de Beto", minutos: 30);

        var pagina = await ConServicioAsync(s => s.ListarAsync(ana, soloSinLeer: false, pagina: 1));

        Assert.Equal(3, pagina.Total);
        Assert.Equal(new[] { "tercera", "segunda", "primera" }, pagina.Elementos.Select(n => n.Mensaje).ToArray());

        var tercera = pagina.Elementos[0];
        Assert.Equal("TIPO_DE_PRUEBA", tercera.Tipo);
        Assert.Equal(Base.AddMinutes(20), tercera.Fecha);
        Assert.False(tercera.Leida);
        Assert.True(tercera.Id > 0);
    }

    [Fact]
    public async Task Listar_con_solo_sin_leer_omite_las_ya_leidas()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "vieja", minutos: 0);
        await CrearAsync(ana, "nueva", minutos: 10);
        var idDeLaVieja = await IdDeAsync(ana, "vieja");
        await ConServicioAsync(s => s.MarcarLeidaAsync(idDeLaVieja, ana));

        var todas = await ConServicioAsync(s => s.ListarAsync(ana, soloSinLeer: false, pagina: 1));
        var pendientes = await ConServicioAsync(s => s.ListarAsync(ana, soloSinLeer: true, pagina: 1));

        Assert.Equal(2, todas.Total);
        Assert.Equal(new[] { "nueva" }, pendientes.Elementos.Select(n => n.Mensaje).ToArray());
        Assert.Equal(1, pendientes.Total);
    }

    [Fact]
    public async Task Listar_pagina_de_diez_en_diez_y_ajusta_una_pagina_fuera_de_rango()
    {
        var ana = await CrearUsuarioAsync();
        for (var i = 1; i <= 12; i++)
        {
            await CrearAsync(ana, $"mensaje {i:00}", minutos: i);
        }

        var primera = await ConServicioAsync(s => s.ListarAsync(ana, false, 1));
        var segunda = await ConServicioAsync(s => s.ListarAsync(ana, false, 2));
        var lejana = await ConServicioAsync(s => s.ListarAsync(ana, false, 99));

        Assert.Equal(12, primera.Total);
        Assert.Equal(2, primera.TotalPaginas);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal("mensaje 12", primera.Elementos[0].Mensaje);
        Assert.Equal(new[] { "mensaje 02", "mensaje 01" }, segunda.Elementos.Select(n => n.Mensaje).ToArray());
        Assert.Equal(2, lejana.Pagina); // se ajusta a la última
        Assert.Equal(2, lejana.Elementos.Count);
    }

    [Fact]
    public async Task Las_que_se_crean_en_el_mismo_instante_salen_en_un_orden_estable()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "uno");
        await CrearAsync(ana, "dos");
        await CrearAsync(ana, "tres");

        var primera = await ConServicioAsync(s => s.ListarAsync(ana, false, 1));
        var otraVez = await ConServicioAsync(s => s.ListarAsync(ana, false, 1));

        // El desempate es el Id: la que se creó después aparece primero, siempre igual.
        Assert.Equal(new[] { "tres", "dos", "uno" }, primera.Elementos.Select(n => n.Mensaje).ToArray());
        Assert.Equal(primera.Elementos.Select(n => n.Id), otraVez.Elementos.Select(n => n.Id));
    }

    [Fact]
    public async Task Marcar_como_leida_cambia_solo_esa_notificacion()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "una");
        await CrearAsync(ana, "otra");

        var id = await IdDeAsync(ana, "una");

        var resultado = await ConServicioAsync(s => s.MarcarLeidaAsync(id, ana));

        Assert.True(resultado.Exito);
        var pagina = await ConServicioAsync(s => s.ListarAsync(ana, false, 1));
        Assert.True(pagina.Elementos.Single(n => n.Mensaje == "una").Leida);
        Assert.False(pagina.Elementos.Single(n => n.Mensaje == "otra").Leida);
    }

    [Fact]
    public async Task Marcar_como_leida_la_de_otra_persona_responde_como_si_no_existiera_y_no_la_toca()
    {
        var ana = await CrearUsuarioAsync();
        var intruso = await CrearUsuarioAsync();
        await CrearAsync(ana, "privada");
        var id = await IdDeAsync(ana, "privada");

        var resultado = await ConServicioAsync(s => s.MarcarLeidaAsync(id, intruso));

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
        Assert.Equal(1, await ConServicioAsync(s => s.ContarSinLeerAsync(ana))); // sigue sin leer
    }

    [Fact]
    public async Task Marcar_como_leida_una_que_ya_estaba_leida_no_es_un_error()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "una");
        var id = await IdDeAsync(ana, "una");

        Assert.True((await ConServicioAsync(s => s.MarcarLeidaAsync(id, ana))).Exito);
        Assert.True((await ConServicioAsync(s => s.MarcarLeidaAsync(id, ana))).Exito);
    }

    [Fact]
    public async Task Marcar_como_leida_un_numero_que_no_existe_falla()
    {
        var ana = await CrearUsuarioAsync();

        var resultado = await ConServicioAsync(s => s.MarcarLeidaAsync(long.MaxValue, ana));

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
    }

    [Fact]
    public async Task Marcar_todas_como_leidas_solo_toca_las_del_usuario_y_dice_cuantas_eran()
    {
        var ana = await CrearUsuarioAsync();
        var beto = await CrearUsuarioAsync();
        await CrearAsync(ana, "a1");
        await CrearAsync(ana, "a2");
        await CrearAsync(ana, "a3");
        await CrearAsync(beto, "b1");
        await CrearAsync(beto, "b2");
        var idDeA1 = await IdDeAsync(ana, "a1");
        await ConServicioAsync(s => s.MarcarLeidaAsync(idDeA1, ana)); // ya leída: no cuenta

        var marcadas = await ConServicioAsync(s => s.MarcarTodasLeidasAsync(ana));

        Assert.Equal(2, marcadas);
        Assert.Equal(0, await ConServicioAsync(s => s.ContarSinLeerAsync(ana)));
        Assert.Equal(2, await ConServicioAsync(s => s.ContarSinLeerAsync(beto))); // las de Beto siguen igual
        Assert.Equal(0, await ConServicioAsync(s => s.MarcarTodasLeidasAsync(ana)));
    }

    [Fact]
    public async Task Al_leer_un_aviso_su_clave_de_deduplicacion_queda_libre_para_uno_nuevo()
    {
        var ana = await CrearUsuarioAsync();
        Assert.True(await CrearAsync(ana, "stock bajo", clave: "STOCK_MINIMO:77"));
        Assert.False(await CrearAsync(ana, "stock bajo otra vez", clave: "STOCK_MINIMO:77")); // sigue sin leer: no se duplica

        var idDelAviso = await IdDeAsync(ana, "stock bajo");
        await ConServicioAsync(s => s.MarcarLeidaAsync(idDelAviso, ana));

        Assert.True(await CrearAsync(ana, "stock bajo de nuevo", clave: "STOCK_MINIMO:77"));
    }

    // ---------- Descartar (baja lógica, T-49) ----------

    [Fact]
    public async Task Descartar_saca_la_notificacion_de_la_bandeja_y_del_contador_pero_conserva_la_fila()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "se queda", minutos: 0);
        await CrearAsync(ana, "se descarta", minutos: 10);
        var idDescartada = await IdDeAsync(ana, "se descarta");

        var resultado = await ConServicioAsync(s => s.DescartarAsync(idDescartada, ana));

        Assert.True(resultado.Exito, resultado.Error);
        var bandeja = await ConServicioAsync(s => s.ListarAsync(ana, soloSinLeer: false, pagina: 1));
        Assert.Equal(new[] { "se queda" }, bandeja.Elementos.Select(n => n.Mensaje).ToArray());
        Assert.Equal(1, bandeja.Total);
        Assert.Equal(1, await ConServicioAsync(s => s.ContarSinLeerAsync(ana)));

        // Baja lógica: la fila sigue en la tabla, marcada como descartada.
        await using var contexto = db.CrearContexto();
        var fila = await contexto.Notificaciones.AsNoTracking().SingleAsync(n => n.Id == idDescartada);
        Assert.True(fila.Descartada);
    }

    [Fact]
    public async Task Descartar_la_de_otra_persona_responde_como_si_no_existiera_y_no_la_toca()
    {
        var ana = await CrearUsuarioAsync();
        var beto = await CrearUsuarioAsync();
        await CrearAsync(ana, "privada de Ana");
        var idDeAna = await IdDeAsync(ana, "privada de Ana");

        var resultado = await ConServicioAsync(s => s.DescartarAsync(idDeAna, beto));

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
        Assert.Equal(1, (await ConServicioAsync(s => s.ListarAsync(ana, false, 1))).Total);
    }

    [Fact]
    public async Task Descartar_una_que_no_existe_o_ya_estaba_descartada_falla()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "una");
        var id = await IdDeAsync(ana, "una");
        Assert.True((await ConServicioAsync(s => s.DescartarAsync(id, ana))).Exito);

        var repetida = await ConServicioAsync(s => s.DescartarAsync(id, ana));
        var inexistente = await ConServicioAsync(s => s.DescartarAsync(long.MaxValue, ana));

        Assert.False(repetida.Exito);
        Assert.False(inexistente.Exito);
        Assert.Contains("no existe", repetida.Error);
    }

    [Fact]
    public async Task Una_descartada_ya_no_se_puede_marcar_como_leida_y_no_cuenta_en_marcar_todas()
    {
        var ana = await CrearUsuarioAsync();
        await CrearAsync(ana, "descartada");
        await CrearAsync(ana, "pendiente");
        var idDescartada = await IdDeAsync(ana, "descartada");
        await ConServicioAsync(s => s.DescartarAsync(idDescartada, ana));

        var alMarcarla = await ConServicioAsync(s => s.MarcarLeidaAsync(idDescartada, ana));
        var marcadas = await ConServicioAsync(s => s.MarcarTodasLeidasAsync(ana));

        Assert.False(alMarcarla.Exito);
        Assert.Equal(1, marcadas); // solo "pendiente"
    }

    [Fact]
    public async Task Una_notificacion_descartada_no_se_vuelve_a_crear_mientras_siga_sin_leer()
    {
        // La deduplicación (RN-06) sigue recordando el aviso: descartarlo no lo hace reaparecer.
        var ana = await CrearUsuarioAsync();
        Assert.True(await CrearAsync(ana, "stock bajo", clave: "STOCK_MINIMO:88"));
        var id = await IdDeAsync(ana, "stock bajo");
        await ConServicioAsync(s => s.DescartarAsync(id, ana));

        Assert.False(await CrearAsync(ana, "stock bajo otra vez", clave: "STOCK_MINIMO:88"));
        Assert.Equal(0, (await ConServicioAsync(s => s.ListarAsync(ana, false, 1))).Total);
    }
}
