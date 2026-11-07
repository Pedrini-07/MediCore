namespace MediCore.Web.Services.Comunes;

/// <summary>
/// Resultado de una operación de negocio. Cuando una regla no se cumple (correo repetido, nombre vacío...)
/// el servicio no lanza una excepción: devuelve <see cref="Falla"/> con un mensaje que se puede mostrar tal cual.
/// Las excepciones quedan reservadas para errores inesperados (base de datos caída, fallos de programación).
/// </summary>
public sealed record Resultado(bool Exito, string? Error = null)
{
    public static Resultado Ok() => new(true);

    public static Resultado Falla(string error) => new(false, error);
}
