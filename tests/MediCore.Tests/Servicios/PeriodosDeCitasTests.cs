using MediCore.Web.Services.Dashboard;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-31 (T-45): los periodos del filtro del dashboard y la regla que decide cuál usar. Es lógica pura, sin base de datos ni servidor:
/// se prueba con cualquier "hoy". Lo más delicado son los bordes (cambio de mes y de año, año bisiesto, el último día que existe).
/// </summary>
public class PeriodosDeCitasTests
{
    [Fact]
    public void Hoy_es_un_periodo_de_un_solo_dia()
    {
        var hoy = new DateOnly(2026, 11, 11);

        Assert.Equal(new PeriodoDeCitas(hoy, hoy), PeriodosDeCitas.Hoy(hoy));
    }

    [Theory]
    [InlineData("2026-11-09", "2026-11-09", "2026-11-15")] // lunes: la semana empieza hoy
    [InlineData("2026-11-11", "2026-11-09", "2026-11-15")] // miércoles
    [InlineData("2026-11-15", "2026-11-09", "2026-11-15")] // domingo: pertenece a la semana que termina hoy, no a la siguiente
    [InlineData("2026-11-30", "2026-11-30", "2026-12-06")] // la semana cruza el cambio de mes
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")] // y el cambio de año
    public void Esta_semana_va_de_lunes_a_domingo(string hoy, string lunes, string domingo)
    {
        var periodo = PeriodosDeCitas.EstaSemana(DateOnly.Parse(hoy));

        Assert.Equal(new PeriodoDeCitas(DateOnly.Parse(lunes), DateOnly.Parse(domingo)), periodo);
        Assert.Equal(DayOfWeek.Monday, periodo.Desde!.Value.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, periodo.Hasta!.Value.DayOfWeek);
    }

    [Theory]
    [InlineData("2026-11-11", "2026-11-01", "2026-11-30")]
    [InlineData("2026-11-01", "2026-11-01", "2026-11-30")] // primer día del mes
    [InlineData("2026-11-30", "2026-11-01", "2026-11-30")] // último día del mes
    [InlineData("2026-12-31", "2026-12-01", "2026-12-31")] // diciembre: no se pasa al año siguiente
    [InlineData("2027-02-10", "2027-02-01", "2027-02-28")]
    [InlineData("2028-02-10", "2028-02-01", "2028-02-29")] // año bisiesto
    public void Este_mes_va_del_primer_al_ultimo_dia_del_mes(string hoy, string primero, string ultimo)
    {
        Assert.Equal(
            new PeriodoDeCitas(DateOnly.Parse(primero), DateOnly.Parse(ultimo)),
            PeriodosDeCitas.EsteMes(DateOnly.Parse(hoy)));
    }

    [Fact]
    public void Sin_filtro_en_la_direccion_se_muestra_el_mes_en_curso()
    {
        var hoy = new DateOnly(2026, 11, 11);

        Assert.Equal(PeriodosDeCitas.EsteMes(hoy), PeriodosDeCitas.Resolver(null, null, seEnvioElFiltro: false, hoy));
    }

    [Fact]
    public void Con_los_dos_campos_vacios_se_piden_todas_las_citas()
    {
        // "?desde=&hasta=" no es lo mismo que no traer nada: es la persona pidiendo "Todas".
        var periodo = PeriodosDeCitas.Resolver(null, null, seEnvioElFiltro: true, new DateOnly(2026, 11, 11));

        Assert.True(periodo.EsTodo);
        Assert.Equal(PeriodoDeCitas.Todo, periodo);
    }

    [Fact]
    public void Con_un_solo_campo_el_otro_lado_queda_sin_limite()
    {
        var hoy = new DateOnly(2026, 11, 11);
        var fecha = new DateOnly(2026, 10, 1);

        Assert.Equal(new PeriodoDeCitas(fecha, null), PeriodosDeCitas.Resolver(fecha, null, true, hoy));
        Assert.Equal(new PeriodoDeCitas(null, fecha), PeriodosDeCitas.Resolver(null, fecha, true, hoy));
        Assert.Equal(new PeriodoDeCitas(fecha, hoy), PeriodosDeCitas.Resolver(fecha, hoy, true, hoy));
    }

    [Fact]
    public void Un_periodo_es_valido_salvo_que_este_al_reves()
    {
        var uno = new DateOnly(2026, 11, 1);
        var diez = new DateOnly(2026, 11, 10);

        Assert.True(new PeriodoDeCitas(uno, diez).EsValido);
        Assert.True(new PeriodoDeCitas(uno, uno).EsValido);
        Assert.True(new PeriodoDeCitas(uno, null).EsValido);
        Assert.True(new PeriodoDeCitas(null, diez).EsValido);
        Assert.True(PeriodoDeCitas.Todo.EsValido);
        Assert.False(new PeriodoDeCitas(diez, uno).EsValido);
    }

    [Fact]
    public void Los_limites_son_dias_completos_y_el_superior_es_exclusivo()
    {
        var periodo = new PeriodoDeCitas(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        // Cuenta desde la medianoche del día 1 y hasta ANTES de la medianoche del día 1 de diciembre: una cita a las 23:59:59 del 30 entra.
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0), periodo.PrimerInstante);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0), periodo.LimiteExclusivo);
    }

    [Fact]
    public void Un_lado_abierto_no_tiene_limite_y_el_ultimo_dia_posible_no_desborda()
    {
        Assert.Null(PeriodoDeCitas.Todo.PrimerInstante);
        Assert.Null(PeriodoDeCitas.Todo.LimiteExclusivo);
        Assert.Null(new PeriodoDeCitas(new DateOnly(2026, 11, 1), null).LimiteExclusivo);
        Assert.Null(new PeriodoDeCitas(null, new DateOnly(2026, 11, 1)).PrimerInstante);

        // Sumar un día a DateOnly.MaxValue lanzaría una excepción: se trata como "sin límite superior".
        var alFinalDelTiempo = new PeriodoDeCitas(new DateOnly(2026, 11, 1), DateOnly.MaxValue);
        Assert.Null(alFinalDelTiempo.LimiteExclusivo);
        Assert.Equal(DateTime.MinValue, new PeriodoDeCitas(DateOnly.MinValue, null).PrimerInstante);
    }
}
