using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Inventario;
using MediCore.Web.Services.Notificaciones;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-27, RF-29, RN-06, CU-10 (T-42): qué cuenta como alerta de inventario y a quién se avisa. Se prueba con la base de datos real.
/// Reloj fijo: "hoy" es el miércoles 11 de noviembre de 2026. Las pruebas de una clase corren una tras otra sobre la misma base de datos:
/// cada una crea sus propios medicamentos y usuarios y revisa solo lo suyo (por su id), porque las alertas de las pruebas anteriores
/// siguen ahí. Los usuarios nuevos reciben también esos avisos viejos, por eso nunca se cuentan avisos "en total".
/// </summary>
public class AlertaInventarioServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly RelojFijo RelojDeManana = new(new DateTime(2026, 11, 12, 8, 0, 0));
    private static readonly DateOnly Hoy = new(2026, 11, 11);
    private static readonly DateOnly EnUnAnio = Hoy.AddDays(365);

    private static AlertaInventarioService Servicio(AppDbContext contexto, TimeProvider? reloj = null, int? diasAviso = null)
    {
        var relojUsado = reloj ?? Reloj;
        var opciones = Options.Create(diasAviso is null ? new InventarioOpciones() : new InventarioOpciones { DiasAvisoCaducidad = diasAviso.Value });
        return new AlertaInventarioService(contexto, new NotificacionService(contexto, relojUsado), relojUsado, opciones);
    }

    private async Task<AlertasDeInventario> ObtenerAsync(int? diasAviso = null)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto, diasAviso: diasAviso).ObtenerAsync();
    }

    private async Task<ResumenDeAvisos> GenerarAsync(TimeProvider? reloj = null)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto, reloj).GenerarAvisosAsync();
    }

    /// <summary>Crea un usuario; con <paramref name="rol"/> nulo queda sin ningún rol.</summary>
    private async Task<string> CrearUsuarioAsync(string? rol, bool activo = true)
    {
        await using var contexto = db.CrearContexto();

        var usuario = new ApplicationUser { UserName = UsuariosDePrueba.CorreoUnico(), NombreCompleto = "Usuario de alertas", Activo = activo };
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();

        if (rol is not null)
        {
            var rolId = await contexto.Roles.Where(r => r.Name == rol).Select(r => r.Id).FirstOrDefaultAsync();
            if (rolId is null)
            {
                var nuevo = new IdentityRole(rol) { NormalizedName = rol.ToUpperInvariant() };
                contexto.Roles.Add(nuevo);
                await contexto.SaveChangesAsync();
                rolId = nuevo.Id;
            }

            contexto.UserRoles.Add(new IdentityUserRole<string> { UserId = usuario.Id, RoleId = rolId });
            await contexto.SaveChangesAsync();
        }

        return usuario.Id;
    }

    private Task<string> CrearActorAsync() => CitasDePrueba.CrearActorAsync(db);

    /// <summary>Un medicamento activo (o no) con un lote de <paramref name="unidades"/> unidades; sin lote si son 0.</summary>
    private async Task<(Medicamento Medicamento, Lote? Lote)> CrearMedicamentoAsync(
        int stockMinimo, int unidades, DateOnly? caducidad = null, bool activo = true)
    {
        var actor = await CrearActorAsync();
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: stockMinimo, activo: activo);
        var lote = unidades > 0
            ? await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, caducidad ?? EnUnAnio, unidades)
            : null;
        return (medicamento, lote);
    }

    private async Task<List<Notificacion>> AvisosAsync(string usuarioId, string prefijoDeClave)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioDestinoId == usuarioId && n.ClaveDeduplicacion!.StartsWith(prefijoDeClave))
            .OrderBy(n => n.Id)
            .ToListAsync();
    }

    private static string PrefijoDeStock(int medicamentoId) => $"{TiposNotificacion.StockMinimo}:{medicamentoId}:";

    private static string PrefijoDeLote(int loteId) => $"{TiposNotificacion.CaducidadProxima}:{loteId}:";

    private async Task MarcarComoLeidasAsync(string usuarioId)
    {
        await using var contexto = db.CrearContexto();
        await contexto.Notificaciones
            .Where(n => n.UsuarioDestinoId == usuarioId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.Leida, true));
    }

    // ---------- Qué es una alerta de stock ----------

    [Fact]
    public async Task Un_medicamento_por_encima_del_minimo_no_genera_alerta()
    {
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 11);

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Stock, a => a.MedicamentoId == medicamento.Id);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(3)]
    [InlineData(1)]
    public async Task Llegar_al_minimo_o_bajar_de_el_es_alerta_de_stock_bajo(int unidades)
    {
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: unidades);

        var alertas = await ObtenerAsync();

        var alerta = Assert.Single(alertas.Stock, a => a.MedicamentoId == medicamento.Id);
        Assert.Equal(NivelDeStock.Bajo, alerta.Nivel);
        Assert.Equal(unidades, alerta.Disponible);
        Assert.Equal(10, alerta.StockMinimo);
        Assert.Equal(0, alerta.Vencidas);
        Assert.Equal(medicamento.Nombre, alerta.Nombre);
    }

    [Fact]
    public async Task Sin_ninguna_unidad_es_alerta_de_sin_existencias()
    {
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 0);

        var alertas = await ObtenerAsync();

        var alerta = Assert.Single(alertas.Stock, a => a.MedicamentoId == medicamento.Id);
        Assert.Equal(NivelDeStock.SinExistencias, alerta.Nivel);
        Assert.Equal(0, alerta.Disponible);
    }

    [Fact]
    public async Task Un_lote_ya_surtido_por_completo_deja_el_medicamento_sin_existencias()
    {
        var actor = await CrearActorAsync();
        var (medicamento, lote) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote!.Id, actor, TipoMovimiento.Salida, -5);

        var alertas = await ObtenerAsync();

        var alerta = Assert.Single(alertas.Stock, a => a.MedicamentoId == medicamento.Id);
        Assert.Equal(NivelDeStock.SinExistencias, alerta.Nivel);
    }

    [Fact]
    public async Task Con_minimo_cero_solo_alerta_cuando_ya_no_queda_nada()
    {
        var (conUnidad, _) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 1);
        var (sinUnidades, _) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 0);

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Stock, a => a.MedicamentoId == conUnidad.Id);
        var alerta = Assert.Single(alertas.Stock, a => a.MedicamentoId == sinUnidades.Id);
        Assert.Equal(NivelDeStock.SinExistencias, alerta.Nivel);
    }

    [Fact]
    public async Task Las_unidades_de_lotes_vencidos_no_cuentan_como_disponibles()
    {
        var actor = await CrearActorAsync();

        // Lo vigente (20) supera el mínimo, así que los 50 vencidos no cambian nada ni provocan alerta.
        var (conVigente, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 20);
        await InventarioDePrueba.CrearLoteAsync(db, conVigente.Id, actor, Hoy.AddDays(-1), 50);

        // Aquí todo está vencido: no hay nada que surtir, aunque el estante tenga 50 unidades.
        var (soloVencido, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 50, caducidad: Hoy.AddDays(-1));

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Stock, a => a.MedicamentoId == conVigente.Id);
        var alerta = Assert.Single(alertas.Stock, a => a.MedicamentoId == soloVencido.Id);
        Assert.Equal(NivelDeStock.SinExistencias, alerta.Nivel);
        Assert.Equal(0, alerta.Disponible);
        Assert.Equal(50, alerta.Vencidas);
    }

    [Fact]
    public async Task Un_medicamento_dado_de_baja_no_genera_ninguna_alerta()
    {
        var (sinStock, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 0, activo: false);
        var (porCaducar, loteCaduca) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 5, caducidad: Hoy.AddDays(3), activo: false);

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Stock, a => a.MedicamentoId == sinStock.Id);
        Assert.DoesNotContain(alertas.Caducidad, a => a.MedicamentoId == porCaducar.Id);
        Assert.DoesNotContain(alertas.Caducidad, a => a.LoteId == loteCaduca!.Id);
    }

    [Fact]
    public async Task Cuando_el_stock_se_repone_la_alerta_desaparece()
    {
        var actor = await CrearActorAsync();
        var (medicamento, lote) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 4);
        Assert.Contains((await ObtenerAsync()).Stock, a => a.MedicamentoId == medicamento.Id);

        await InventarioDePrueba.AgregarMovimientoAsync(db, lote!.Id, actor, TipoMovimiento.Entrada, 20);

        Assert.DoesNotContain((await ObtenerAsync()).Stock, a => a.MedicamentoId == medicamento.Id);
    }

    // ---------- Qué es una alerta de caducidad ----------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(30)]
    public async Task Un_lote_con_unidades_que_caduca_dentro_del_plazo_es_alerta(int dias)
    {
        var (medicamento, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 40, caducidad: Hoy.AddDays(dias));

        var alertas = await ObtenerAsync();

        var alerta = Assert.Single(alertas.Caducidad, a => a.LoteId == lote!.Id);
        Assert.Equal(medicamento.Id, alerta.MedicamentoId);
        Assert.Equal(medicamento.Nombre, alerta.Medicamento);
        Assert.Equal(lote!.NumeroLote, alerta.NumeroLote);
        Assert.Equal(Hoy.AddDays(dias), alerta.FechaCaducidad);
        Assert.Equal(40, alerta.Unidades);
        Assert.Equal(dias, alerta.DiasRestantes);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(365)]
    [InlineData(-1)]
    public async Task Un_lote_fuera_del_plazo_o_ya_vencido_no_es_alerta_de_caducidad(int dias)
    {
        var (_, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 40, caducidad: Hoy.AddDays(dias));

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Caducidad, a => a.LoteId == lote!.Id);
    }

    [Fact]
    public async Task Un_lote_sin_unidades_no_es_alerta_de_caducidad()
    {
        var actor = await CrearActorAsync();
        var (_, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 5, caducidad: Hoy.AddDays(5));
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote!.Id, actor, TipoMovimiento.Salida, -5);

        var alertas = await ObtenerAsync();

        Assert.DoesNotContain(alertas.Caducidad, a => a.LoteId == lote.Id);
    }

    [Fact]
    public async Task El_plazo_de_aviso_se_toma_de_la_configuracion()
    {
        var (_, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 40, caducidad: Hoy.AddDays(10));

        var conPlazoCorto = await ObtenerAsync(diasAviso: 5);
        var conPlazoLargo = await ObtenerAsync(diasAviso: 10);

        Assert.Equal(5, conPlazoCorto.DiasAviso);
        Assert.DoesNotContain(conPlazoCorto.Caducidad, a => a.LoteId == lote!.Id);
        Assert.Equal(10, conPlazoLargo.DiasAviso);
        Assert.Contains(conPlazoLargo.Caducidad, a => a.LoteId == lote!.Id);
        Assert.Equal(Hoy, conPlazoLargo.Fecha);
    }

    [Fact]
    public async Task Las_alertas_se_ordenan_de_lo_mas_grave_a_lo_menos_grave()
    {
        var (bajo, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);
        var (sinExistencias, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 0);
        var (_, loteLejano) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 9, caducidad: Hoy.AddDays(20));
        var (_, loteCercano) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 9, caducidad: Hoy.AddDays(5));

        var alertas = await ObtenerAsync();

        // Sin existencias va antes que stock bajo, y el lote que caduca antes va antes.
        var stock = alertas.Stock.Where(a => a.MedicamentoId == bajo.Id || a.MedicamentoId == sinExistencias.Id).Select(a => a.MedicamentoId).ToArray();
        Assert.Equal(new[] { sinExistencias.Id, bajo.Id }, stock);

        var caducidad = alertas.Caducidad.Where(a => a.LoteId == loteLejano!.Id || a.LoteId == loteCercano!.Id).Select(a => a.LoteId).ToArray();
        Assert.Equal(new[] { loteCercano!.Id, loteLejano!.Id }, caducidad);
    }

    // ---------- A quién se avisa ----------

    [Fact]
    public async Task Avisa_a_Farmacia_y_a_Administrador_activos_y_a_nadie_mas()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var administrador = await CrearUsuarioAsync(Roles.Administrador);
        var recepcion = await CrearUsuarioAsync(Roles.Recepcion);
        var farmaciaInactiva = await CrearUsuarioAsync(Roles.Farmacia, activo: false);
        var sinRol = await CrearUsuarioAsync(rol: null);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);

        await GenerarAsync();

        Assert.Single(await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id)));
        Assert.Single(await AvisosAsync(administrador, PrefijoDeStock(medicamento.Id)));
        Assert.Empty(await AvisosAsync(recepcion, PrefijoDeStock(medicamento.Id)));
        Assert.Empty(await AvisosAsync(farmaciaInactiva, PrefijoDeStock(medicamento.Id)));
        Assert.Empty(await AvisosAsync(sinRol, PrefijoDeStock(medicamento.Id)));
    }

    [Fact]
    public async Task El_aviso_de_stock_bajo_dice_que_medicamento_es_y_se_puede_rastrear()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);

        await GenerarAsync();

        var aviso = Assert.Single(await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id)));
        Assert.Equal(TiposNotificacion.StockMinimo, aviso.Tipo);
        Assert.Equal($"STOCK_MINIMO:{medicamento.Id}:Bajo:20261111", aviso.ClaveDeduplicacion);
        Assert.Equal($"Stock bajo: {medicamento.Nombre} tiene 5 unidades disponibles (mínimo 10).", aviso.Mensaje);
        Assert.Equal("Medicamento", aviso.EntidadTipo);
        Assert.Equal(medicamento.Id.ToString(), aviso.EntidadId);
        Assert.False(aviso.Leida);
        Assert.Equal(new DateTime(2026, 11, 11, 10, 0, 0), aviso.Fecha);
    }

    [Fact]
    public async Task El_aviso_de_sin_existencias_menciona_las_unidades_vencidas()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 50, caducidad: Hoy.AddDays(-1));

        await GenerarAsync();

        var aviso = Assert.Single(await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id)));
        Assert.Equal(
            $"Sin existencias: {medicamento.Nombre} no tiene unidades disponibles (mínimo 10). Las unidades vencidas no cuentan (hay 50).",
            aviso.Mensaje);
        Assert.EndsWith(":SinExistencias:20261111", aviso.ClaveDeduplicacion);
    }

    [Fact]
    public async Task El_aviso_de_caducidad_dice_el_lote_la_fecha_y_las_unidades()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 40, caducidad: Hoy.AddDays(10));

        await GenerarAsync();

        var aviso = Assert.Single(await AvisosAsync(farmacia, PrefijoDeLote(lote!.Id)));
        Assert.Equal(TiposNotificacion.CaducidadProxima, aviso.Tipo);
        Assert.Equal($"CADUCIDAD_PROXIMA:{lote.Id}:20261111", aviso.ClaveDeduplicacion);
        Assert.Equal(
            $"El lote {lote.NumeroLote} de {medicamento.Nombre} caduca el 21/11/2026 (en 10 días) y tiene 40 unidades en existencia.",
            aviso.Mensaje);
        Assert.Equal("Lote", aviso.EntidadTipo);
        Assert.Equal(lote.Id.ToString(), aviso.EntidadId);
    }

    [Theory]
    [InlineData(0, 5, "caduca hoy y tiene 5 unidades en existencia.")]
    [InlineData(1, 1, "caduca mañana y tiene 1 unidad en existencia.")]
    public async Task El_aviso_de_caducidad_dice_hoy_o_manana_cuando_corresponde(int dias, int unidades, string final)
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (_, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: unidades, caducidad: Hoy.AddDays(dias));

        await GenerarAsync();

        var aviso = Assert.Single(await AvisosAsync(farmacia, PrefijoDeLote(lote!.Id)));
        Assert.EndsWith(final, aviso.Mensaje);
    }

    // ---------- No repetir avisos (RN-06, T-42) ----------

    [Fact]
    public async Task Revisar_dos_veces_el_mismo_dia_no_repite_ningun_aviso()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);
        var (_, lote) = await CrearMedicamentoAsync(stockMinimo: 0, unidades: 40, caducidad: Hoy.AddDays(10));

        var primera = await GenerarAsync();
        var segunda = await GenerarAsync();

        Assert.True(primera.Creados > 0);
        Assert.Equal(0, segunda.Creados);
        Assert.Equal(segunda.Alertas * segunda.Destinatarios, segunda.YaAvisados);
        Assert.Single(await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id)));
        Assert.Single(await AvisosAsync(farmacia, PrefijoDeLote(lote!.Id)));
    }

    [Fact]
    public async Task Aunque_ya_lo_haya_leido_no_se_vuelve_a_avisar_el_mismo_dia()
    {
        // Es la diferencia con la revisión de "sin leer" del servicio de notificaciones: leerlo por la mañana no debe
        // provocar un aviso idéntico por la tarde (T-42).
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);

        await GenerarAsync();
        await MarcarComoLeidasAsync(farmacia);
        await GenerarAsync();

        var avisos = await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id));
        var aviso = Assert.Single(avisos);
        Assert.True(aviso.Leida);
    }

    [Fact]
    public async Task Al_dia_siguiente_si_la_situacion_sigue_se_avisa_de_nuevo()
    {
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);

        await GenerarAsync();
        await MarcarComoLeidasAsync(farmacia);
        await GenerarAsync(RelojDeManana);

        var avisos = await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id));
        Assert.Equal(2, avisos.Count);
        Assert.Equal($"STOCK_MINIMO:{medicamento.Id}:Bajo:20261111", avisos[0].ClaveDeduplicacion);
        Assert.Equal($"STOCK_MINIMO:{medicamento.Id}:Bajo:20261112", avisos[1].ClaveDeduplicacion);
        Assert.True(avisos[0].Leida);
        Assert.False(avisos[1].Leida);
    }

    [Fact]
    public async Task Pasar_de_stock_bajo_a_sin_existencias_el_mismo_dia_si_se_avisa()
    {
        var actor = await CrearActorAsync();
        var farmacia = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, lote) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);

        await GenerarAsync();
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote!.Id, actor, TipoMovimiento.Salida, -5);
        await GenerarAsync();

        var avisos = await AvisosAsync(farmacia, PrefijoDeStock(medicamento.Id));
        Assert.Equal(2, avisos.Count);
        Assert.StartsWith("Stock bajo:", avisos[0].Mensaje);
        Assert.StartsWith("Sin existencias:", avisos[1].Mensaje);
    }

    [Fact]
    public async Task Un_usuario_nuevo_recibe_las_alertas_vigentes_sin_que_los_demas_reciban_copias()
    {
        var antiguo = await CrearUsuarioAsync(Roles.Farmacia);
        var (medicamento, _) = await CrearMedicamentoAsync(stockMinimo: 10, unidades: 5);
        await GenerarAsync();

        var nuevo = await CrearUsuarioAsync(Roles.Administrador);
        var resumen = await GenerarAsync();

        Assert.Single(await AvisosAsync(antiguo, PrefijoDeStock(medicamento.Id)));
        Assert.Single(await AvisosAsync(nuevo, PrefijoDeStock(medicamento.Id)));
        Assert.True(resumen.Creados > 0);
    }
}

