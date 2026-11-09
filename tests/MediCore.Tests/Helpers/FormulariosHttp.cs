using System.Text.RegularExpressions;

namespace MediCore.Tests.Helpers;

/// <summary>
/// Envía formularios como lo haría un navegador. Los formularios de MediCore llevan un token antifalsificación
/// (protege contra CSRF): primero se pide la página, se toma el token de ahí y después se envía el formulario.
/// El cliente debe conservar las cookies (es lo normal en los clientes de la fábrica).
/// </summary>
public static partial class FormulariosHttp
{
    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex PatronDelToken();

    public static async Task<string> ObtenerTokenAsync(HttpClient cliente, string rutaPagina)
    {
        var html = await cliente.GetStringAsync(rutaPagina);

        var coincidencia = PatronDelToken().Match(html);
        if (!coincidencia.Success)
        {
            throw new InvalidOperationException($"No se encontró el token antifalsificación en la página {rutaPagina}.");
        }

        return coincidencia.Groups[1].Value;
    }

    /// <summary>
    /// Pide <paramref name="rutaPagina"/> para obtener el token y envía los campos por POST a <paramref name="rutaEnvio"/>.
    /// Acepta cualquier lista de pares (un <c>Dictionary</c> sirve) y permite repetir un nombre de campo,
    /// que es lo que hace un navegador con varias casillas marcadas.
    /// </summary>
    public static async Task<HttpResponseMessage> EnviarAsync(
        HttpClient cliente, string rutaPagina, string rutaEnvio, IEnumerable<KeyValuePair<string, string>> campos)
    {
        var token = await ObtenerTokenAsync(cliente, rutaPagina);

        var contenido = campos.Append(new KeyValuePair<string, string>("__RequestVerificationToken", token));

        return await cliente.PostAsync(rutaEnvio, new FormUrlEncodedContent(contenido));
    }
}
