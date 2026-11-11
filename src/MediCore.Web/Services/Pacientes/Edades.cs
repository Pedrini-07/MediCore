namespace MediCore.Web.Services.Pacientes;

public static class Edades
{
    /// <summary>
    /// Años cumplidos a la fecha <paramref name="hoy"/>. Quien nació un 29 de febrero cumple el 28 de febrero en los años que no son bisiestos.
    /// La fecha de "hoy" se recibe como parámetro (en vez de leer el reloj aquí) para poder probar cualquier caso.
    /// </summary>
    public static int Calcular(DateOnly nacimiento, DateOnly hoy)
    {
        var anios = hoy.Year - nacimiento.Year;

        // Si todavía no llega el cumpleaños de este año, falta cumplir uno.
        if (hoy < nacimiento.AddYears(anios))
        {
            anios--;
        }

        return Math.Max(0, anios);
    }
}
