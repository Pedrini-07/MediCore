namespace MediCore.Web.Services.Dashboard;

public interface IDashboardService
{
    /// <summary>
    /// Arma los indicadores del dashboard (RF-31, RF-32, CU-11). Las citas se cuentan en el <paramref name="periodo"/>; las camas y las
    /// existencias críticas son las de hoy. No cambia nada en la base de datos.
    /// </summary>
    /// <exception cref="ArgumentException">Si el periodo está al revés (Desde después de Hasta); quien llama debe validarlo antes.</exception>
    Task<ResumenDelDashboard> ObtenerAsync(PeriodoDeCitas periodo, CancellationToken cancellationToken = default);
}
