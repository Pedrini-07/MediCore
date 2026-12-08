namespace MediCore.Web.Services.Alertas;

public interface IAvisadorDeInventario
{
    /// <summary>
    /// Revisa el inventario AHORA y deja en la bandeja los avisos que correspondan (RF-27: «alertar cuando el stock llegue al mínimo»).
    /// Se llama justo después de una operación que cambia el stock o la caducidad (registrar un lote, registrar un movimiento, cambiar el
    /// stock mínimo), para que la persona vea el aviso en cuanto cambia de pantalla y no tenga que esperar a la siguiente revisión del reloj.
    /// Es seguro llamarla cuantas veces se quiera: lo que ya se avisó hoy no se repite (RN-06).
    /// <para>
    /// Nunca lanza una excepción. La operación que la llama ya se guardó, y un fallo al avisar no debe convertir ese éxito en un error en
    /// pantalla; se anota en la bitácora y la revisión periódica lo completa.
    /// </para>
    /// </summary>
    Task RevisarAhoraAsync();
}
