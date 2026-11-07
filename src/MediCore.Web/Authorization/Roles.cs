namespace MediCore.Web.Authorization;

/// <summary>
/// Los seis roles del sistema (sección 4 del documento de análisis).
/// Se usan como constantes para evitar errores de escritura: [Authorize(Roles = Roles.Recepcion)].
/// Los nombres no llevan acentos a propósito, para que sean seguros en la base de datos y en las cookies.
/// </summary>
public static class Roles
{
    public const string Administrador = "Administrador";
    public const string Recepcion = "Recepcion";
    public const string Medico = "Medico";
    public const string Enfermeria = "Enfermeria";
    public const string Farmacia = "Farmacia";
    public const string Direccion = "Direccion";

    public static readonly IReadOnlyList<string> Todos =
    [
        Administrador,
        Recepcion,
        Medico,
        Enfermeria,
        Farmacia,
        Direccion,
    ];

    /// <summary>
    /// Nombre para mostrar en pantalla (con acentos). El nombre guardado en la base de datos no cambia;
    /// esto solo afecta a lo que ve la persona.
    /// </summary>
    public static string NombreVisible(string rol) => rol switch
    {
        Recepcion => "Recepción",
        Medico => "Médico",
        Enfermeria => "Enfermería",
        Direccion => "Dirección",
        _ => rol,
    };
}
