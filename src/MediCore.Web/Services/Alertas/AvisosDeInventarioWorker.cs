using Microsoft.Extensions.Options;

namespace MediCore.Web.Services.Alertas;

/// <summary>
/// Proceso en segundo plano (T-14) que revisa el inventario al arrancar y después cada <see cref="AlertasOpciones.IntervaloMinutos"/>
/// minutos, y deja los avisos en la bandeja de Farmacia y Administración (RF-27, RF-29). No hace falta que nadie abra ninguna pantalla.
/// No se registra en el entorno "Testing" ni si <c>Alertas:Habilitado</c> es falso (ver Program.cs): las pruebas llaman a
/// <see cref="EjecutarUnaVezAsync"/> directamente, sin esperar a ningún reloj.
/// </summary>
public class AvisosDeInventarioWorker(
    IServiceScopeFactory alcances,
    TimeProvider reloj,
    IOptions<AlertasOpciones> opciones,
    ILogger<AvisosDeInventarioWorker> bitacora) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var temporizador = new PeriodicTimer(TimeSpan.FromMinutes(opciones.Value.MinutosEfectivos), reloj);

        try
        {
            // Primero revisa y después espera: así los avisos del día aparecen apenas arranca la aplicación.
            do
            {
                await EjecutarUnaVezAsync(stoppingToken);
            }
            while (await temporizador.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Se está apagando la aplicación: salir sin ruido es lo correcto.
        }
    }

    /// <summary>
    /// Una revisión. Nunca lanza una excepción (salvo la cancelación al apagar): en .NET, un error sin atender dentro de un servicio en
    /// segundo plano detiene TODA la aplicación, y una base de datos que tarda en responder no debe tumbar el sitio. Se registra y se
    /// reintenta en la siguiente vuelta.
    /// </summary>
    public async Task EjecutarUnaVezAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Cada revisión usa su propio "alcance" (y su propio DbContext), como una petición web: el DbContext no es seguro para compartirlo
            // entre vueltas ni se debe dejar vivo durante horas.
            await using var alcance = alcances.CreateAsyncScope();
            var servicio = alcance.ServiceProvider.GetRequiredService<IAlertaInventarioService>();

            var resumen = await servicio.GenerarAvisosAsync(cancellationToken);

            if (resumen.Creados > 0)
            {
                bitacora.LogInformation(
                    "Alertas de inventario: {Alertas} alertas, {Creados} avisos nuevos para {Destinatarios} usuarios ({YaAvisados} ya enviados hoy).",
                    resumen.Alertas, resumen.Creados, resumen.Destinatarios, resumen.YaAvisados);
            }
            else
            {
                bitacora.LogDebug(
                    "Alertas de inventario: {Alertas} alertas, sin avisos nuevos ({YaAvisados} ya enviados hoy).",
                    resumen.Alertas, resumen.YaAvisados);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception excepcion)
        {
            bitacora.LogError(excepcion, "No se pudo revisar el inventario para generar alertas. Se reintentará en la siguiente revisión.");
        }
    }
}
