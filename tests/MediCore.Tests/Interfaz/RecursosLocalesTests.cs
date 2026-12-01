using System.Net;
using System.Text.RegularExpressions;
using MediCore.Tests.Helpers;

namespace MediCore.Tests.Interfaz;

/// <summary>
/// RNF-10: la demo debe funcionar sin internet. Por eso Bootstrap, los iconos y la tipografía viven en wwwroot/lib
/// y ninguna página ni hoja de estilos puede apuntar a una dirección externa (un CDN, Google Fonts, etc.).
///
/// Estas pruebas no abren un navegador: leen el HTML de la pantalla de login y los CSS, y comprueban que cada
/// archivo al que apuntan existe en wwwroot. Si alguien agrega un &lt;link&gt; a un CDN o borra una fuente, fallan.
/// Tampoco necesitan base de datos.
/// </summary>
public partial class RecursosLocalesTests(MediCoreFactory fabrica) : IClassFixture<MediCoreFactory>
{
    [GeneratedRegex(@"(?:href|src)=""([^""]+)""")]
    private static partial Regex PatronDeReferenciasHtml();

    [GeneratedRegex(@"url\(\s*['""]?([^)'""]+)['""]?\s*\)")]
    private static partial Regex PatronDeUrlsCss();

    /// <summary>Sube desde la carpeta de las pruebas hasta encontrar src/MediCore.Web/wwwroot.</summary>
    internal static string BuscarWwwroot()
    {
        var carpeta = new DirectoryInfo(AppContext.BaseDirectory);
        while (carpeta is not null)
        {
            var candidata = Path.Combine(carpeta.FullName, "src", "MediCore.Web", "wwwroot");
            if (Directory.Exists(candidata))
            {
                return candidata;
            }
            carpeta = carpeta.Parent;
        }

        throw new DirectoryNotFoundException(
            "No se encontró src/MediCore.Web/wwwroot subiendo desde " + AppContext.BaseDirectory);
    }

    /// <summary>Quita lo que viene después de "?" o "#" (por ejemplo la versión que agrega asp-append-version).</summary>
    private static string SinConsulta(string direccion)
    {
        var corte = direccion.IndexOfAny(new[] { '?', '#' });
        return corte < 0 ? direccion : direccion[..corte];
    }

    private static bool EsExterna(string direccion) =>
        direccion.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || direccion.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || direccion.StartsWith("//", StringComparison.Ordinal);

    [Fact]
    public async Task La_pantalla_de_login_solo_apunta_a_archivos_locales_que_existen()
    {
        var wwwroot = BuscarWwwroot();
        var respuesta = await fabrica.CreateClient().GetAsync("/Account/Login");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();

        var referencias = PatronDeReferenciasHtml().Matches(html)
            .Select(m => m.Groups[1].Value)
            .Where(r => !r.StartsWith('#'))
            .ToList();

        // Las hojas de estilo que la pantalla debe cargar (si no aparecen, el diseño se rompe sin avisar).
        Assert.Contains(referencias, r => SinConsulta(r) == "/lib/bootstrap/css/bootstrap.min.css");
        Assert.Contains(referencias, r => SinConsulta(r) == "/lib/bootstrap-icons/bootstrap-icons.min.css");
        Assert.Contains(referencias, r => SinConsulta(r) == "/css/site.css");

        Assert.DoesNotContain(referencias, r => EsExterna(r));

        foreach (var referencia in referencias.Where(r => r.StartsWith('/')))
        {
            var ruta = Path.Combine(wwwroot, SinConsulta(referencia).TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(ruta), $"La pantalla de login apunta a {referencia}, pero ese archivo no existe en wwwroot.");
        }
    }

    [Theory]
    [InlineData("css/site.css")]
    [InlineData("lib/bootstrap-icons/bootstrap-icons.min.css")]
    [InlineData("lib/bootstrap/css/bootstrap.min.css")]
    public void Las_hojas_de_estilo_solo_cargan_fuentes_e_imagenes_locales_que_existen(string hoja)
    {
        var wwwroot = BuscarWwwroot();
        var rutaHoja = Path.Combine(wwwroot, hoja.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(rutaHoja), $"No existe {hoja} en wwwroot.");

        var carpetaDeLaHoja = Path.GetDirectoryName(rutaHoja)!;
        var direcciones = PatronDeUrlsCss().Matches(File.ReadAllText(rutaHoja))
            .Select(m => m.Groups[1].Value.Trim())
            .Where(d => !d.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.DoesNotContain(direcciones, d => EsExterna(d));

        foreach (var direccion in direcciones)
        {
            var ruta = Path.GetFullPath(Path.Combine(carpetaDeLaHoja, SinConsulta(direccion)));
            Assert.True(File.Exists(ruta), $"{hoja} apunta a {direccion}, pero ese archivo no existe.");
        }
    }

    [Fact]
    public void Chart_js_esta_en_wwwroot_con_su_licencia_y_sin_apuntar_a_un_mapa_que_no_existe()
    {
        // RNF-10: las gráficas del dashboard se dibujan con Chart.js servido desde aquí, nunca desde un CDN.
        var carpeta = Path.Combine(BuscarWwwroot(), "lib", "chartjs");
        var libreria = Path.Combine(carpeta, "chart.umd.min.js");

        Assert.True(File.Exists(libreria), "Falta wwwroot/lib/chartjs/chart.umd.min.js.");
        Assert.True(File.Exists(Path.Combine(carpeta, "LICENSE")), "Chart.js es MIT: su licencia debe viajar con el archivo.");

        // La versión minificada termina con un comentario sourceMappingURL; el archivo .map no se incluye, así que se quitó
        // (si no, las herramientas del navegador piden un archivo que no existe y llenan la consola de avisos).
        var texto = File.ReadAllText(libreria);
        Assert.StartsWith("/*!", texto);
        Assert.DoesNotContain("sourceMappingURL", texto);
    }

    [Fact]
    public void La_tipografia_y_los_iconos_estan_en_wwwroot()
    {
        var wwwroot = BuscarWwwroot();

        // site.css declara la fuente con @font-face; sin este archivo el texto cae a la fuente del sistema.
        Assert.True(File.Exists(Path.Combine(wwwroot, "lib", "atkinson", "atkinson-hyperlegible-next-latin-wght-normal.woff2")));
        Assert.True(File.Exists(Path.Combine(wwwroot, "lib", "bootstrap-icons", "fonts", "bootstrap-icons.woff2")));
    }
}
