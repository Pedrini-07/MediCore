using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediCore.Tests.Helpers;
using MediCore.Tests.Interfaz;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// CU-11, RF-31, RF-32, OE7: el dashboard como lo vería la Dirección con el navegador. Cada cifra de la pantalla (y los números que viajan
/// a las gráficas) debe ser la de la base de datos. La aplicación usa la hora REAL, así que las citas de estas pruebas están en años lejanos
/// (futuros o pasados) y cada prueba usa su propio periodo: las pantallas muestran TODO lo que hay en la base de datos de la clase.
/// Los textos con acento salen codificados en el HTML: se buscan fragmentos sin acentos o se pasan por el mismo codificador que usa Razor.
/// </summary>
public partial class FlujosDelDashboardTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    /// <summary>El valor numérico (data-valor) de una cifra de la pantalla, o nulo si esa cifra no está en la página.</summary>
    internal static string? Cifra(string html, string indicador)
    {
        var coincidencia = Regex.Match(html, $"data-indicador=\"{Regex.Escape(indicador)}\" data-valor=\"([^\"]*)\"");
        return coincidencia.Success ? coincidencia.Groups[1].Value : null;
    }

    /// <summary>Los datos que recibe una gráfica (el JSON de data-grafica), en el orden en que aparecen en la página: citas, camas, existencias.</summary>
    internal static List<JsonElement> Graficas(string html) =>
        Regex.Matches(html, "data-grafica=\"([^\"]+)\"")
            .Select(m => JsonDocument.Parse(WebUtility.HtmlDecode(m.Groups[1].Value)).RootElement.Clone())
            .ToList();

    private async Task<int> CrearCitasAsync(DateTime dia, int programadas, int atendidas, int canceladas)
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var paciente = await PacientesDePrueba.CrearAsync(db, "Dashboard " + PacientesDePrueba.MarcaUnica());
        var (_, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db);

        var minutos = 0;
        foreach (var (cantidad, estado) in new[]
                 {
                     (programadas, EstadoCita.Programada), (atendidas, EstadoCita.Atendida), (canceladas, EstadoCita.Cancelada),
                 })
        {
            for (var i = 0; i < cantidad; i++)
            {
                // Una hora distinta para cada cita: un médico no puede tener dos citas programadas a la misma hora.
                await CitasDePrueba.CrearAsync(db, actor, paciente.Id, medicoId, dia.AddHours(9).AddMinutes(30 * minutos++), estado);
            }
        }

        return medicoId;
    }

    [Fact]
    public async Task La_Direccion_ve_las_cifras_de_citas_del_periodo_y_son_las_mismas_que_las_de_la_grafica()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);
        await CrearCitasAsync(new DateTime(2033, 4, 12), programadas: 2, atendidas: 1, canceladas: 1);
        await CrearCitasAsync(new DateTime(2033, 5, 3), programadas: 5, atendidas: 5, canceladas: 5); // otro mes: no debe contarse

        var respuesta = await cliente.GetAsync("/Dashboard?desde=2033-04-01&hasta=2033-04-30");
        var html = await respuesta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("Del 01/04/2033 al 30/04/2033", html);
        Assert.Equal("2", Cifra(html, "citas-programadas"));
        Assert.Equal("1", Cifra(html, "citas-atendidas"));
        Assert.Equal("1", Cifra(html, "citas-canceladas"));
        Assert.Equal("4", Cifra(html, "citas-total"));
        Assert.Null(Cifra(html, "citas-vencidas")); // son de 2033: ninguna ha pasado todavía

        // La gráfica recibe exactamente los mismos números que muestran las cifras.
        var grafica = Graficas(html)[0];
        Assert.Equal(new[] { "Programadas", "Atendidas", "Canceladas" }, grafica.GetProperty("etiquetas").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(new[] { 2, 1, 1 }, grafica.GetProperty("series")[0].GetProperty("valores").EnumerateArray().Select(e => e.GetInt32()).ToArray());
    }

    [Fact]
    public async Task Las_programadas_que_ya_pasaron_se_avisan_aparte_sin_salir_de_programadas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        await CrearCitasAsync(new DateTime(2020, 2, 10), programadas: 3, atendidas: 1, canceladas: 0);

        var html = await (await cliente.GetAsync("/Dashboard?desde=2020-02-01&hasta=2020-02-29")).Content.ReadAsStringAsync();

        Assert.Equal("3", Cifra(html, "citas-programadas"));
        Assert.Equal("3", Cifra(html, "citas-vencidas"));
        Assert.Contains("ya pasaron sin atenderse", html);
        Assert.Equal("4", Cifra(html, "citas-total")); // el total no cuenta las vencidas dos veces
    }

    [Fact]
    public async Task Un_periodo_sin_citas_muestra_ceros_y_un_mensaje_en_lugar_de_la_grafica_de_citas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var html = await (await cliente.GetAsync("/Dashboard?desde=2041-01-01&hasta=2041-01-31")).Content.ReadAsStringAsync();

        Assert.Equal("0", Cifra(html, "citas-programadas"));
        Assert.Equal("0", Cifra(html, "citas-atendidas"));
        Assert.Equal("0", Cifra(html, "citas-canceladas"));
        Assert.Contains("data-indicador=\"citas-vacio\"", html);
        Assert.Null(Cifra(html, "citas-total"));
        Assert.DoesNotContain("\"programadas\"", html);
    }

    [Fact]
    public async Task La_primera_visita_muestra_el_mes_en_curso_y_el_atajo_Todas_quita_los_limites()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var hoy = DateTime.Now;
        var primero = new DateTime(hoy.Year, hoy.Month, 1);
        var ultimo = primero.AddMonths(1).AddDays(-1);
        string Dia(DateTime fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        var inicial = await (await cliente.GetAsync("/Dashboard")).Content.ReadAsStringAsync();
        Assert.Contains($"Del {Dia(primero)} al {Dia(ultimo)}", inicial);

        // El enlace "Todas" lleva los dos campos vacíos: así el servidor sabe que se pidió todo y no que es la primera visita.
        Assert.Contains("href=\"/Dashboard?desde=&amp;hasta=\"", inicial);

        var todas = await (await cliente.GetAsync("/Dashboard?desde=&hasta=")).Content.ReadAsStringAsync();
        Assert.Contains("Todas las citas, sin importar su fecha", todas);
        Assert.DoesNotContain($"Del {Dia(primero)}", todas);
    }

    [Fact]
    public async Task Fechas_invalidas_o_al_reves_avisan_y_se_vuelve_al_mes_en_curso()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var hoy = DateTime.Now;
        var primero = new DateTime(hoy.Year, hoy.Month, 1).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        var alReves = await cliente.GetAsync("/Dashboard?desde=2033-05-10&hasta=2033-05-01");
        var htmlAlReves = await alReves.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, alReves.StatusCode);
        Assert.Contains("es posterior a", htmlAlReves);
        Assert.Contains($"Del {primero} al", htmlAlReves);

        var invalida = await cliente.GetAsync("/Dashboard?desde=no-es-una-fecha&hasta=2033-05-01");
        var htmlInvalida = await invalida.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, invalida.StatusCode);
        Assert.Contains("Alguna de las fechas no es v", htmlInvalida);
        Assert.Contains($"Del {primero} al", htmlInvalida);
    }

    [Fact]
    public async Task Las_camas_y_las_existencias_son_las_de_hoy_aunque_cambie_el_periodo_y_coinciden_con_la_base_de_datos()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var paciente = await PacientesDePrueba.CrearAsync(db, "Dashboard " + PacientesDePrueba.MarcaUnica());
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B", "C" });
        await HospitalizacionesDePrueba.HospitalizarAsync(db, paciente.Id, habitacion.Camas[0].Id, DateTime.Now.AddDays(-1));
        var sinExistencias = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);

        var enUnPeriodo = await (await cliente.GetAsync("/Dashboard?desde=2033-04-01&hasta=2033-04-30")).Content.ReadAsStringAsync();
        var enOtro = await (await cliente.GetAsync("/Dashboard?desde=2041-01-01&hasta=2041-01-31")).Content.ReadAsStringAsync();

        // El periodo solo cambia las citas.
        foreach (var indicador in new[] { "camas-ocupadas", "camas-libres", "camas-fuera", "existencias-criticas", "existencias-agotadas", "existencias-bajas" })
        {
            Assert.NotNull(Cifra(enUnPeriodo, indicador));
            Assert.Equal(Cifra(enUnPeriodo, indicador), Cifra(enOtro, indicador));
        }

        // Las camas son las que cuenta una consulta directa a las tablas.
        await using var contexto = db.CrearContexto();
        var total = await contexto.Camas.CountAsync();
        var ocupadas = await contexto.Camas.CountAsync(c => c.Hospitalizaciones.Any(h => h.FechaEgreso == null));
        var fuera = await contexto.Camas.CountAsync(
            c => !(c.Activa && c.Habitacion.Activa) && !c.Hospitalizaciones.Any(h => h.FechaEgreso == null));
        Assert.Equal(ocupadas.ToString(CultureInfo.InvariantCulture), Cifra(enUnPeriodo, "camas-ocupadas"));
        Assert.Equal((total - fuera - ocupadas).ToString(CultureInfo.InvariantCulture), Cifra(enUnPeriodo, "camas-libres"));
        Assert.Equal(fuera.ToString(CultureInfo.InvariantCulture), Cifra(enUnPeriodo, "camas-fuera"));

        // La gráfica de camas recibe lo mismo que las cifras, y la de existencias incluye al medicamento sin nada.
        var graficas = Graficas(enUnPeriodo);
        var camas = graficas.Single(g => g.GetProperty("unidad").GetString() == "camas");
        Assert.Equal(
            new[] { ocupadas, total - fuera - ocupadas, fuera },
            camas.GetProperty("series").EnumerateArray().Select(s => s.GetProperty("valores")[0].GetInt32()).ToArray());
        Assert.Contains(Codificado(sinExistencias.Nombre), enUnPeriodo); // sale en la tabla, aunque no quepa entre los 10 de la gráfica
    }

    [Fact]
    public async Task La_Direccion_no_ve_el_enlace_a_las_alertas_pero_el_Administrador_si()
    {
        await using var fabrica = db.CrearFabrica();
        var (direccion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);
        var (administrador, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        // Debe haber al menos una existencia crítica para que aparezca la sección con el enlace.
        await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);

        var deDireccion = await (await direccion.GetAsync("/Dashboard")).Content.ReadAsStringAsync();
        var deAdministrador = await (await administrador.GetAsync("/Dashboard")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("href=\"/Alertas\"", deDireccion);
        Assert.Contains("href=\"/Alertas\"", deAdministrador);

        // El menú lleva al dashboard solo a quienes pueden abrirlo.
        Assert.Contains("href=\"/Dashboard\"", deDireccion);
        Assert.Contains("href=\"/Dashboard\"", deAdministrador);
        var deRecepcion = await (await recepcion.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("href=\"/Dashboard\"", deRecepcion);
    }

    [Fact]
    public async Task La_pantalla_carga_Chart_js_y_su_script_desde_wwwroot_sin_direcciones_externas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var html = await (await cliente.GetAsync("/Dashboard")).Content.ReadAsStringAsync();
        var referencias = PatronDeReferencias().Matches(html).Select(m => m.Groups[1].Value).Where(r => !r.StartsWith('#')).ToList();

        // RNF-10: la demo funciona sin internet. Nada apunta a un CDN, y los archivos que carga existen de verdad.
        Assert.Contains(referencias, r => r.StartsWith("/lib/chartjs/chart.umd.min.js", StringComparison.Ordinal));
        Assert.Contains(referencias, r => r.StartsWith("/js/dashboard.js", StringComparison.Ordinal));
        Assert.DoesNotContain(referencias, r => r.StartsWith("http", StringComparison.OrdinalIgnoreCase) || r.StartsWith("//", StringComparison.Ordinal));

        var wwwroot = RecursosLocalesTests.BuscarWwwroot();
        foreach (var referencia in referencias.Where(r => r.StartsWith("/lib/") || r.StartsWith("/js/") || r.StartsWith("/css/")))
        {
            var ruta = Path.Combine(wwwroot, referencia.Split('?')[0].TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(ruta), $"El dashboard apunta a {referencia}, pero ese archivo no existe en wwwroot.");
        }

        // El script propio tampoco descarga nada de internet.
        var script = await File.ReadAllTextAsync(Path.Combine(wwwroot, "js", "dashboard.js"));
        Assert.DoesNotContain("http://", script);
        Assert.DoesNotContain("https://", script);
    }

    [GeneratedRegex(@"(?:href|src)=""([^""]+)""")]
    private static partial Regex PatronDeReferencias();
}

/// <summary>
/// Esta clase tiene UNA sola prueba a propósito: necesita una base de datos sin citas, camas ni medicamentos, y las pruebas de una clase
/// comparten la base de datos. Un hospital recién instalado debe ver mensajes claros, no gráficas vacías ni errores.
/// </summary>
public class PantallaDelDashboardVaciaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Sin_datos_cada_bloque_explica_que_no_hay_nada_y_no_dibuja_graficas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Direccion);

        var respuesta = await cliente.GetAsync("/Dashboard?desde=&hasta=");
        var html = await respuesta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("0", FlujosDelDashboardTests.Cifra(html, "citas-programadas"));
        Assert.Contains("data-indicador=\"citas-vacio\"", html);
        Assert.Contains("data-indicador=\"camas-vacio\"", html);
        Assert.Contains("data-indicador=\"existencias-vacio\"", html);
        Assert.Empty(FlujosDelDashboardTests.Graficas(html));
        Assert.DoesNotContain("<canvas", html);
    }
}
