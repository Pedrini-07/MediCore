namespace MediCore.Web.Seguridad;

/// <summary>
/// Cabeceras de seguridad HTTP que se agregan a TODA respuesta (páginas, archivos estáticos, redirecciones y errores).
/// Le piden al navegador que sea más estricto; no cambian nada de lo que hace la aplicación.
/// </summary>
public static class CabecerasDeSeguridad
{
    /// <summary>
    /// Qué se pide y por qué:
    /// <list type="bullet">
    /// <item><c>X-Content-Type-Options: nosniff</c>: el navegador no "adivina" el tipo de un archivo; usa el que declara el servidor.</item>
    /// <item><c>X-Frame-Options: DENY</c>: ninguna otra página puede mostrar MediCore dentro de un marco (evita el clickjacking).
    /// MediCore no usa marcos.</item>
    /// <item><c>Referrer-Policy: no-referrer</c>: al seguir un enlace no se envía de qué dirección venías.</item>
    /// <item><c>Permissions-Policy</c>: cámara, micrófono, ubicación, pagos y USB quedan apagados; MediCore no los usa.</item>
    /// </list>
    /// Falta a propósito una política de contenido (CSP): hoy las confirmaciones de baja están escritas dentro del HTML
    /// (<c>onsubmit="return confirm(...)"</c>) y una CSP estricta las bloquearía sin avisar. Ver T-47 en docs/decisiones.md.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Valores = new Dictionary<string, string>
    {
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Referrer-Policy"] = "no-referrer",
        ["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()",
    };

    /// <summary>
    /// Agrega las cabeceras cuando la respuesta está por empezar (no antes): así también quedan en las páginas de error,
    /// porque el manejador de excepciones limpia las cabeceras que ya estuvieran puestas.
    /// Debe ir al principio de la cadena de middleware.
    /// </summary>
    public static IApplicationBuilder UseCabecerasDeSeguridad(this IApplicationBuilder aplicacion) =>
        aplicacion.Use((contexto, siguiente) =>
        {
            contexto.Response.OnStarting(() =>
            {
                foreach (var (nombre, valor) in Valores)
                {
                    contexto.Response.Headers[nombre] = valor;
                }

                return Task.CompletedTask;
            });

            return siguiente(contexto);
        });
}
