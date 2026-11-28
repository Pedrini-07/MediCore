using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Inventario;

namespace MediCore.Tests.Servicios;

/// <summary>
/// Las reglas puras del inventario (RN-05, RF-27, RF-28). No usan base de datos: son las mismas reglas que usan la pantalla, el registro de
/// movimientos y las alertas, y aquí se prueban sus bordes uno por uno (el día exacto de caducidad, el stock justo en el mínimo...).
/// </summary>
public class ReglasDeInventarioTests
{
    private static readonly DateOnly Hoy = new(2026, 11, 11);

    private static LoteConExistencia Lote(int id, DateOnly caducidad, int unidades) =>
        new(id, 1, $"L{id}", caducidad, 100, unidades);

    // ---------- Estado de un lote (RN-05, decisión T-39) ----------

    [Fact]
    public void Un_lote_que_caduca_hoy_sigue_vigente_hasta_el_final_del_dia()
    {
        Assert.False(ReglasDeInventario.EstaVencido(Hoy, Hoy));
        Assert.Equal(EstadoDeLote.PorCaducar, ReglasDeInventario.EstadoDe(Hoy, Hoy, diasAviso: 30));
    }

    [Fact]
    public void Un_lote_esta_vencido_desde_el_dia_siguiente_a_su_caducidad()
    {
        Assert.True(ReglasDeInventario.EstaVencido(Hoy.AddDays(-1), Hoy));
        Assert.Equal(EstadoDeLote.Vencido, ReglasDeInventario.EstadoDe(Hoy.AddDays(-1), Hoy, diasAviso: 30));
    }

    [Theory]
    [InlineData(1, EstadoDeLote.PorCaducar)]
    [InlineData(29, EstadoDeLote.PorCaducar)]
    [InlineData(30, EstadoDeLote.PorCaducar)] // el último día de la ventana todavía avisa
    [InlineData(31, EstadoDeLote.Vigente)]
    [InlineData(365, EstadoDeLote.Vigente)]
    public void El_aviso_de_caducidad_empieza_a_los_30_dias(int diasParaCaducar, EstadoDeLote esperado)
    {
        Assert.Equal(esperado, ReglasDeInventario.EstadoDe(Hoy.AddDays(diasParaCaducar), Hoy, diasAviso: 30));
    }

    [Fact]
    public void La_ventana_de_aviso_se_puede_cambiar()
    {
        var caducidad = Hoy.AddDays(45);

        Assert.Equal(EstadoDeLote.Vigente, ReglasDeInventario.EstadoDe(caducidad, Hoy, diasAviso: 30));
        Assert.Equal(EstadoDeLote.PorCaducar, ReglasDeInventario.EstadoDe(caducidad, Hoy, diasAviso: 60));
    }

    // ---------- Nivel de stock (RF-27, decisión T-38) ----------

    [Theory]
    [InlineData(11, 10, NivelDeStock.Normal)]
    [InlineData(10, 10, NivelDeStock.Bajo)] // "llegue al mínimo": igual al mínimo ya avisa
    [InlineData(1, 10, NivelDeStock.Bajo)]
    [InlineData(0, 10, NivelDeStock.SinExistencias)]
    [InlineData(0, 0, NivelDeStock.SinExistencias)] // con mínimo cero solo avisa al agotarse
    [InlineData(1, 0, NivelDeStock.Normal)]
    [InlineData(-5, 10, NivelDeStock.SinExistencias)] // nunca debería pasar, pero no debe verse como "normal"
    public void El_nivel_de_stock_compara_lo_disponible_con_el_minimo(int disponible, int minimo, NivelDeStock esperado)
    {
        Assert.Equal(esperado, ReglasDeInventario.NivelDe(disponible, minimo));
    }

    // ---------- Disponible y vencidas (RN-05) ----------

    [Fact]
    public void Lo_disponible_solo_cuenta_lotes_vigentes_y_las_vencidas_se_cuentan_aparte()
    {
        var lotes = new[]
        {
            Lote(1, Hoy.AddDays(-1), 7),    // vencido
            Lote(2, Hoy, 20),               // caduca hoy: vigente
            Lote(3, Hoy.AddDays(100), 30),  // vigente
            Lote(4, Hoy.AddDays(-30), 3),   // vencido
        };

        var (disponible, vencidas) = ReglasDeInventario.Sumar(lotes, Hoy);

        Assert.Equal(50, disponible);
        Assert.Equal(10, vencidas);
    }

