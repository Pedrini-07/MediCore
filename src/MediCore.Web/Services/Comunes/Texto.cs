namespace MediCore.Web.Services.Comunes;

public static class Texto
{
    /// <summary>
    /// Quita espacios al inicio y al final y reduce cualquier grupo de espacios (o tabulaciones) a uno solo.
    /// "  Medicina   General " → "Medicina General". Evita nombres "distintos" que solo difieren en espacios.
    /// </summary>
    public static string Normalizar(string? valor) =>
        string.Join(' ', (valor ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
