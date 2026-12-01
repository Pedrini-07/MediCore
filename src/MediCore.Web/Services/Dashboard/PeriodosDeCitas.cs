namespace MediCore.Web.Services.Dashboard;

/// <summary>
/// Los periodos que se arman sin teclear fechas (Hoy, Esta semana, Este mes) y la regla para decidir cuál usar cuando llega la
/// petición. Es lógica pura, sin base de datos: por eso se prueba fácil, con cualquier "hoy".
/// </summary>
public static class PeriodosDeCitas
{
    public static PeriodoDeCitas Hoy(DateOnly hoy) => new(hoy, hoy);

    /// <summary>De lunes a domingo, la semana que contiene a <paramref name="hoy"/>.</summary>
    public static PeriodoDeCitas EstaSemana(DateOnly hoy)
    {
        var diasDesdeElLunes = ((int)hoy.DayOfWeek + 6) % 7;
        var lunes = hoy.AddDays(-diasDesdeElLunes);
        return new PeriodoDeCitas(lunes, lunes.AddDays(6));
    }

    /// <summary>Del día 1 al último día del mes de <paramref name="hoy"/>.</summary>
    public static PeriodoDeCitas EsteMes(DateOnly hoy)
    {
        var primero = new DateOnly(hoy.Year, hoy.Month, 1);
        return new PeriodoDeCitas(primero, primero.AddMonths(1).AddDays(-1));
    }

    /// <summary>
    /// Decide el periodo según lo que llegó en la dirección de la página.
    /// Sin parámetros (primera visita) es el mes en curso. Si el formulario viajó con los dos campos vacíos, la persona pidió "Todo".
    /// </summary>
    /// <param name="desde">Fecha "Desde" recibida, si hubo.</param>
    /// <param name="hasta">Fecha "Hasta" recibida, si hubo.</param>
    /// <param name="seEnvioElFiltro">Verdadero si la dirección trae "desde" o "hasta", aunque estén vacíos.</param>
    /// <param name="hoy">El día de hoy en la hora local del hospital.</param>
    public static PeriodoDeCitas Resolver(DateOnly? desde, DateOnly? hasta, bool seEnvioElFiltro, DateOnly hoy) =>
        seEnvioElFiltro ? new PeriodoDeCitas(desde, hasta) : EsteMes(hoy);
}
