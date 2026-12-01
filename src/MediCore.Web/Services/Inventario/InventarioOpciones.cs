namespace MediCore.Web.Services.Inventario;

/// <summary>
/// Opciones del inventario que se pueden cambiar sin tocar el código, en appsettings.json (sección "Inventario").
/// El documento fija el aviso de caducidad en 30 días pero lo deja configurable (decisión T-38).
/// </summary>
public class InventarioOpciones
{
    public const string Seccion = "Inventario";

    public const int DiasAvisoPorDefecto = 30;
    private const int DiasAvisoMaximo = 365;

    /// <summary>Con cuántos días de anticipación se avisa que un lote está por caducar (RF-27).</summary>
    public int DiasAvisoCaducidad { get; set; } = DiasAvisoPorDefecto;

    /// <summary>El valor que realmente se usa: un número absurdo (cero, negativo o enorme) no deja el aviso roto, vuelve a un rango sensato.</summary>
    public int DiasAvisoEfectivos => (DiasAvisoCaducidad is >= 1 and <= DiasAvisoMaximo) ? DiasAvisoCaducidad : DiasAvisoPorDefecto;
}
