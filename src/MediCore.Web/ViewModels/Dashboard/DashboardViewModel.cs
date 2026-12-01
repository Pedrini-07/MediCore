using System.Globalization;
using MediCore.Web.Services.Dashboard;

namespace MediCore.Web.ViewModels.Dashboard;

public class DashboardViewModel
{
    public required ResumenDelDashboard Resumen { get; init; }

    /// <summary>Por qué se ignoró el periodo pedido (fechas inválidas o al revés); nulo si todo estuvo bien.</summary>
    public string? AvisoDePeriodo { get; init; }

    /// <summary>Solo quien puede abrir la pantalla de Alertas ve el enlace hacia ella (la Dirección no).</summary>
    public bool PuedeVerAlertas { get; init; }

    public PeriodoDeCitas Periodo => Resumen.Citas.Periodo;

    public DatosDeGrafica GraficaDeCitas => DatosDeGrafica.DeCitas(Resumen.Citas);

    public DatosDeGrafica GraficaDeCamas => DatosDeGrafica.DeCamas(Resumen.Camas);

    public DatosDeGrafica GraficaDeExistencias => DatosDeGrafica.DeExistencias(Resumen.Existencias);

    /// <summary>El periodo dicho con palabras, para mostrarlo bajo el título de las citas.</summary>
    public string DescripcionDelPeriodo => Periodo switch
    {
        { EsTodo: true } => "Todas las citas, sin importar su fecha",
        { Desde: { } desde, Hasta: { } hasta } when desde == hasta => $"El {Texto(desde)}",
        { Desde: { } desde, Hasta: { } hasta } => $"Del {Texto(desde)} al {Texto(hasta)}",
        { Desde: { } desde } => $"Desde el {Texto(desde)}",
        { Hasta: { } hasta } => $"Hasta el {Texto(hasta)}",
        _ => string.Empty,
    };

    private static string Texto(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    // Atajos del filtro: se calculan con el "hoy" del resumen, el mismo con el que se contaron las citas.
    public PeriodoDeCitas AtajoHoy => PeriodosDeCitas.Hoy(Resumen.Hoy);

    public PeriodoDeCitas AtajoSemana => PeriodosDeCitas.EstaSemana(Resumen.Hoy);

    public PeriodoDeCitas AtajoMes => PeriodosDeCitas.EsteMes(Resumen.Hoy);
}
