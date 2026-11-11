using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de Pacientes (RF-04) como los haría una persona con el navegador.
/// Nota: el HTML escapa las letras con acento (ñ → &amp;#xF1;), por eso los textos con acento se comparan
/// después de pasarlos por el mismo codificador que usa Razor (<see cref="HtmlEncoder"/>), o se buscan sin acentos.
/// El cuadro de búsqueda repite lo que se escribió, así que solo la celda de la tabla prueba que el paciente está en la lista.
/// </summary>
public class FlujosDePacientesTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    private static string CeldaDePaciente(string apellidos, string nombre) => $"<td>{apellidos}, {nombre}</td>";

    private const string InsigniaActivo = "<span class=\"badge text-bg-success\">Activo</span>";
    private const string InsigniaDeBaja = "<span class=\"badge text-bg-secondary\">De baja</span>";

    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    private static string Fecha(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DateOnly HoyReal() => DateOnly.FromDateTime(DateTime.Now);

    private static string RutaLista(string busqueda, bool incluirInactivos = false) =>
        $"/Pacientes?busqueda={Uri.EscapeDataString(busqueda)}" + (incluirInactivos ? "&incluirInactivos=true" : string.Empty);

    private static Dictionary<string, string> CamposDelFormulario(
        string nombre, string apellidos, string fechaNacimiento, string telefono, string correo = "") =>
        new()
        {
            ["Nombre"] = nombre,
            ["Apellidos"] = apellidos,
            ["FechaNacimiento"] = fechaNacimiento,
            ["Telefono"] = telefono,
            ["Correo"] = correo,
        };

    // ---------- Recepción registra, edita y da de baja ----------

    [Fact]
    public async Task Recepcion_registra_un_paciente_desde_el_formulario_y_aparece_en_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Flujo {PacientesDePrueba.MarcaUnica()}";
        var correo = $"{PacientesDePrueba.MarcaUnica()}@ejemplo.com";

        var pantalla = await recepcion.GetStringAsync("/Pacientes/Create");
        Assert.Contains("name=\"FechaNacimiento\"", pantalla);

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, "/Pacientes/Create", "/Pacientes/Create",
            CamposDelFormulario("Ana", apellidos, "1990-05-17", "662 123 4567", correo));

        AssertRedireccion(envio, "/Pacientes");
        var lista = await recepcion.GetStringAsync(RutaLista(apellidos));
        Assert.Contains($"Paciente registrado: Ana {apellidos}.", lista);
        Assert.Contains(CeldaDePaciente(apellidos, "Ana"), lista);
        Assert.Contains("17/05/1990", lista);
        Assert.Contains("662 123 4567", lista);
        Assert.Contains(correo, lista);
        Assert.Contains(InsigniaActivo, lista);

        // El alta quedó en la auditoría con quien la hizo.
        await using var contexto = db.CrearContexto();
        var paciente = await contexto.Pacientes.SingleAsync(p => p.Apellidos == apellidos);
        Assert.Equal(new DateOnly(1990, 5, 17), paciente.FechaNacimiento);
        Assert.True(await contexto.RegistrosAuditoria.AnyAsync(
            a => a.Entidad == "Paciente" && a.EntidadId == paciente.Id.ToString() && a.Accion == "PACIENTE_CREADO"));
    }

    [Fact]
    public async Task Registrar_con_fecha_futura_muestra_el_error_conserva_lo_escrito_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Futuro {PacientesDePrueba.MarcaUnica()}";
        var manana = HoyReal().AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, "/Pacientes/Create", "/Pacientes/Create",
            CamposDelFormulario("Ana", apellidos, manana, "662 123 4567"));

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        var html = await envio.Content.ReadAsStringAsync();
        Assert.Contains("La fecha de nacimiento no puede ser futura.", html);
        Assert.Contains($"value=\"{apellidos}\"", html); // no obliga a escribir todo otra vez
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Pacientes.AnyAsync(p => p.Apellidos == apellidos));
    }

    [Fact]
    public async Task Registrar_sin_fecha_de_nacimiento_muestra_el_error_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Sin fecha {PacientesDePrueba.MarcaUnica()}";

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, "/Pacientes/Create", "/Pacientes/Create",
            CamposDelFormulario("Ana", apellidos, string.Empty, "662 123 4567"));

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        Assert.Contains("Ingresa la fecha de nacimiento.", await envio.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Pacientes.AnyAsync(p => p.Apellidos == apellidos));
    }

    [Fact]
    public async Task Registrar_con_un_telefono_invalido_muestra_el_error_de_la_regla_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Telefono {PacientesDePrueba.MarcaUnica()}";

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, "/Pacientes/Create", "/Pacientes/Create",
            CamposDelFormulario("Ana", apellidos, "1990-05-17", "no es un telefono"));

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        // Este error lo da PacienteService (no el formulario): llega a la pantalla como error general.
        Assert.Contains(Codificado("solo puede llevar números"), await envio.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Pacientes.AnyAsync(p => p.Apellidos == apellidos));
    }

    [Fact]
    public async Task Recepcion_edita_un_paciente_y_los_cambios_se_ven_en_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Editable {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(
            fabrica.Services, apellidos, "Pedro", nacimiento: new DateOnly(1990, 5, 17), correo: "viejo@ejemplo.com");

        // La pantalla de edición trae los datos actuales (la fecha en el formato que entiende el campo de fecha).
        var pantalla = await recepcion.GetStringAsync($"/Pacientes/Edit/{paciente.Id}");
        Assert.Contains("value=\"1990-05-17\"", pantalla);
        Assert.Contains("value=\"Pedro\"", pantalla);
        Assert.Contains("viejo@ejemplo.com", pantalla);

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, $"/Pacientes/Edit/{paciente.Id}", "/Pacientes/Edit",
            new Dictionary<string, string>(CamposDelFormulario("Luisa", apellidos, "1985-03-02", "(662) 999-8888", "nuevo@ejemplo.com"))
            {
                ["Id"] = paciente.Id.ToString(),
            });

        AssertRedireccion(envio, "/Pacientes");
        var lista = await recepcion.GetStringAsync(RutaLista(apellidos));
        Assert.Contains("Cambios guardados", lista);
        Assert.Contains(CeldaDePaciente(apellidos, "Luisa"), lista);
        Assert.DoesNotContain(CeldaDePaciente(apellidos, "Pedro"), lista);
        Assert.Contains("02/03/1985", lista);
        Assert.Contains("(662) 999-8888", lista);
        Assert.Contains("nuevo@ejemplo.com", lista);
    }

    [Fact]
    public async Task Editar_con_datos_invalidos_muestra_el_error_y_deja_al_paciente_como_estaba()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Intacto {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos, "Pedro");

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, $"/Pacientes/Edit/{paciente.Id}", "/Pacientes/Edit",
            new Dictionary<string, string>(CamposDelFormulario("Otro", apellidos, "1800-01-01", "662 123 4567"))
            {
                ["Id"] = paciente.Id.ToString(),
            });

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        Assert.Contains("no puede ser anterior al 1 de enero de 1900", await envio.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.Equal("Pedro", (await contexto.Pacientes.AsNoTracking().SingleAsync(p => p.Id == paciente.Id)).Nombre);
    }

    [Fact]
    public async Task Editar_un_paciente_que_no_existe_responde_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        var respuesta = await recepcion.GetAsync($"/Pacientes/Edit/{int.MaxValue}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Recepcion_da_de_baja_y_reactiva_a_un_paciente_y_la_lista_avisa_que_oculta_las_bajas()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var apellidos = $"Baja {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var rutaLista = RutaLista(apellidos);

        var baja = await FormulariosHttp.EnviarAsync(
            recepcion, rutaLista, "/Pacientes/CambiarEstado",
            new Dictionary<string, string> { ["id"] = paciente.Id.ToString(), ["activo"] = "false" });

        AssertRedireccion(baja, "/Pacientes");
        var tras = await recepcion.GetStringAsync(rutaLista);
        Assert.Contains("Paciente dado de baja.", tras); // el aviso de una sola vez
        // Por omisión la lista oculta a los dados de baja, pero AVISA que los hay y ofrece mostrarlos.
        Assert.DoesNotContain(CeldaDePaciente(apellidos, "Ana"), tras);
        Assert.Contains("Hay 1 paciente dado de baja que esta lista no muestra.", tras);
        Assert.Contains("Mostrarlos", tras);

        var conBajas = await recepcion.GetStringAsync(RutaLista(apellidos, incluirInactivos: true));
        Assert.Contains(CeldaDePaciente(apellidos, "Ana"), conBajas);
        Assert.Contains(InsigniaDeBaja, conBajas);
        Assert.Contains("Reactivar", conBajas);
        Assert.DoesNotContain("que esta lista no muestra", conBajas); // ya los está mostrando

        var reactivar = await FormulariosHttp.EnviarAsync(
            recepcion, RutaLista(apellidos, incluirInactivos: true), "/Pacientes/CambiarEstado",
            new Dictionary<string, string> { ["id"] = paciente.Id.ToString(), ["activo"] = "true" });

        AssertRedireccion(reactivar, "/Pacientes");
        var activo = await recepcion.GetStringAsync(rutaLista);
        Assert.Contains("Paciente reactivado.", activo);
        Assert.Contains(CeldaDePaciente(apellidos, "Ana"), activo);
        Assert.Contains(InsigniaActivo, activo);
        Assert.DoesNotContain("que esta lista no muestra", activo);

        await using var contexto = db.CrearContexto();
        var acciones = await contexto.RegistrosAuditoria
            .Where(a => a.Entidad == "Paciente" && a.EntidadId == paciente.Id.ToString())
            .OrderBy(a => a.Id)
            .Select(a => a.Accion)
            .ToListAsync();
        Assert.Equal(new[] { "PACIENTE_DESACTIVADO", "PACIENTE_ACTIVADO" }, acciones);
    }

    [Fact]
    public async Task Dar_de_baja_a_un_paciente_que_no_existe_muestra_el_aviso_en_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, "/Pacientes/Create", "/Pacientes/CambiarEstado",
            new Dictionary<string, string> { ["id"] = int.MaxValue.ToString(), ["activo"] = "false" });

        AssertRedireccion(envio, "/Pacientes");
        Assert.Contains("El paciente no existe.", await recepcion.GetStringAsync("/Pacientes"));
    }

    [Fact]
    public async Task La_lista_muestra_la_edad_en_anios_y_dice_1_anio_en_singular()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var marca = PacientesDePrueba.MarcaUnica();
        var hoy = HoyReal();
        // "Un día después del cumpleaños" evita que la prueba falle justo el día que alguien cumple años.
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Adulto {marca}", nacimiento: hoy.AddYears(-36).AddDays(-1));
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Un año {marca}", nacimiento: hoy.AddYears(-1).AddDays(-1));
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Bebe {marca}", nacimiento: hoy.AddMonths(-3));

        var lista = await recepcion.GetStringAsync(RutaLista(marca));

        Assert.Contains($">{Codificado("36 años")}</span>", lista);
        Assert.Contains($">{Codificado("1 año")}</span>", lista);
        Assert.Contains($">{Codificado("0 años")}</span>", lista);
        Assert.Contains(Fecha(hoy.AddYears(-36).AddDays(-1)), lista);
    }

    // ---------- Los demás roles consultan, pero no modifican ----------

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    public async Task Los_roles_de_consulta_ven_la_lista_con_sus_bajas_pero_sin_ningun_control_para_modificar(string rol)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
        var marca = PacientesDePrueba.MarcaUnica();
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Visible {marca}", "Ana");
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Baja {marca}", "Beto", activo: false);

        var lista = await cliente.GetStringAsync(RutaLista(marca));
        var conBajas = await cliente.GetStringAsync(RutaLista(marca, incluirInactivos: true));

        Assert.Contains(CeldaDePaciente($"Visible {marca}", "Ana"), lista);
        Assert.Contains("Hay 1 paciente dado de baja que esta lista no muestra.", lista);
        Assert.Contains(CeldaDePaciente($"Baja {marca}", "Beto"), conBajas);
        Assert.Contains(InsigniaDeBaja, conBajas);

        foreach (var html in new[] { lista, conBajas })
        {
            Assert.DoesNotContain("Registrar paciente", html);
            Assert.DoesNotContain("Editar", html);
            Assert.DoesNotContain("Dar de baja", html);
            Assert.DoesNotContain("Reactivar", html);
            Assert.DoesNotContain("Acciones", html);
        }
    }

    [Fact]
    public async Task La_busqueda_encuentra_por_nombre_completo_telefono_y_correo()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var marca = PacientesDePrueba.MarcaUnica();
        var telefono = PacientesDePrueba.TelefonoUnico();
        await PacientesDePrueba.CrearAsync(
            fabrica.Services, $"Torres {marca}", "Ana", telefono: telefono, correo: $"ana-{marca}@ejemplo.com");
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Otro {marca}", "Beto");

        var porNombre = await recepcion.GetStringAsync(RutaLista($"Ana Torres {marca}"));
        var porTelefono = await recepcion.GetStringAsync(RutaLista(telefono));
        var porCorreo = await recepcion.GetStringAsync(RutaLista($"ana-{marca}@"));
        var ninguno = await recepcion.GetStringAsync(RutaLista($"no-existe-{marca}"));

        var celdaAna = CeldaDePaciente($"Torres {marca}", "Ana");
        Assert.Contains(celdaAna, porNombre);
        Assert.DoesNotContain(CeldaDePaciente($"Otro {marca}", "Beto"), porNombre);
        Assert.Contains(celdaAna, porTelefono);
        Assert.Contains(celdaAna, porCorreo);
        Assert.Contains("No hay pacientes que coincidan con la b", ninguno); // "búsqueda" lleva acento
    }
}
