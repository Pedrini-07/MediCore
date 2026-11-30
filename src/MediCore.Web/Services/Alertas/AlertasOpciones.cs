namespace MediCore.Web.Services.Alertas;

/// <summary>
/// Configuración del proceso que revisa el inventario y envía los avisos (sección "Alertas" de appsettings.json).
/// Cuántos días antes de caducar se avisa NO está aquí: es <c>Inventario:DiasAvisoCaducidad</c>, porque también lo usa la pantalla de Farmacia.
/// </summary>
public class AlertasOpciones
{
    public const string Seccion = "Alertas";

    public const int MinutosPorDefecto = 30;
    private const int MinutosMaximos = 24 * 60;

    /// <summary>Si es falso, el proceso en segundo plano no se inicia (la pantalla de alertas sigue funcionando).</summary>
    public bool Habilitado { get; set; } = true;

    /// <summary>Cada cuántos minutos revisa el inventario.</summary>
    public int IntervaloMinutos { get; set; } = MinutosPorDefecto;

    /// <summary>
    /// El intervalo que realmente se usa: un valor absurdo (0, negativo o de más de un día) no detiene ni satura el proceso, se cambia por el normal.
    /// Revisar seguido es barato porque los avisos no se repiten (un aviso por situación y por día).
    /// </summary>
    public int MinutosEfectivos => (IntervaloMinutos is >= 1 and <= MinutosMaximos) ? IntervaloMinutos : MinutosPorDefecto;
}
