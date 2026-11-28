using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Inventario;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-23, RF-24, RF-26, RN-04, RN-05: altas de lotes y movimientos de inventario. Se prueba con la base de datos real: que el lote nazca con su
/// entrada, que nunca se retire más de lo que hay (también con varias personas a la vez), que un lote vencido solo admita ajustes, que el signo y el
/// motivo se vigilen también en la base de datos, y que todo se audite sin dejar nada a medias.
/// Reloj fijo: "hoy" es el miércoles 11 de noviembre de 2026. Las pruebas de una clase corren una tras otra sobre la misma base de datos, y cada una
/// crea sus propios medicamentos con nombres únicos.
/// </summary>
public class InventarioServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateOnly Hoy = new(2026, 11, 11);
    private static readonly DateOnly Ayer = Hoy.AddDays(-1);
    private static readonly DateOnly EnUnAnio = Hoy.AddDays(365);

    private static InventarioService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()));

    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    private static SqlException? ErrorDeSql(Exception? error)
    {
        while (error is not null)
        {
            if (error is SqlException sql)
            {
                return sql;
            }

            error = error.InnerException;
        }

        return null;
    }

    private sealed record Escenario(string ActorId, Medicamento Medicamento);

    /// <summary>Quien hace las acciones y un medicamento activo sin lotes.</summary>
    private async Task<Escenario> PrepararAsync(int stockMinimo = 10, bool activo = true)
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: stockMinimo, activo: activo);
        return new Escenario(actor, medicamento);
    }

    /// <summary>El escenario más común: un medicamento con un lote vigente de <paramref name="unidades"/> unidades.</summary>
    private async Task<(Escenario Escenario, Lote Lote)> PrepararConLoteAsync(int unidades = 10, DateOnly? caducidad = null)
    {
        var e = await PrepararAsync();
        var lote = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, caducidad ?? EnUnAnio, unidades);
        return (e, lote);
    }

    private async Task<Resultado> RegistrarLoteAsync(
        string actorId, int medicamentoId, string numero, DateOnly? caducidad, int unidades)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).RegistrarLoteAsync(new DatosDeLote(medicamentoId, numero, caducidad, unidades), actorId);
    }

    private async Task<Resultado> MoverAsync(
        string actorId, int loteId, OperacionDeInventario operacion, int unidades, string? observacion = null)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).RegistrarMovimientoAsync(loteId, operacion, unidades, observacion, actorId);
    }

    private async Task<int> UnidadesAsync(int loteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.MovimientosInventario.Where(m => m.LoteId == loteId).SumAsync(m => (int?)m.Cantidad) ?? 0;
    }

    private async Task<List<MovimientoInventario>> MovimientosAsync(int loteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.MovimientosInventario.AsNoTracking().Where(m => m.LoteId == loteId).OrderBy(m => m.Id).ToListAsync();
    }

    private async Task<List<Lote>> LotesAsync(int medicamentoId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Lotes.AsNoTracking().Where(l => l.MedicamentoId == medicamentoId).OrderBy(l => l.Id).ToListAsync();
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId && a.Accion == accion).ToListAsync();
    }

    // ---------- Alta de lote (RF-23) ----------

    [Fact]
    public async Task Registrar_un_lote_lo_guarda_con_su_entrada_inicial()
    {
        var e = await PrepararAsync();

        var resultado = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "  AB   123 ", EnUnAnio, 40);

        Assert.True(resultado.Exito, resultado.Error);
        var lote = Assert.Single(await LotesAsync(e.Medicamento.Id));
        Assert.Equal("AB 123", lote.NumeroLote); // los espacios sobrantes se limpian
        Assert.Equal(EnUnAnio, lote.FechaCaducidad);
        Assert.Equal(40, lote.CantidadInicial);

        // El lote nace con su primera entrada (RF-25: las existencias salen de los movimientos).
        var movimiento = Assert.Single(await MovimientosAsync(lote.Id));
        Assert.Equal(TipoMovimiento.Entrada, movimiento.Tipo);
        Assert.Equal(40, movimiento.Cantidad);
        Assert.Equal(e.ActorId, movimiento.UsuarioId);
        Assert.Equal(new DateTime(2026, 11, 11, 10, 0, 0), movimiento.Fecha);
        Assert.Equal(40, await UnidadesAsync(lote.Id));
    }

    [Fact]
    public async Task Registrar_un_lote_deja_su_auditoria_con_medicamento_lote_y_unidades()
    {
        var e = await PrepararAsync();

        await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "L-77", EnUnAnio, 25);

        var auditoria = Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.LoteRegistrado));
        Assert.Equal("Lote", auditoria.Entidad);
        Assert.Contains(e.Medicamento.Nombre, auditoria.Detalle);
        Assert.Contains("L-77", auditoria.Detalle);
        Assert.Contains("25 unidades", auditoria.Detalle);
    }

    [Fact]
    public async Task Un_lote_que_caduca_hoy_se_puede_registrar()
    {
        var e = await PrepararAsync();

        var resultado = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "HOY", Hoy, 5);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Fact]
    public async Task Un_lote_ya_vencido_no_se_registra_y_no_deja_nada()
    {
        var e = await PrepararAsync();

        var resultado = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "VIEJO", Ayer, 5);

        Assert.False(resultado.Exito);
        Assert.Contains("vencido", resultado.Error);
        Assert.Contains("10/11/2026", resultado.Error);
        Assert.Empty(await LotesAsync(e.Medicamento.Id));
        Assert.Empty(await AuditoriasAsync(e.ActorId, AccionesAuditoria.LoteRegistrado));
    }

    [Fact]
    public async Task No_se_repite_el_numero_de_lote_dentro_del_mismo_medicamento()
    {
        var e = await PrepararAsync();
        await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "L-1", EnUnAnio, 5);

        // También sin importar mayúsculas ni espacios de más.
        var resultado = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, " l-1 ", EnUnAnio.AddDays(10), 9);

        Assert.False(resultado.Exito);
        Assert.Contains("l-1", resultado.Error); // el mensaje repite el número ya limpio, tal como se escribió
        Assert.Single(await LotesAsync(e.Medicamento.Id));
    }

    [Fact]
    public async Task El_mismo_numero_de_lote_si_puede_existir_en_otro_medicamento()
    {
        var e = await PrepararAsync();
        var otro = await InventarioDePrueba.CrearMedicamentoAsync(db);

        Assert.True((await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "COMUN", EnUnAnio, 5)).Exito);
        Assert.True((await RegistrarLoteAsync(e.ActorId, otro.Id, "COMUN", EnUnAnio, 5)).Exito);
    }

    [Fact]
    public async Task No_se_registran_lotes_de_un_medicamento_dado_de_baja_ni_inexistente()
    {
        var baja = await PrepararAsync(activo: false);

        var deBaja = await RegistrarLoteAsync(baja.ActorId, baja.Medicamento.Id, "L-1", EnUnAnio, 5);
        var inexistente = await RegistrarLoteAsync(baja.ActorId, int.MaxValue, "L-1", EnUnAnio, 5);

        Assert.False(deBaja.Exito);
        Assert.Contains("baja", deBaja.Error);
        Assert.False(inexistente.Exito);
        Assert.Contains("no existe", inexistente.Error);
        Assert.Empty(await LotesAsync(baja.Medicamento.Id));
    }

    [Theory]
    [InlineData("", 10, "número de lote")]
    [InlineData("   ", 10, "número de lote")]
    [InlineData("L-1", 0, "unidades")]
    [InlineData("L-1", -3, "unidades")]
    [InlineData("L-1", 1_000_001, "unidades")]
    public async Task Un_lote_con_datos_invalidos_se_rechaza(string numero, int unidades, string fragmentoDelError)
    {
        var e = await PrepararAsync();

        var resultado = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, numero, EnUnAnio, unidades);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelError, resultado.Error);
        Assert.Empty(await LotesAsync(e.Medicamento.Id));
    }

    [Fact]
    public async Task Un_lote_sin_fecha_de_caducidad_o_con_un_numero_demasiado_largo_se_rechaza()
    {
        var e = await PrepararAsync();

        var sinFecha = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "L-1", null, 5);
        var largo = await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, new string('X', 51), EnUnAnio, 5);

        Assert.False(sinFecha.Exito);
        Assert.Contains("caducidad", sinFecha.Error);
        Assert.False(largo.Exito);
        Assert.Contains("50", largo.Error);
        Assert.Empty(await LotesAsync(e.Medicamento.Id));
    }

    // ---------- Entradas, salidas y ajustes (RF-24) ----------

    [Fact]
    public async Task Una_entrada_suma_unidades_al_lote()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, 15, "Reposición");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(25, await UnidadesAsync(lote.Id));
        var movimiento = (await MovimientosAsync(lote.Id)).Last();
        Assert.Equal(TipoMovimiento.Entrada, movimiento.Tipo);
        Assert.Equal(15, movimiento.Cantidad);
        Assert.Equal("Reposición", movimiento.Observacion);
    }

    [Fact]
    public async Task Una_salida_resta_unidades_y_se_guarda_con_signo_negativo()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 4);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(6, await UnidadesAsync(lote.Id));
        var movimiento = (await MovimientosAsync(lote.Id)).Last();
        Assert.Equal(TipoMovimiento.Salida, movimiento.Tipo);
        Assert.Equal(-4, movimiento.Cantidad);
        Assert.Null(movimiento.Observacion); // en salidas y entradas la observación es opcional
    }

    [Fact]
    public async Task Un_ajuste_puede_sumar_o_restar_y_siempre_lleva_motivo()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        Assert.True((await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.AjusteAumenta, 3, "Conteo físico")).Exito);
        Assert.Equal(13, await UnidadesAsync(lote.Id));

        Assert.True((await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.AjusteDisminuye, 5, "Empaque dañado")).Exito);
        Assert.Equal(8, await UnidadesAsync(lote.Id));

        var movimientos = await MovimientosAsync(lote.Id);
        Assert.Equal(new[] { TipoMovimiento.Entrada, TipoMovimiento.Ajuste, TipoMovimiento.Ajuste }, movimientos.Select(m => m.Tipo));
        Assert.Equal(new[] { 10, 3, -5 }, movimientos.Select(m => m.Cantidad));
    }

    [Theory]
    [InlineData(OperacionDeInventario.AjusteAumenta, null)]
    [InlineData(OperacionDeInventario.AjusteAumenta, "")]
    [InlineData(OperacionDeInventario.AjusteDisminuye, "   ")]
    public async Task Un_ajuste_sin_motivo_se_rechaza(OperacionDeInventario operacion, string? motivo)
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, operacion, 2, motivo);

        Assert.False(resultado.Exito);
        Assert.Contains("motivo", resultado.Error);
        Assert.Equal(10, await UnidadesAsync(lote.Id));
        Assert.Empty(await AuditoriasAsync(e.ActorId, AccionesAuditoria.AjusteDeInventario));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public async Task Las_unidades_de_un_movimiento_deben_ser_positivas_y_razonables(int unidades)
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, unidades);

        Assert.False(resultado.Exito);
        Assert.Contains("unidades", resultado.Error);
        Assert.Equal(10, await UnidadesAsync(lote.Id));
    }

    [Fact]
    public async Task Una_operacion_inventada_o_un_lote_inexistente_se_rechazan()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var operacionRara = await MoverAsync(e.ActorId, lote.Id, (OperacionDeInventario)99, 1);
        var loteInexistente = await MoverAsync(e.ActorId, int.MaxValue, OperacionDeInventario.Entrada, 1);

        Assert.False(operacionRara.Exito);
        Assert.False(loteInexistente.Exito);
        Assert.Contains("no existe", loteInexistente.Error);
        Assert.Single(await MovimientosAsync(lote.Id));
    }

    [Fact]
    public async Task La_observacion_se_limpia_y_no_puede_pasar_de_300_caracteres()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var larga = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, 1, new string('x', 301));
        var limpia = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, 1, "  Donación   recibida ");

        Assert.False(larga.Exito);
        Assert.Contains("300", larga.Error);
        Assert.True(limpia.Exito, limpia.Error);
        Assert.Equal("Donación recibida", (await MovimientosAsync(lote.Id)).Last().Observacion);
    }

    [Fact]
    public async Task Un_lote_no_puede_pasar_del_maximo_de_unidades()
    {
        var (e, lote) = await PrepararConLoteAsync(900_000);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, 200_000);

        Assert.False(resultado.Exito);
        Assert.Contains("1,000,000", resultado.Error);
        Assert.Equal(900_000, await UnidadesAsync(lote.Id));
    }

    // ---------- RN-04: nunca se retira más de lo disponible ----------

    [Fact]
    public async Task No_se_puede_retirar_mas_de_lo_que_hay_en_el_lote()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 11);

        Assert.False(resultado.Exito);
        Assert.Contains("solo tiene 10", resultado.Error);
        Assert.Equal(10, await UnidadesAsync(lote.Id));
        Assert.Single(await MovimientosAsync(lote.Id)); // solo la entrada inicial
        Assert.Empty(await AuditoriasAsync(e.ActorId, AccionesAuditoria.SalidaDeInventario));
    }

    [Fact]
    public async Task Se_puede_retirar_justo_todo_lo_que_hay_y_el_lote_queda_en_cero()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 10);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(0, await UnidadesAsync(lote.Id));

        // Y ya no se puede retirar nada más.
        Assert.False((await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 1)).Exito);
    }

    [Fact]
    public async Task Un_ajuste_que_resta_tampoco_puede_dejar_el_lote_en_negativo()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.AjusteDisminuye, 11, "Conteo físico");

        Assert.False(resultado.Exito);
        Assert.Contains("solo tiene 10", resultado.Error);
        Assert.Equal(10, await UnidadesAsync(lote.Id));
    }

    [Fact]
    public async Task El_stock_se_controla_por_lote_y_no_se_puede_tomar_de_otro()
    {
        var e = await PrepararAsync();
        var chico = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio, 5);
        var grande = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio.AddDays(30), 100);

        // En total hay 105, pero el lote chico solo tiene 5.
        var resultado = await MoverAsync(e.ActorId, chico.Id, OperacionDeInventario.Salida, 20);

        Assert.False(resultado.Exito);
        Assert.Equal(5, await UnidadesAsync(chico.Id));
        Assert.Equal(100, await UnidadesAsync(grande.Id));
    }

    // ---------- RN-05: lotes vencidos ----------

    [Fact]
    public async Task Un_lote_vencido_no_admite_salidas_ni_entradas()
    {
        var e = await PrepararAsync();
        var vencido = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, Ayer, 10);

        var salida = await MoverAsync(e.ActorId, vencido.Id, OperacionDeInventario.Salida, 1);
        var entrada = await MoverAsync(e.ActorId, vencido.Id, OperacionDeInventario.Entrada, 1);

        Assert.False(salida.Exito);
        Assert.Contains("venció el 10/11/2026", salida.Error);
        Assert.Contains("ajuste", salida.Error);
        Assert.False(entrada.Exito);
        Assert.Equal(10, await UnidadesAsync(vencido.Id));
        Assert.Single(await MovimientosAsync(vencido.Id));
    }

    [Fact]
    public async Task Un_lote_vencido_si_admite_un_ajuste_para_descartarlo()
    {
        var e = await PrepararAsync();
        var vencido = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, Ayer, 10);

        var resultado = await MoverAsync(e.ActorId, vencido.Id, OperacionDeInventario.AjusteDisminuye, 10, "Descarte por caducidad");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(0, await UnidadesAsync(vencido.Id));
    }

    [Fact]
    public async Task Un_lote_que_caduca_hoy_todavia_admite_salidas()
    {
        var (e, lote) = await PrepararConLoteAsync(10, caducidad: Hoy);

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 3);

        Assert.True(resultado.Exito, resultado.Error);
    }

    // ---------- Medicamento dado de baja ----------

    [Fact]
    public async Task Un_medicamento_dado_de_baja_no_admite_movimientos()
    {
        var (e, lote) = await PrepararConLoteAsync(10);
        await using (var contexto = db.CrearContexto())
        {
            var medicamento = await contexto.Medicamentos.SingleAsync(m => m.Id == e.Medicamento.Id);
            medicamento.Activo = false;
            await contexto.SaveChangesAsync();
        }

        var resultado = await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Entrada, 1);

        Assert.False(resultado.Exito);
        Assert.Contains("baja", resultado.Error);
        Assert.Equal(10, await UnidadesAsync(lote.Id));
    }

    // ---------- Auditoría (RF-34) ----------

    [Theory]
    [InlineData(OperacionDeInventario.Entrada, AccionesAuditoria.EntradaDeInventario, "+4 unidades")]
    [InlineData(OperacionDeInventario.Salida, AccionesAuditoria.SalidaDeInventario, "-4 unidades")]
    [InlineData(OperacionDeInventario.AjusteAumenta, AccionesAuditoria.AjusteDeInventario, "+4 unidades")]
    [InlineData(OperacionDeInventario.AjusteDisminuye, AccionesAuditoria.AjusteDeInventario, "-4 unidades")]
    public async Task Cada_movimiento_deja_su_auditoria_con_unidades_con_signo(
        OperacionDeInventario operacion, string accion, string fragmentoDelDetalle)
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        await MoverAsync(e.ActorId, lote.Id, operacion, 4, "Motivo de prueba");

        var auditoria = Assert.Single(await AuditoriasAsync(e.ActorId, accion));
        Assert.Equal("Lote", auditoria.Entidad);
        Assert.Equal(lote.Id.ToString(), auditoria.EntidadId);
        Assert.Contains(e.Medicamento.Nombre, auditoria.Detalle);
        Assert.Contains(lote.NumeroLote, auditoria.Detalle);
        Assert.Contains(fragmentoDelDetalle, auditoria.Detalle);
        Assert.Contains("Motivo de prueba", auditoria.Detalle);
    }

    [Fact]
    public async Task Un_movimiento_rechazado_no_deja_auditoria()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 50);

        Assert.Empty(await AuditoriasAsync(e.ActorId, AccionesAuditoria.SalidaDeInventario));
    }

    // ---------- Todo o nada (RNF-05) ----------

    [Fact]
    public async Task Si_la_auditoria_falla_no_queda_el_lote_ni_su_entrada()
    {
        var e = await PrepararAsync();

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new InventarioService(contexto, new AuditoriaQueFalla(), Reloj, Options.Create(new InventarioOpciones()));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.RegistrarLoteAsync(new DatosDeLote(e.Medicamento.Id, "L-1", EnUnAnio, 10), e.ActorId));
        }

        Assert.Empty(await LotesAsync(e.Medicamento.Id));
        await using var verificacion = db.CrearContexto();
        Assert.False(await verificacion.MovimientosInventario.AnyAsync(m => m.UsuarioId == e.ActorId));
    }

    [Fact]
    public async Task Si_la_auditoria_falla_no_queda_el_movimiento()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new InventarioService(contexto, new AuditoriaQueFalla(), Reloj, Options.Create(new InventarioOpciones()));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.RegistrarMovimientoAsync(lote.Id, OperacionDeInventario.Salida, 4, null, e.ActorId));
        }

        Assert.Equal(10, await UnidadesAsync(lote.Id));
        Assert.Single(await MovimientosAsync(lote.Id));
    }

    // ---------- La base de datos vigila lo mismo (segunda línea de defensa) ----------

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_lotes_con_el_mismo_numero_en_un_medicamento()
    {
        var e = await PrepararAsync();
        await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio, 5, numero: "UNICO");

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio, 5, numero: "UNICO"));

        Assert.Contains("UX_Lotes_Medicamento_Numero", ErrorDeSql(error)?.Message);
    }

    [Theory]
    [InlineData(TipoMovimiento.Entrada, -5)]   // una "entrada" que resta
    [InlineData(TipoMovimiento.Salida, 5)]     // una "salida" que suma
    [InlineData(TipoMovimiento.Entrada, 0)]
    [InlineData(TipoMovimiento.Salida, 0)]
    public async Task La_base_de_datos_rechaza_un_movimiento_cuyo_signo_no_corresponde_a_su_clase(TipoMovimiento tipo, int cantidad)
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, tipo, cantidad));

        Assert.Contains("CK_Movimientos_Cantidad_Signo", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_un_ajuste_en_cero_y_uno_sin_motivo()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        var enCero = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Ajuste, 0, "Motivo"));
        var sinMotivo = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Ajuste, -2, observacion: null));
        var motivoVacio = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Ajuste, 2, observacion: ""));

        Assert.Contains("CK_Movimientos_Cantidad_Signo", ErrorDeSql(enCero)?.Message);
        Assert.Contains("CK_Movimientos_Ajuste_Con_Motivo", ErrorDeSql(sinMotivo)?.Message);
        Assert.Contains("CK_Movimientos_Ajuste_Con_Motivo", ErrorDeSql(motivoVacio)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_acepta_los_movimientos_con_el_signo_correcto()
    {
        var (e, lote) = await PrepararConLoteAsync(10);

        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Entrada, 5);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Salida, -3);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, e.ActorId, TipoMovimiento.Ajuste, -2, "Motivo");

        Assert.Equal(10, await UnidadesAsync(lote.Id));
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_un_lote_con_cantidad_inicial_invalida()
    {
        var e = await PrepararAsync();

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio, unidades: 0));

        Assert.Contains("CK_", ErrorDeSql(error)?.Message);
    }

    // ---------- Varios intentos a la vez (RN-04, RNF-05) ----------

    [Fact]
    public async Task Si_varias_personas_retiran_todo_el_lote_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 4;
        var (e, lote) = await PrepararConLoteAsync(10);

        // Todos esperan en la misma "línea de salida" y arrancan juntos, cada uno con su propia conexión (como pestañas distintas).
        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            return await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 10);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));

        // Quedó en cero (nunca en negativo), con UNA sola salida y una sola auditoría.
        Assert.Equal(0, await UnidadesAsync(lote.Id));
        Assert.Single((await MovimientosAsync(lote.Id)).Where(m => m.Tipo == TipoMovimiento.Salida));
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.SalidaDeInventario));
    }

    [Fact]
    public async Task Varias_salidas_pequenas_a_la_vez_nunca_retiran_mas_de_lo_que_hay()
    {
        const int Intentos = 6;
        var (e, lote) = await PrepararConLoteAsync(10);

        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            return await MoverAsync(e.ActorId, lote.Id, OperacionDeInventario.Salida, 3);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        // Con 10 unidades caben a lo mucho tres salidas de 3. Cuántas ganan depende de los bloqueos, pero siempre alguna gana y el
        // lote jamás queda en negativo: lo retirado es exactamente lo que registraron las salidas que sí se guardaron.
        var exitos = resultados.Count(r => r.Exito);
        Assert.InRange(exitos, 1, 3);
        Assert.Equal(10 - 3 * exitos, await UnidadesAsync(lote.Id));
        Assert.True(await UnidadesAsync(lote.Id) >= 0);
        Assert.Equal(exitos, (await AuditoriasAsync(e.ActorId, AccionesAuditoria.SalidaDeInventario)).Count);
    }

    [Fact]
    public async Task Si_varias_personas_registran_el_mismo_lote_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 5;
        var e = await PrepararAsync();

        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            return await RegistrarLoteAsync(e.ActorId, e.Medicamento.Id, "MISMO", EnUnAnio, 10);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));

        var lote = Assert.Single(await LotesAsync(e.Medicamento.Id));
        Assert.Single(await MovimientosAsync(lote.Id));
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.LoteRegistrado));
    }

    // ---------- Consulta de un lote ----------

    [Fact]
    public async Task Obtener_un_lote_devuelve_sus_unidades_y_su_estado()
    {
        var e = await PrepararAsync();
        var vigente = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, EnUnAnio, 10);
        var porCaducar = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, Hoy.AddDays(30), 7);
        var vencido = await InventarioDePrueba.CrearLoteAsync(db, e.Medicamento.Id, e.ActorId, Ayer, 3);
        await MoverAsync(e.ActorId, vigente.Id, OperacionDeInventario.Salida, 4);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var a = await servicio.ObtenerLoteAsync(vigente.Id);
        var b = await servicio.ObtenerLoteAsync(porCaducar.Id);
        var c = await servicio.ObtenerLoteAsync(vencido.Id);

        Assert.Equal((6, EstadoDeLote.Vigente), (a!.Unidades, a.Estado));
        Assert.Equal((7, EstadoDeLote.PorCaducar), (b!.Unidades, b.Estado));
        Assert.Equal((3, EstadoDeLote.Vencido), (c!.Unidades, c.Estado));
        Assert.Equal(e.Medicamento.Nombre, a.MedicamentoNombre);
        Assert.True(a.MedicamentoActivo);
        Assert.Null(await servicio.ObtenerLoteAsync(int.MaxValue));
    }
}
