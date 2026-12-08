namespace MediCore.Web.Services.Alertas;

/// <summary>
/// Aviso inmediato (T-50). Hasta T-49 los avisos de inventario solo los creaba el proceso en segundo plano al arrancar y cada 30 minutos
/// (<see cref="AvisosDeInventarioWorker"/>): quien surtía un medicamento hasta el mínimo no veía su aviso hasta la siguiente vuelta del reloj
/// (o hasta reiniciar la aplicación). Esta clase hace la misma revisión (<see cref="IAlertaInventarioService.GenerarAvisosAsync"/>) en el
/// momento en que cambia el inventario. El reloj se queda para lo que ocurre sin que nadie toque nada, como un lote que se acerca a su fecha.
/// </summary>
public class AvisadorDeInventario(IAlertaInventarioService alertas, ILogger<AvisadorDeInventario> bitacora) : IAvisadorDeInventario
{
    public async Task RevisarAhoraAsync()
    {
        try
        {
            await alertas.GenerarAvisosAsync();
        }
        catch (Exception excepcion)
        {
            bitacora.LogError(excepcion, "No se pudieron generar los avisos de inventario al momento. La revisión periódica los generará.");
        }
    }
}
