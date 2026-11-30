using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Inventario;

namespace MediCore.Web.Services.Dashboard;

/// <summary>
/// El periodo que se mira en las citas. Cada límite es un día completo e inclusivo (del primer minuto de "Desde" al último de "Hasta").
/// Un límite nulo significa "sin límite"; con los dos nulos se cuentan todas las citas.
/// </summary>
public record PeriodoDeCitas(DateOnly? Desde, DateOnly? Hasta)
{
    public static PeriodoDeCitas Todo { get; } = new(null, null);

    public bool EsTodo => Desde is null && Hasta is null;

    /// <summary>Un periodo al revés (Desde después de Hasta) no tiene sentido y el servicio no lo acepta.</summary>
    public bool EsValido => Desde is null || Hasta is null || Desde <= Hasta;

    /// <summary>Primer instante que cuenta (inclusivo); nulo si no hay límite inferior.</summary>
    public DateTime? PrimerInstante => Desde?.ToDateTime(TimeOnly.MinValue);

    /// <summary>
    /// Primer instante que YA NO cuenta (exclusivo): la medianoche del día siguiente a "Hasta". Comparar contra este límite y no contra
    /// las 23:59 evita perder una cita que empiece a las 23:59:30. Nulo si no hay límite superior (o si "Hasta" es el último día posible,
    /// donde sumar un día desbordaría).
    /// </summary>
    public DateTime? LimiteExclusivo =>
        Hasta is { } hasta && hasta < DateOnly.MaxValue ? hasta.AddDays(1).ToDateTime(TimeOnly.MinValue) : null;
}

/// <summary>
/// Citas del periodo según su estado (RF-31). Una cita cuenta en el periodo por el día en que EMPIEZA.
/// <see cref="ProgramadasVencidas"/> no es un estado nuevo: son citas Programadas cuya hora ya pasó sin que se atendieran, y ya están
/// incluidas en <see cref="Programadas"/> (T-45).
/// </summary>
public record IndicadoresDeCitas(PeriodoDeCitas Periodo, int Programadas, int Atendidas, int Canceladas, int ProgramadasVencidas)
{
    public int Total => Programadas + Atendidas + Canceladas;
}

/// <summary>
/// Medicamentos activos con existencias bajas o agotadas (RF-32). Es la misma definición de las alertas de stock (T-44), así que el
/// dashboard y la pantalla de Alertas nunca discrepan. Vienen ordenados del más grave al menos grave.
/// </summary>
public record ExistenciasCriticas(IReadOnlyList<AlertaDeStock> Medicamentos)
{
    public int Total => Medicamentos.Count;

    public int SinExistencias => Medicamentos.Count(m => m.Nivel == NivelDeStock.SinExistencias);

    public int StockBajo => Medicamentos.Count(m => m.Nivel == NivelDeStock.Bajo);
}

/// <summary>
/// Todo lo que muestra el dashboard (CU-11). Las citas dependen del periodo elegido; las camas y las existencias críticas son la
/// situación de HOY (<see cref="Hoy"/>), porque una ocupación o un stock "de un periodo" no tiene sentido sin guardar historial.
/// </summary>
public record ResumenDelDashboard(DateOnly Hoy, IndicadoresDeCitas Citas, OcupacionDeCamas Camas, ExistenciasCriticas Existencias);
