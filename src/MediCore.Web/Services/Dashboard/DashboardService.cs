using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Hospitalizaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Dashboard;

/// <summary>
/// Calcula los indicadores del dashboard con consultas reales (riesgo R4, objetivo OE7). Solo las citas se cuentan aquí; las camas y las
/// existencias críticas se piden a los servicios que ya las calculan para sus propias pantallas, de modo que hay UNA sola definición de
/// "cama ocupada" y de "existencia crítica" en todo el sistema.
/// </summary>
public class DashboardService(
    AppDbContext db, IHospitalizacionService hospitalizaciones, IAlertaInventarioService alertas, TimeProvider reloj) : IDashboardService
{
    public async Task<ResumenDelDashboard> ObtenerAsync(PeriodoDeCitas periodo, CancellationToken cancellationToken = default)
    {
        if (!periodo.EsValido)
        {
            throw new ArgumentException("El periodo está al revés: la fecha inicial es posterior a la final.", nameof(periodo));
        }

        // Una consulta tras otra sobre el mismo contexto (un DbContext no admite dos consultas a la vez).
        var citas = await ContarCitasAsync(periodo, cancellationToken);
        var camas = await hospitalizaciones.ObtenerOcupacionAsync(cancellationToken);
        var criticas = (await alertas.ObtenerAsync(cancellationToken)).Stock;

        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);
        return new ResumenDelDashboard(hoy, citas, camas, new ExistenciasCriticas(criticas));
    }

    private async Task<IndicadoresDeCitas> ContarCitasAsync(PeriodoDeCitas periodo, CancellationToken cancellationToken)
    {
        var consulta = db.Citas.AsNoTracking();

        if (periodo.PrimerInstante is { } primero)
        {
            consulta = consulta.Where(c => c.Inicio >= primero);
        }

        if (periodo.LimiteExclusivo is { } limite)
        {
            consulta = consulta.Where(c => c.Inicio < limite);
        }

        // Una sola consulta agrupada: la base de datos devuelve a lo más tres renglones (uno por estado).
        var porEstado = await consulta
            .GroupBy(c => c.Estado)
            .Select(g => new { Estado = g.Key, Total = g.Count() })
            .ToListAsync(cancellationToken);

        int Cuantas(EstadoCita estado) => porEstado.Where(g => g.Estado == estado).Sum(g => g.Total);

        // Citas Programadas cuya hora de inicio ya pasó y nadie atendió (T-45). Siguen dentro de "Programadas".
        var ahora = reloj.GetLocalNow().DateTime;
        var vencidas = await consulta.CountAsync(c => c.Estado == EstadoCita.Programada && c.Inicio < ahora, cancellationToken);

        return new IndicadoresDeCitas(
            periodo, Cuantas(EstadoCita.Programada), Cuantas(EstadoCita.Atendida), Cuantas(EstadoCita.Cancelada), vencidas);
    }
}