/// <summary>
/// Esta clase tiene UNA sola prueba a propósito: necesita una base de datos vacía de alertas y usuarios con rol, y las pruebas de una clase
/// comparten la base de datos.
/// </summary>
public class AvisosSinDestinatariosTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));

    [Fact]
    public async Task Sin_alertas_no_hace_nada_y_sin_destinatarios_no_crea_avisos()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);

        // Un medicamento con stock de sobra: no hay nada que avisar.
        var tranquilo = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 5);
        await InventarioDePrueba.CrearLoteAsync(db, tranquilo.Id, actor, new DateOnly(2027, 11, 11), 100);

        await using (var contexto = db.CrearContexto())
        {
            var sinAlertas = await new AlertaInventarioService(
                    contexto, new NotificacionService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()))
                .GenerarAvisosAsync();

            Assert.Equal(new ResumenDeAvisos(0, 0, 0, 0), sinAlertas);
        }

        // Ahora sí hay una alerta, pero nadie con rol Farmacia ni Administrador activo a quien avisarle.
        await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        await using (var contexto = db.CrearContexto())
        {
            var sinDestinatarios = await new AlertaInventarioService(
                    contexto, new NotificacionService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()))
                .GenerarAvisosAsync();

            Assert.Equal(new ResumenDeAvisos(1, 0, 0, 0), sinDestinatarios);
            Assert.Equal(0, await contexto.Notificaciones.CountAsync());
        }
    }
}
