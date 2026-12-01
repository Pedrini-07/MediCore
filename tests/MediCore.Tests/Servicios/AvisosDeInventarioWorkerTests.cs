using MediCore.Tests.Helpers;
using MediCore.Web.Services.Alertas;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-14 (RF-27, RF-29): el proceso en segundo plano que revisa el inventario. No se espera a ningún reloj: se llama directamente a una revisión
/// (<see cref="AvisosDeInventarioWorker.EjecutarUnaVezAsync"/>) con un servicio de alertas de mentira, y una sola prueba arranca el proceso completo
/// para ver que revisa al empezar y se detiene sin problema.
/// </summary>
public class AvisosDeInventarioWorkerTests
{
    /// <summary>Un servicio de alertas que cuenta cuántas veces lo llaman y hace lo que se le diga.</summary>
    private sealed class ServicioFalso(Func<CancellationToken, Task<ResumenDeAvisos>> accion) : IAlertaInventarioService
    {
        private int _llamadas;
        private readonly TaskCompletionSource _primeraLlamada = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Llamadas => Volatile.Read(ref _llamadas);

        public Task PrimeraLlamada => _primeraLlamada.Task;

        public Task<AlertasDeInventario> ObtenerAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ResumenDeAvisos> GenerarAvisosAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _llamadas);
            _primeraLlamada.TrySetResult();
            return accion(cancellationToken);
        }
    }

    /// <summary>Guarda lo que el proceso escribe en la bitácora, para poder comprobarlo.</summary>
    private sealed class BitacoraDePrueba : ILogger<AvisosDeInventarioWorker>
    {
        private readonly object _candado = new();
        private readonly List<(LogLevel Nivel, string Mensaje, Exception? Error)> _entradas = [];

        public List<(LogLevel Nivel, string Mensaje, Exception? Error)> Entradas
        {
            get
            {
                lock (_candado)
                {
                    return [.. _entradas];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_candado)
            {
                _entradas.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }

    private static AvisosDeInventarioWorker CrearProceso(IAlertaInventarioService servicio, BitacoraDePrueba bitacora, int minutos = 30)
    {
        // El proceso pide el servicio a un "alcance" nuevo en cada revisión, igual que en la aplicación real.
        var servicios = new ServiceCollection().AddScoped<IAlertaInventarioService>(_ => servicio).BuildServiceProvider();

        return new AvisosDeInventarioWorker(
            servicios.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            Options.Create(new AlertasOpciones { IntervaloMinutos = minutos }),
            bitacora);
    }

    [Fact]
    public async Task Una_revision_llama_una_vez_al_servicio_y_deja_constancia_de_los_avisos_nuevos()
    {
        var servicio = new ServicioFalso(_ => Task.FromResult(new ResumenDeAvisos(Alertas: 2, Destinatarios: 3, Creados: 6, YaAvisados: 0)));
        var bitacora = new BitacoraDePrueba();

        await CrearProceso(servicio, bitacora).EjecutarUnaVezAsync(CancellationToken.None);

        Assert.Equal(1, servicio.Llamadas);
        var entrada = Assert.Single(bitacora.Entradas);
        Assert.Equal(LogLevel.Information, entrada.Nivel);
        Assert.Contains("6 avisos nuevos", entrada.Mensaje);
    }

    [Fact]
    public async Task Si_no_hay_avisos_nuevos_no_hace_ruido_en_la_bitacora()
    {
        var servicio = new ServicioFalso(_ => Task.FromResult(new ResumenDeAvisos(Alertas: 2, Destinatarios: 3, Creados: 0, YaAvisados: 6)));
        var bitacora = new BitacoraDePrueba();

        await CrearProceso(servicio, bitacora).EjecutarUnaVezAsync(CancellationToken.None);

        Assert.Equal(1, servicio.Llamadas);
        Assert.DoesNotContain(bitacora.Entradas, e => e.Nivel >= LogLevel.Information);
    }

    [Fact]
    public async Task Un_error_del_servicio_se_registra_y_no_tumba_la_aplicacion()
    {
        // En .NET, una excepción sin atender dentro de un servicio en segundo plano detiene toda la aplicación: aquí NO debe salir.
        var falla = new InvalidOperationException("La base de datos no responde.");
        var servicio = new ServicioFalso(_ => throw falla);
        var bitacora = new BitacoraDePrueba();

        await CrearProceso(servicio, bitacora).EjecutarUnaVezAsync(CancellationToken.None);

        var entrada = Assert.Single(bitacora.Entradas);
        Assert.Equal(LogLevel.Error, entrada.Nivel);
        Assert.Same(falla, entrada.Error);
    }

    [Fact]
    public async Task Si_la_aplicacion_se_apaga_a_media_revision_la_cancelacion_sale_y_no_se_registra_como_error()
    {
        using var cancelacion = new CancellationTokenSource();
        var servicio = new ServicioFalso(ct =>
        {
            cancelacion.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new ResumenDeAvisos(0, 0, 0, 0));
        });
        var bitacora = new BitacoraDePrueba();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CrearProceso(servicio, bitacora).EjecutarUnaVezAsync(cancelacion.Token));

        Assert.DoesNotContain(bitacora.Entradas, e => e.Nivel == LogLevel.Error);
    }

    [Fact]
    public async Task Al_iniciar_revisa_de_inmediato_y_al_detenerse_termina_sin_problema()
    {
        var servicio = new ServicioFalso(_ => Task.FromResult(new ResumenDeAvisos(0, 0, 0, 0)));
        var bitacora = new BitacoraDePrueba();
        using var proceso = CrearProceso(servicio, bitacora, minutos: 30);

        await proceso.StartAsync(CancellationToken.None);
        await servicio.PrimeraLlamada.WaitAsync(TimeSpan.FromSeconds(10));
        await proceso.StopAsync(CancellationToken.None);

        // Con un intervalo de 30 minutos, solo hubo la revisión del arranque.
        Assert.Equal(1, servicio.Llamadas);
        Assert.DoesNotContain(bitacora.Entradas, e => e.Nivel == LogLevel.Error);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(1, 1)]
    [InlineData(1440, 1440)]
    [InlineData(0, 30)]
    [InlineData(-5, 30)]
    [InlineData(1441, 30)]
    [InlineData(99999, 30)]
    public void El_intervalo_absurdo_se_cambia_por_el_normal(int configurado, int esperado)
    {
        Assert.Equal(esperado, new AlertasOpciones { IntervaloMinutos = configurado }.MinutosEfectivos);
    }

    [Fact]
    public void Por_defecto_el_proceso_esta_habilitado_y_revisa_cada_30_minutos()
    {
        var opciones = new AlertasOpciones();

        Assert.True(opciones.Habilitado);
        Assert.Equal(30, opciones.MinutosEfectivos);
    }

    [Fact]
    public async Task En_el_entorno_de_pruebas_el_proceso_no_se_inicia_pero_el_servicio_de_alertas_si_esta_registrado()
    {
        await using var fabrica = new MediCoreFactory();

        Assert.DoesNotContain(fabrica.Services.GetServices<IHostedService>(), s => s is AvisosDeInventarioWorker);

        using var alcance = fabrica.Services.CreateScope();
        Assert.IsType<AlertaInventarioService>(alcance.ServiceProvider.GetRequiredService<IAlertaInventarioService>());
    }
}
