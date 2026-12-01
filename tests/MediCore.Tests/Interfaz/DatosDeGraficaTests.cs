using System.Text.Json;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Dashboard;
using MediCore.Web.Services.Habitaciones;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Inventario;
using MediCore.Web.ViewModels.Dashboard;

namespace MediCore.Tests.Interfaz;

/// <summary>
/// R4: la gráfica nunca calcula, solo dibuja lo que se le manda. Estas pruebas revisan que los números que viajan a Chart.js (en JSON) sean
/// exactamente los del servicio, en el orden correcto, y que el texto del periodo se lea bien. No necesitan base de datos ni navegador.
/// </summary>
public class DatosDeGraficaTests
{
    private static readonly DateOnly Hoy = new(2026, 11, 11);

    private static AlertaDeStock Critico(int id, string nombre, int disponible, int minimo) =>
        new(id, nombre, disponible, minimo, Vencidas: 0, ReglasDeInventario.NivelDe(disponible, minimo));

    [Fact]
    public void La_grafica_de_citas_lleva_programadas_atendidas_y_canceladas_en_ese_orden()
    {
        var datos = DatosDeGrafica.DeCitas(new IndicadoresDeCitas(PeriodoDeCitas.Todo, 12, 7, 2, ProgramadasVencidas: 3));

        Assert.Equal(new[] { "Programadas", "Atendidas", "Canceladas" }, datos.Etiquetas.ToArray());
        var serie = Assert.Single(datos.Series);
        Assert.Equal(new[] { 12, 7, 2 }, serie.Valores.ToArray());
        Assert.False(datos.Apilada);
        Assert.Equal("citas", datos.Unidad);
    }

    [Fact]
    public void La_grafica_de_camas_es_una_sola_barra_apilada_que_suma_todas_las_camas()
    {
        var camas = OcupacionDeCamas.Desde(
        [
            EstadoDeCama.Ocupada, EstadoDeCama.Ocupada, EstadoDeCama.Libre, EstadoDeCama.FueraDeServicio,
        ]);

        var datos = DatosDeGrafica.DeCamas(camas);

        Assert.True(datos.Apilada);
        Assert.Equal(new[] { "Camas" }, datos.Etiquetas.ToArray());
        Assert.Equal(new[] { "Ocupadas", "Libres", "Fuera de servicio" }, datos.Series.Select(s => s.Nombre).ToArray());
        Assert.Equal(new[] { 2, 1, 1 }, datos.Series.Select(s => Assert.Single(s.Valores)).ToArray());
        Assert.Equal(camas.Total, datos.Series.Sum(s => s.Valores.Sum()));

        // "Fuera de servicio" va en el color que se atenúa: es lo que no se puede usar, no una categoría más.
        Assert.Equal(new[] { "principal", "secundario", "apagado" }, datos.Series.Select(s => s.Color).ToArray());
    }

    [Fact]
    public void La_grafica_de_existencias_toma_los_diez_mas_graves_en_su_orden_y_cada_serie_tiene_un_valor_por_medicamento()
    {
        var medicamentos = Enumerable.Range(1, 12)
            .Select(i => Critico(i, $"Medicamento {i}", disponible: i - 1, minimo: 20 + i))
            .ToList();

        var datos = DatosDeGrafica.DeExistencias(new ExistenciasCriticas(medicamentos));

        Assert.Equal(DatosDeGrafica.MaximoDeMedicamentosGraficados, datos.Etiquetas.Count);
        Assert.Equal(medicamentos.Take(10).Select(m => m.Nombre).ToArray(), datos.Etiquetas.ToArray());

        var disponibles = Assert.Single(datos.Series, s => s.Nombre == "Disponibles");
        var minimos = Assert.Single(datos.Series, s => s.Nombre == "Stock mínimo");
        Assert.Equal(medicamentos.Take(10).Select(m => m.Disponible).ToArray(), disponibles.Valores.ToArray());
        Assert.Equal(medicamentos.Take(10).Select(m => m.StockMinimo).ToArray(), minimos.Valores.ToArray());
        Assert.Equal("principal", disponibles.Color);
        Assert.Equal("apagado", minimos.Color);
        Assert.False(datos.Apilada);
    }

    [Fact]
    public void Con_pocos_medicamentos_se_grafican_todos_y_sin_ninguno_las_listas_quedan_vacias()
    {
        var tres = DatosDeGrafica.DeExistencias(new ExistenciasCriticas([Critico(1, "A", 0, 5), Critico(2, "B", 3, 5), Critico(3, "C", 5, 5)]));
        Assert.Equal(3, tres.Etiquetas.Count);

        var ninguno = DatosDeGrafica.DeExistencias(new ExistenciasCriticas([]));
        Assert.Empty(ninguno.Etiquetas);
        Assert.All(ninguno.Series, s => Assert.Empty(s.Valores));
    }

    [Fact]
    public void El_json_usa_los_nombres_que_espera_dashboard_js_y_conserva_acentos_y_comillas()
    {
        var nombre = "Jarabe \"Tos\" niños <b>";
        var datos = DatosDeGrafica.DeExistencias(new ExistenciasCriticas([Critico(1, nombre, 4, 10)]));

        using var json = JsonDocument.Parse(datos.AJson());
        var raiz = json.RootElement;

        Assert.Equal(new[] { "etiquetas", "series", "apilada", "unidad" }, raiz.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(nombre, raiz.GetProperty("etiquetas")[0].GetString());
        Assert.False(raiz.GetProperty("apilada").GetBoolean());
        Assert.Equal("unidades", raiz.GetProperty("unidad").GetString());

        var primera = raiz.GetProperty("series")[0];
        Assert.Equal(new[] { "nombre", "color", "valores" }, primera.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("Disponibles", primera.GetProperty("nombre").GetString());
        Assert.Equal("principal", primera.GetProperty("color").GetString());
        Assert.Equal(4, primera.GetProperty("valores")[0].GetInt32());
    }

    // ---------- Texto del periodo y atajos ----------

    private static DashboardViewModel Modelo(PeriodoDeCitas periodo) => new()
    {
        Resumen = new ResumenDelDashboard(
            Hoy, new IndicadoresDeCitas(periodo, 0, 0, 0, 0), new OcupacionDeCamas(0, 0, 0, 0, 0), new ExistenciasCriticas([])),
    };

    [Theory]
    [InlineData("2026-11-01", "2026-11-30", "Del 01/11/2026 al 30/11/2026")]
    [InlineData("2026-11-11", "2026-11-11", "El 11/11/2026")]
    [InlineData("2026-11-01", null, "Desde el 01/11/2026")]
    [InlineData(null, "2026-11-30", "Hasta el 30/11/2026")]
    [InlineData(null, null, "Todas las citas, sin importar su fecha")]
    public void El_periodo_se_dice_con_palabras_y_fechas_dia_mes_anio(string? desde, string? hasta, string esperado)
    {
        var periodo = new PeriodoDeCitas(desde is null ? null : DateOnly.Parse(desde), hasta is null ? null : DateOnly.Parse(hasta));

        Assert.Equal(esperado, Modelo(periodo).DescripcionDelPeriodo);
    }

    [Fact]
    public void Los_atajos_se_calculan_con_el_hoy_del_resumen()
    {
        var modelo = Modelo(PeriodoDeCitas.Todo);

        Assert.Equal(new PeriodoDeCitas(Hoy, Hoy), modelo.AtajoHoy);
        Assert.Equal(new PeriodoDeCitas(new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 15)), modelo.AtajoSemana);
        Assert.Equal(new PeriodoDeCitas(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), modelo.AtajoMes);
    }
}
