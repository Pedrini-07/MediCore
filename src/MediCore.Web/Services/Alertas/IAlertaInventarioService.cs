namespace MediCore.Web.Services.Alertas;

public interface IAlertaInventarioService
{
    /// <summary>
    /// Calcula las alertas de inventario de hoy (CU-10): medicamentos activos con stock bajo o sin existencias, y lotes vigentes por caducar.
    /// No guarda nada: es la misma lectura que usa la pantalla y el proceso que envía los avisos, así que nunca se contradicen.
    /// </summary>
    Task<AlertasDeInventario> ObtenerAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Envía a la bandeja de cada usuario activo con rol Farmacia o Administrador un aviso por cada alerta de hoy (RF-27, RF-29, RN-06).
    /// Máximo un aviso por situación, por persona y por día, aunque ya lo haya leído (T-42). Es seguro llamarla cuantas veces se quiera
    /// (el proceso en segundo plano lo hace cada pocos minutos): lo que ya se avisó hoy no se repite.
    /// </summary>
    Task<ResumenDeAvisos> GenerarAvisosAsync(CancellationToken cancellationToken = default);
}