    [Fact]
    public void Sin_lotes_no_hay_nada_disponible()
    {
        Assert.Equal((0, 0), ReglasDeInventario.Sumar([], Hoy));
    }

    // ---------- Recomendación de surtido (RF-28) ----------

    [Fact]
    public void Se_recomienda_el_lote_vigente_que_caduca_primero()
    {
        var lotes = new[] { Lote(1, Hoy.AddDays(200), 50), Lote(2, Hoy.AddDays(40), 5), Lote(3, Hoy.AddDays(90), 80) };

        Assert.Equal(2, ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy)?.Id);
    }

    [Fact]
    public void Nunca_se_recomienda_un_lote_vencido_aunque_sea_el_que_caduco_primero()
    {
        var lotes = new[] { Lote(1, Hoy.AddDays(-10), 99), Lote(2, Hoy.AddDays(60), 5) };

        Assert.Equal(2, ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy)?.Id);
    }

    [Fact]
    public void Un_lote_agotado_no_se_recomienda()
    {
        var lotes = new[] { Lote(1, Hoy.AddDays(5), 0), Lote(2, Hoy.AddDays(60), 5) };

        Assert.Equal(2, ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy)?.Id);
    }

    [Fact]
    public void El_lote_que_caduca_hoy_todavia_se_puede_recomendar()
    {
        var lotes = new[] { Lote(1, Hoy, 4), Lote(2, Hoy.AddDays(60), 5) };

        Assert.Equal(1, ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy)?.Id);
    }

    [Fact]
    public void Con_la_misma_caducidad_gana_el_lote_registrado_primero()
    {
        var lotes = new[] { Lote(8, Hoy.AddDays(30), 5), Lote(3, Hoy.AddDays(30), 5) };

        Assert.Equal(3, ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy)?.Id);
    }

    [Fact]
    public void Si_solo_hay_lotes_vencidos_o_agotados_no_se_recomienda_ninguno()
    {
        var lotes = new[] { Lote(1, Hoy.AddDays(-1), 10), Lote(2, Hoy.AddDays(30), 0) };

        Assert.Null(ReglasDeInventario.ElegirLoteParaSurtir(lotes, Hoy));
        Assert.Null(ReglasDeInventario.ElegirLoteParaSurtir([], Hoy));
    }

    // ---------- Opciones ----------

    [Theory]
    [InlineData(30, 30)]
    [InlineData(1, 1)]
    [InlineData(365, 365)]
    [InlineData(0, 30)]
    [InlineData(-4, 30)]
    [InlineData(5000, 30)]
    public void Un_valor_absurdo_en_la_configuracion_vuelve_al_valor_por_defecto(int configurado, int esperado)
    {
        var opciones = new InventarioOpciones { DiasAvisoCaducidad = configurado };

        Assert.Equal(esperado, opciones.DiasAvisoEfectivos);
    }

    [Fact]
    public void El_aviso_de_caducidad_es_de_30_dias_si_no_se_configura()
    {
        Assert.Equal(30, new InventarioOpciones().DiasAvisoEfectivos);
    }

    // ---------- Textos ----------

    [Fact]
    public void Cada_valor_de_las_listas_tiene_su_propio_texto_en_espanol()
    {
        var estados = Enum.GetValues<EstadoDeLote>().Select(e => TextosDeInventario.Nombre(e)).ToList();
        var niveles = Enum.GetValues<NivelDeStock>().Select(n => TextosDeInventario.Nombre(n)).ToList();
        var tipos = Enum.GetValues<TipoMovimiento>().Select(t => TextosDeInventario.Nombre(t)).ToList();
        var operaciones = TextosDeInventario.Operaciones.Select(o => TextosDeInventario.Nombre(o)).ToList();

        foreach (var textos in new[] { estados, niveles, tipos, operaciones })
        {
            Assert.All(textos, texto => Assert.False(string.IsNullOrWhiteSpace(texto)));
            Assert.Equal(textos.Count, textos.Distinct().Count());
        }

        // Las cuatro operaciones se ofrecen en la lista desplegable.
        Assert.Equal(Enum.GetValues<OperacionDeInventario>().Length, operaciones.Count);
    }
}
