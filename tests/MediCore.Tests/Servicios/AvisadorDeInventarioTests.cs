using MediCore.Web.Services.Alertas;
using Microsoft.Extensions.Logging;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-50 (RF-27, RF-29): el aviso inmediato. Aquí se prueba el contrato de <see cref="AvisadorDeInventario"/> con un servicio de alertas de mentira
/// y sin base de datos: hace la revisión cuando se le pide y, pase lo que pase, no deja que un fallo llegue a quien lo llamó (la operación de
/// Farmacia ya se guardó). Que los avisos de verdad lleguen a la bandeja se prueba por HTTP en <c>FlujosDeAvisosInmediatosTests</c>.
/// </summary>
public class AvisadorDeInventarioTests
{
    /// <summary>Un servicio de alertas que cuenta las llamadas y hace lo que se le diga.</summary>
    private sealed class AlertasDePrueba(Func<Task<ResumenDeAvisos>> accion) : IAlertaInventarioService
    {
        public int Llamadas { get; private set; }

        public Task<AlertasDeInventario> ObtenerAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ResumenDeAvisos> GenerarAvisosAsync(CancellationToken cancellationToken = default)
        {
            Llamadas++;
            return accion();
        }
    }

    /// <summary>Guarda lo que el avisador escribe en la bitácora, para poder comprobarlo.</summary>
    private sealed class BitacoraDePrueba : ILogger<AvisadorDeInventario>
    {
        public List<(LogLevel Nivel, Exception? Error)> Entradas { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entradas.Add((logLevel, exception));
    }

    private static readonly ResumenDeAvisos ResumenCualquiera = new(Alertas: 1, Destinatarios: 2, Creados: 2, YaAvisados: 0);

    [Fact]
    public async Task Cada_vez_que_se_le_pide_hace_una_revision_del_inventario()
    {
        var alertas = new AlertasDePrueba(() => Task.FromResult(ResumenCualquiera));
        var bitacora = new BitacoraDePrueba();
        var avisador = new AvisadorDeInventario(alertas, bitacora);

        await avisador.RevisarAhoraAsync();
        Assert.Equal(1, alertas.Llamadas);

        await avisador.RevisarAhoraAsync();
        Assert.Equal(2, alertas.Llamadas);

        Assert.Empty(bitacora.Entradas);
    }

    [Fact]
    public async Task Un_fallo_al_calcular_no_llega_a_quien_lo_llamo_y_se_anota_en_la_bitacora()
    {
        var error = new InvalidOperationException("la base de datos no responde");
        var alertas = new AlertasDePrueba(() => throw error);
        var bitacora = new BitacoraDePrueba();
        var avisador = new AvisadorDeInventario(alertas, bitacora);

        var excepcion = await Record.ExceptionAsync(avisador.RevisarAhoraAsync);

        Assert.Null(excepcion);
        Assert.Equal(1, alertas.Llamadas);
        var entrada = Assert.Single(bitacora.Entradas);
        Assert.Equal(LogLevel.Error, entrada.Nivel);
        Assert.Same(error, entrada.Error);
    }

    [Fact]
    public async Task Un_fallo_que_ocurre_despues_de_esperar_tambien_se_atiende()
    {
        // Distinto del anterior: aquí el servicio devuelve una tarea que falla más tarde, no una excepción al instante.
        var alertas = new AlertasDePrueba(async () =>
        {
            await Task.Yield();
            throw new TimeoutException("la consulta tardó demasiado");
        });
        var bitacora = new BitacoraDePrueba();
        var avisador = new AvisadorDeInventario(alertas, bitacora);

        var excepcion = await Record.ExceptionAsync(avisador.RevisarAhoraAsync);

        Assert.Null(excepcion);
        var entrada = Assert.Single(bitacora.Entradas);
        Assert.Equal(LogLevel.Error, entrada.Nivel);
        Assert.IsType<TimeoutException>(entrada.Error);
    }

    [Fact]
    public async Task Despues_de_un_fallo_la_siguiente_peticion_vuelve_a_intentarlo()
    {
        var fallar = true;
        var alertas = new AlertasDePrueba(() => fallar ? throw new InvalidOperationException("falla una vez") : Task.FromResult(ResumenCualquiera));
        var bitacora = new BitacoraDePrueba();
        var avisador = new AvisadorDeInventario(alertas, bitacora);

        await avisador.RevisarAhoraAsync();
        fallar = false;
        await avisador.RevisarAhoraAsync();

        Assert.Equal(2, alertas.Llamadas);
        Assert.Single(bitacora.Entradas);
    }
}
