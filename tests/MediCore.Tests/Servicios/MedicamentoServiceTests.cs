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
/// RF-22, RF-25, RN-05: catálogo de medicamentos y sus existencias. Se prueba con la base de datos real: nombres limpios y sin repetir (también
/// contra la base de datos), que lo disponible solo cuente lotes vigentes, que la baja se bloquee mientras queden unidades (vencidas o no) y que
/// las bajas y reactivaciones se auditen sin dejar nada a medias.
/// Reloj fijo: "hoy" es el miércoles 11 de noviembre de 2026. Las pruebas de una clase corren una tras otra sobre la misma base de datos; por eso
/// cada una usa nombres únicos (una "marca" en el nombre) y busca solo lo suyo.
/// </summary>
public class MedicamentoServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateOnly Hoy = new(2026, 11, 11);
    private static readonly DateOnly Ayer = Hoy.AddDays(-1);
    private static readonly DateOnly EnUnAnio = Hoy.AddDays(365);

    private static MedicamentoService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()));

    private static InventarioService ServicioDeInventario(AppDbContext contexto) =>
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

    private async Task<Resultado> CrearAsync(string nombre, int stockMinimo = 10)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).CrearAsync(new DatosMedicamento(nombre, stockMinimo));
    }

    private async Task<Resultado> CambiarEstadoAsync(string actorId, int id, bool activo)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).CambiarEstadoAsync(id, activo, actorId);
    }

    private async Task<Medicamento?> PorNombreAsync(string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Medicamentos.AsNoTracking().FirstOrDefaultAsync(m => m.Nombre == nombre);
    }

    private async Task<Medicamento> PorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Medicamentos.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<Paginado<MedicamentoResumen>> ListarAsync(string? busqueda, bool incluirInactivos = false, int pagina = 1)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ListarAsync(busqueda, incluirInactivos, pagina);
    }

    private async Task<DetalleDeMedicamento?> ObtenerAsync(int id, int pagina = 1, bool incluirAgotados = false)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ObtenerAsync(id, pagina, incluirAgotados);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId && a.Accion == accion).ToListAsync();
    }

    // ---------- Crear y editar (RF-22) ----------

    [Fact]
    public async Task Crear_un_medicamento_lo_guarda_activo_con_el_nombre_limpio()
    {
        var marca = InventarioDePrueba.MarcaUnica();

        var resultado = await CrearAsync($"  Paracetamol   {marca}  500 mg ", stockMinimo: 25);

        Assert.True(resultado.Exito, resultado.Error);
        var medicamento = await PorNombreAsync($"Paracetamol {marca} 500 mg");
        Assert.NotNull(medicamento);
        Assert.True(medicamento.Activo);
        Assert.Equal(25, medicamento.StockMinimo);
    }

    [Fact]
    public async Task El_nombre_de_un_medicamento_no_se_repite_sin_importar_mayusculas_ni_espacios()
    {
        var nombre = InventarioDePrueba.NombreUnico();
        await CrearAsync(nombre);

        var repetido = await CrearAsync("  " + nombre.ToUpperInvariant().Replace(" ", "   ") + " ");

        Assert.False(repetido.Exito);
        Assert.Contains("Ya existe", repetido.Error);
    }

    [Theory]
    [InlineData("", 10, "nombre")]
    [InlineData("   ", 10, "nombre")]
    [InlineData("Ibuprofeno", -1, "stock mínimo")]
    [InlineData("Ibuprofeno", 1_000_001, "stock mínimo")]
    public async Task Un_medicamento_con_datos_invalidos_se_rechaza(string nombre, int stockMinimo, string fragmentoDelError)
    {
        var resultado = await CrearAsync(nombre, stockMinimo);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelError, resultado.Error);
    }

    [Fact]
    public async Task El_nombre_no_puede_pasar_de_150_caracteres()
    {
        var resultado = await CrearAsync(new string('A', 151));

        Assert.False(resultado.Exito);
        Assert.Contains("150", resultado.Error);
    }

    [Fact]
    public async Task El_stock_minimo_puede_ser_cero()
    {
        var nombre = InventarioDePrueba.NombreUnico();

        Assert.True((await CrearAsync(nombre, stockMinimo: 0)).Exito);
        Assert.Equal(0, (await PorNombreAsync(nombre))!.StockMinimo);
    }

    [Fact]
    public async Task Si_varias_personas_crean_el_mismo_nombre_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 5;
        var nombre = InventarioDePrueba.NombreUnico();

        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            return await CrearAsync(nombre);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));

        await using var contexto = db.CrearContexto();
        Assert.Equal(1, await contexto.Medicamentos.CountAsync(m => m.Nombre == nombre));
    }

    [Fact]
    public async Task Editar_cambia_el_nombre_y_el_stock_minimo_y_tambien_funciona_con_uno_de_baja()
    {
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 5, activo: false);
        var nuevoNombre = InventarioDePrueba.NombreUnico();

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).ActualizarAsync(medicamento.Id, new DatosMedicamento("  " + nuevoNombre + " ", 40));
            Assert.True(resultado.Exito, resultado.Error);
        }

        var guardado = await PorIdAsync(medicamento.Id);
        Assert.Equal(nuevoNombre, guardado.Nombre);
        Assert.Equal(40, guardado.StockMinimo);
        Assert.False(guardado.Activo); // editar no lo reactiva
    }

    [Fact]
    public async Task Editar_no_permite_el_nombre_de_otro_medicamento_pero_si_conservar_el_propio()
    {
        var uno = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var otro = await InventarioDePrueba.CrearMedicamentoAsync(db);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var choque = await servicio.ActualizarAsync(uno.Id, new DatosMedicamento(otro.Nombre, 10));
        var propio = await servicio.ActualizarAsync(uno.Id, new DatosMedicamento(uno.Nombre, 99));

        Assert.False(choque.Exito);
        Assert.Contains("Ya existe", choque.Error);
        Assert.True(propio.Exito, propio.Error);
    }

    [Fact]
    public async Task Editar_un_medicamento_inexistente_se_rechaza()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).ActualizarAsync(int.MaxValue, new DatosMedicamento("X", 1));

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
    }

    // ---------- La base de datos vigila lo mismo (segunda línea de defensa) ----------

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_medicamentos_con_el_mismo_nombre()
    {
        var existente = await InventarioDePrueba.CrearMedicamentoAsync(db);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.CrearMedicamentoAsync(db, nombre: existente.Nombre.ToUpperInvariant()));

        Assert.Contains("IX_Medicamentos_Nombre", ErrorDeSql(error)?.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public async Task La_base_de_datos_rechaza_un_stock_minimo_fuera_de_rango(int stockMinimo)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: stockMinimo));

        Assert.Contains("CK_Medicamentos_StockMinimo", ErrorDeSql(error)?.Message);
    }

    // ---------- Listar y existencias (RF-25, RN-05) ----------

    [Fact]
    public async Task La_lista_calcula_lo_disponible_solo_con_lotes_vigentes_y_aparte_lo_vencido()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 20);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 30);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Hoy, 5);       // caduca hoy: todavía vigente
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Ayer, 12);     // vencido: no cuenta como disponible

        var lista = await ListarAsync(medicamento.Nombre);

        var fila = Assert.Single(lista.Elementos);
        Assert.Equal(35, fila.Disponible);
        Assert.Equal(12, fila.Vencidas);
        Assert.Equal(1, fila.LotesPorCaducar); // el que caduca hoy
        Assert.Equal(NivelDeStock.Normal, fila.Nivel);
    }

    [Fact]
    public async Task Las_salidas_y_los_ajustes_bajan_lo_disponible()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        var lote = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 50);
        await using (var contexto = db.CrearContexto())
        {
            var inventario = ServicioDeInventario(contexto);
            Assert.True((await inventario.RegistrarMovimientoAsync(lote.Id, OperacionDeInventario.Salida, 30, null, actor)).Exito);
            Assert.True((await inventario.RegistrarMovimientoAsync(lote.Id, OperacionDeInventario.AjusteDisminuye, 4, "Rotura", actor)).Exito);
            Assert.True((await inventario.RegistrarMovimientoAsync(lote.Id, OperacionDeInventario.Entrada, 2, null, actor)).Exito);
        }

        var fila = Assert.Single((await ListarAsync(medicamento.Nombre)).Elementos);

        Assert.Equal(18, fila.Disponible); // 50 - 30 - 4 + 2
    }

    [Theory]
    [InlineData(11, 10, NivelDeStock.Normal)]
    [InlineData(10, 10, NivelDeStock.Bajo)]
    [InlineData(3, 10, NivelDeStock.Bajo)]
    public async Task La_lista_marca_el_nivel_de_stock_frente_al_minimo(int unidades, int minimo, NivelDeStock esperado)
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: minimo);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, unidades);

        var fila = Assert.Single((await ListarAsync(medicamento.Nombre)).Elementos);

        Assert.Equal(esperado, fila.Nivel);
    }

    [Fact]
    public async Task Un_medicamento_cuyo_unico_lote_esta_vencido_figura_sin_existencias()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 0);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Ayer, 40);

        var fila = Assert.Single((await ListarAsync(medicamento.Nombre)).Elementos);

        Assert.Equal(0, fila.Disponible);
        Assert.Equal(40, fila.Vencidas);
        Assert.Equal(NivelDeStock.SinExistencias, fila.Nivel);
    }

    [Fact]
    public async Task Un_medicamento_nuevo_sin_lotes_figura_sin_existencias()
    {
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);

        var fila = Assert.Single((await ListarAsync(medicamento.Nombre)).Elementos);

        Assert.Equal((0, 0, 0), (fila.Disponible, fila.Vencidas, fila.LotesPorCaducar));
        Assert.Equal(NivelDeStock.SinExistencias, fila.Nivel);
    }

    [Fact]
    public async Task Un_lote_agotado_no_cuenta_como_por_caducar()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var lote = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Hoy.AddDays(10), 5);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, actor, TipoMovimiento.Salida, -5);

        var fila = Assert.Single((await ListarAsync(medicamento.Nombre)).Elementos);

        Assert.Equal(0, fila.LotesPorCaducar);
    }

    [Fact]
    public async Task La_lista_oculta_los_dados_de_baja_salvo_que_se_pidan_y_filtra_por_nombre()
    {
        var marca = InventarioDePrueba.MarcaUnica();
        var activo = await InventarioDePrueba.CrearMedicamentoAsync(db, InventarioDePrueba.NombreUnico(marca));
        var deBaja = await InventarioDePrueba.CrearMedicamentoAsync(db, InventarioDePrueba.NombreUnico(marca), activo: false);
        await InventarioDePrueba.CrearMedicamentoAsync(db); // otro, sin la marca

        var soloActivos = await ListarAsync(marca);
        var todos = await ListarAsync(marca, incluirInactivos: true);

        Assert.Equal(new[] { activo.Id }, soloActivos.Elementos.Select(m => m.Id));
        Assert.Equal(2, todos.Total);
        Assert.Contains(todos.Elementos, m => m.Id == deBaja.Id && !m.Activo);
    }

    [Fact]
    public async Task La_lista_se_pagina_de_diez_en_diez()
    {
        var marca = InventarioDePrueba.MarcaUnica();
        for (var i = 0; i < 12; i++)
        {
            await InventarioDePrueba.CrearMedicamentoAsync(db, InventarioDePrueba.NombreUnico(marca));
        }

        var primera = await ListarAsync(marca);
        var segunda = await ListarAsync(marca, pagina: 2);
        var fueraDeRango = await ListarAsync(marca, pagina: 99);

        Assert.Equal(12, primera.Total);
        Assert.Equal(2, primera.TotalPaginas);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal(2, segunda.Elementos.Count);
        Assert.Equal(2, fueraDeRango.Pagina); // una página fuera de rango se ajusta a la última
        Assert.Empty(primera.Elementos.Select(m => m.Id).Intersect(segunda.Elementos.Select(m => m.Id)));
    }

    // ---------- Detalle: lotes, lote sugerido e historial (RF-24, RF-28) ----------

    [Fact]
    public async Task El_detalle_muestra_los_lotes_con_su_estado_y_sugiere_el_vigente_que_caduca_primero()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        var lejano = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 50);
        var proximo = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Hoy.AddDays(20), 8);
        var vencido = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Ayer, 9);

        var detalle = await ObtenerAsync(medicamento.Id);

        Assert.NotNull(detalle);
        Assert.Equal(58, detalle.Disponible);
        Assert.Equal(9, detalle.Vencidas);
        Assert.Equal(30, detalle.DiasAviso);
        Assert.Equal(NivelDeStock.Normal, detalle.Nivel);

        // Del que caduca primero al último, con su estado.
        Assert.Equal(new[] { vencido.Id, proximo.Id, lejano.Id }, detalle.Lotes.Select(l => l.Id));
        Assert.Equal(
            new[] { EstadoDeLote.Vencido, EstadoDeLote.PorCaducar, EstadoDeLote.Vigente },
            detalle.Lotes.Select(l => l.Estado));

        // RF-28: el sugerido es el vigente que caduca primero, nunca el vencido (aunque caduque antes).
        Assert.Equal(proximo.Id, detalle.LoteSugerido?.Id);
        Assert.Single(detalle.Lotes, l => l.Sugerido);
    }

    [Fact]
    public async Task Si_solo_hay_lotes_vencidos_el_detalle_no_sugiere_ninguno()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Ayer, 9);

        var detalle = await ObtenerAsync(medicamento.Id);

        Assert.NotNull(detalle);
        Assert.Null(detalle.LoteSugerido);
        Assert.DoesNotContain(detalle.Lotes, l => l.Sugerido);
    }

    [Fact]
    public async Task Los_lotes_agotados_solo_aparecen_si_se_piden()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var agotado = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 5);
        var conUnidades = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio.AddDays(1), 7);
        await InventarioDePrueba.AgregarMovimientoAsync(db, agotado.Id, actor, TipoMovimiento.Salida, -5);

        var sinAgotados = await ObtenerAsync(medicamento.Id);
        var conAgotados = await ObtenerAsync(medicamento.Id, incluirAgotados: true);

        Assert.Equal(new[] { conUnidades.Id }, sinAgotados!.Lotes.Select(l => l.Id));
        Assert.Equal(2, conAgotados!.Lotes.Count);
        Assert.False(sinAgotados.IncluyeAgotados);
        Assert.True(conAgotados.IncluyeAgotados);
    }

    [Fact]
    public async Task El_historial_muestra_primero_el_movimiento_mas_reciente_con_quien_lo_registro()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var lote = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 10);
        await using (var contexto = db.CrearContexto())
        {
            await ServicioDeInventario(contexto).RegistrarMovimientoAsync(lote.Id, OperacionDeInventario.Salida, 4, "Surtido", actor);
        }

        var detalle = await ObtenerAsync(medicamento.Id);

        var movimientos = detalle!.Movimientos.Elementos;
        Assert.Equal(2, movimientos.Count);
        Assert.Equal(TipoMovimiento.Salida, movimientos[0].Tipo); // la salida de hoy (11/11) es más reciente que el alta (01/11)
        Assert.Equal(-4, movimientos[0].Cantidad);
        Assert.Equal("Surtido", movimientos[0].Observacion);
        Assert.Equal("Recepción de prueba", movimientos[0].Usuario);
        Assert.Equal(lote.NumeroLote, movimientos[0].NumeroLote);
        Assert.Equal(TipoMovimiento.Entrada, movimientos[1].Tipo);
    }

    [Fact]
    public async Task El_historial_se_pagina_de_diez_en_diez()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var lote = await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 100);
        for (var i = 0; i < 11; i++)
        {
            await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, actor, TipoMovimiento.Salida, -1);
        }

        var primera = await ObtenerAsync(medicamento.Id);
        var segunda = await ObtenerAsync(medicamento.Id, pagina: 2);

        Assert.Equal(12, primera!.Movimientos.Total); // el alta + 11 salidas
        Assert.Equal(10, primera.Movimientos.Elementos.Count);
        Assert.Equal(2, segunda!.Movimientos.Elementos.Count);
    }

    [Fact]
    public async Task El_detalle_de_un_medicamento_inexistente_es_nulo()
    {
        Assert.Null(await ObtenerAsync(int.MaxValue));
    }

    // ---------- Baja y reactivación (RF-22) ----------

    [Fact]
    public async Task No_se_puede_dar_de_baja_un_medicamento_con_unidades_en_existencia()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, EnUnAnio, 7);

        var resultado = await CambiarEstadoAsync(actor, medicamento.Id, activo: false);

        Assert.False(resultado.Exito);
        Assert.Contains("7 unidades", resultado.Error);
        Assert.Contains("ajuste", resultado.Error);
        Assert.True((await PorIdAsync(medicamento.Id)).Activo);
        Assert.Empty(await AuditoriasAsync(actor, AccionesAuditoria.MedicamentoDesactivado));
    }

    [Fact]
    public async Task Las_unidades_de_lotes_vencidos_tambien_impiden_la_baja()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);
        await InventarioDePrueba.CrearLoteAsync(db, medicamento.Id, actor, Ayer, 1);

        var resultado = await CambiarEstadoAsync(actor, medicamento.Id, activo: false);

        Assert.False(resultado.Exito);
        Assert.Contains("1 unidad", resultado.Error);
        Assert.Contains("vencidos", resultado.Error);
    }

    [Fact]
    public async Task Se_puede_dar_de_baja_un_medicamento_sin_lotes_o_con_todos_sus_lotes_en_cero_y_se_audita()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var sinLotes = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var enCero = await InventarioDePrueba.CrearMedicamentoAsync(db);
        var lote = await InventarioDePrueba.CrearLoteAsync(db, enCero.Id, actor, EnUnAnio, 7);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, actor, TipoMovimiento.Salida, -7);

        Assert.True((await CambiarEstadoAsync(actor, sinLotes.Id, activo: false)).Exito);
        Assert.True((await CambiarEstadoAsync(actor, enCero.Id, activo: false)).Exito);

        Assert.False((await PorIdAsync(sinLotes.Id)).Activo);
        Assert.False((await PorIdAsync(enCero.Id)).Activo);
        var auditorias = await AuditoriasAsync(actor, AccionesAuditoria.MedicamentoDesactivado);
        Assert.Equal(2, auditorias.Count);
        Assert.All(auditorias, a => Assert.Equal("Medicamento", a.Entidad));
        Assert.Contains(auditorias, a => a.Detalle == sinLotes.Nombre);
    }

    [Fact]
    public async Task Reactivar_un_medicamento_se_audita_y_repetir_la_operacion_no_ensucia_la_auditoria()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db, activo: false);

        Assert.True((await CambiarEstadoAsync(actor, medicamento.Id, activo: true)).Exito);
        Assert.True((await CambiarEstadoAsync(actor, medicamento.Id, activo: true)).Exito); // ya estaba activo: no es un error

        Assert.True((await PorIdAsync(medicamento.Id)).Activo);
        Assert.Single(await AuditoriasAsync(actor, AccionesAuditoria.MedicamentoActivado));
    }

    [Fact]
    public async Task Dar_de_baja_un_medicamento_inexistente_se_rechaza()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);

        var resultado = await CambiarEstadoAsync(actor, int.MaxValue, activo: false);

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_la_baja_no_se_guarda()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new MedicamentoService(contexto, new AuditoriaQueFalla(), Reloj, Options.Create(new InventarioOpciones()));
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CambiarEstadoAsync(medicamento.Id, false, actor));
        }

        Assert.True((await PorIdAsync(medicamento.Id)).Activo);
    }

    [Fact]
    public async Task Si_se_da_de_baja_y_se_registra_un_lote_a_la_vez_solo_una_de_las_dos_gana()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(db);

        var salida = new TaskCompletionSource();
        var baja = Task.Run(async () =>
        {
            await salida.Task;
            return await CambiarEstadoAsync(actor, medicamento.Id, activo: false);
        });
        var lote = Task.Run(async () =>
        {
            await salida.Task;
            await using var contexto = db.CrearContexto();
            return await ServicioDeInventario(contexto).RegistrarLoteAsync(new DatosDeLote(medicamento.Id, "CARRERA", EnUnAnio, 10), actor);
        });
        salida.SetResult();
        var resultados = await Task.WhenAll(baja, lote);

        Assert.Single(resultados, r => r.Exito);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(resultados, r => !r.Exito).Error));

        // Nunca queda un medicamento de baja con unidades dentro: o quedó activo con su lote, o de baja y sin lotes.
        await using var verificacion = db.CrearContexto();
        var lotes = await verificacion.Lotes.CountAsync(l => l.MedicamentoId == medicamento.Id);
        if ((await PorIdAsync(medicamento.Id)).Activo)
        {
            Assert.Equal(1, lotes);
        }
        else
        {
            Assert.Equal(0, lotes);
        }
    }
}
