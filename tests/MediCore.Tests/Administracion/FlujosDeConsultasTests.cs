using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de las consultas (RF-14, RF-15, RF-16, CU-06) como los haría una persona con el navegador: el médico abre su
/// agenda, registra la consulta de una cita, la ve después y no puede tocar las de otro médico. La aplicación usa la hora REAL, así que
/// las citas atendibles se ponen el lunes pasado (ya pasó) y las que "todavía no" se ponen el próximo lunes.
/// Los textos con acento que vienen de datos o mensajes salen codificados en el HTML (é → &amp;#xE9;): se buscan fragmentos sin acentos.
/// </summary>
public class FlujosDeConsultasTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static string Iso(DateOnly dia) => dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Barras(DateOnly dia) => dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DateTime A(DateOnly dia, int hora, int minuto = 0) => dia.ToDateTime(new TimeOnly(hora, minuto));

    private static DateOnly ProximoLunes() => CitasDePrueba.ProximoDia(DayOfWeek.Monday);

    /// <summary>El lunes más reciente que ya pasó (nunca hoy): las citas de ese día se pueden atender.</summary>
    private static DateOnly LunesPasado()
    {
        var dia = DateOnly.FromDateTime(DateTime.Now).AddDays(-1);
        while (dia.DayOfWeek != DayOfWeek.Monday)
        {
            dia = dia.AddDays(-1);
        }

        return dia;
    }

    private static string RutaAgenda(DateOnly dia) => $"/Citas?fecha={Iso(dia)}";

    private static string RutaAgendaDe(int medicoId, DateOnly dia) => $"/Citas?medicoId={medicoId}&fecha={Iso(dia)}";

    /// <summary>Un médico que puede iniciar sesión, con horario los lunes de 08:00 a 12:00, ya con la sesión abierta.</summary>
    private sealed record MedicoConSesion(HttpClient Cliente, ApplicationUser Usuario, int MedicoId);

    private async Task<MedicoConSesion> CrearMedicoAsync(MediCoreFactory fabrica, string nombre)
    {
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Monday, "08:00", "12:00");

        var cliente = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, usuario.Email!, UsuariosDePrueba.ContrasenaValida);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        return new MedicoConSesion(cliente, usuario, medicoId);
    }

    private async Task<Cita> CitaAsync(string actorId, int pacienteId, int medicoId, DateTime inicio, EstadoCita estado = EstadoCita.Programada) =>
        await CitasDePrueba.CrearAsync(db, actorId, pacienteId, medicoId, inicio, estado);

    private static List<KeyValuePair<string, string>> Formulario(string notas, params string[] diagnosticos)
    {
        var campos = new List<KeyValuePair<string, string>> { new("Notas", notas) };
        campos.AddRange(diagnosticos.Select(d => new KeyValuePair<string, string>("Diagnosticos", d)));
        return campos;
    }

    private static Task<HttpResponseMessage> RegistrarAsync(HttpClient cliente, int citaId, string notas, params string[] diagnosticos)
    {
        var ruta = $"/Consultas/Registrar/{citaId}";
        return FormulariosHttp.EnviarAsync(cliente, ruta, ruta, Formulario(notas, diagnosticos));
    }

    private async Task<List<Consulta>> ConsultasDeAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Consultas.AsNoTracking().Include(c => c.Diagnosticos).Where(c => c.CitaId == citaId).ToListAsync();
    }

    private async Task<EstadoCita> EstadoDeAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return (await contexto.Citas.AsNoTracking().SingleAsync(c => c.Id == citaId)).Estado;
    }

    // ---------- El recorrido completo del médico ----------

    [Fact]
    public async Task El_medico_registra_la_consulta_desde_su_agenda_y_despues_la_ve()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var apellidos = $"Consulta {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos, nacimiento: new DateOnly(1985, 3, 2));
        var lunes = LunesPasado();
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(lunes, 9));

        // La agenda del médico ofrece "Registrar consulta" en una cita programada de un día que ya llegó.
        var agenda = await medico.Cliente.GetStringAsync(RutaAgenda(lunes));
        Assert.Contains($"/Consultas/Registrar/{cita.Id}", agenda);
        Assert.Contains("Registrar consulta", agenda);

        // El formulario muestra a quién se atiende y trae tres cajas de diagnóstico para empezar.
        var formulario = await medico.Cliente.GetStringAsync($"/Consultas/Registrar/{cita.Id}");
        Assert.Contains($"Ana {apellidos}", formulario);
        Assert.Equal(3, Regex.Count(formulario, "name=\"Diagnosticos\""));
        Assert.Contains("id=\"Notas\"", formulario);
        Assert.Contains("maxlength=\"2000\"", formulario);
        Assert.Contains("/js/consulta.js", formulario);

        // El archivo de JavaScript que usa el formulario (agregar diagnósticos) existe y se sirve desde la propia aplicación.
        var script = await medico.Cliente.GetAsync("/js/consulta.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Contains("agregar-diagnostico", await script.Content.ReadAsStringAsync());

        var envio = await RegistrarAsync(medico.Cliente, cita.Id, "Dolor abdominal\nSin fiebre", "Gastritis", "", "Reflujo");

        // Vuelve a la agenda del día de la cita, ahora con el aviso y la cita atendida con su enlace a la consulta.
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        Assert.StartsWith($"/Citas?fecha={Iso(lunes)}", envio.Headers.Location!.OriginalString);
        var tras = await medico.Cliente.GetStringAsync(envio.Headers.Location.OriginalString);
        Assert.Contains($"Consulta registrada: Ana {apellidos}", tras);
        Assert.Contains("badge text-bg-success\">Atendida", tras);
        Assert.DoesNotContain($"/Consultas/Registrar/{cita.Id}", tras);

        var consulta = Assert.Single(await ConsultasDeAsync(cita.Id));
        Assert.Equal(EstadoCita.Atendida, await EstadoDeAsync(cita.Id));
        Assert.Equal(new[] { "Gastritis", "Reflujo" }, consulta.Diagnosticos.OrderBy(d => d.Id).Select(d => d.Descripcion).ToArray());
        Assert.Contains($"/Consultas/Ver/{consulta.Id}", tras);

        // La consulta se puede abrir: notas con sus saltos de línea y los diagnósticos.
        var ver = await medico.Cliente.GetStringAsync($"/Consultas/Ver/{consulta.Id}");
        Assert.Contains($"Ana {apellidos}", ver);
        Assert.Contains("Dolor abdominal", ver);
        Assert.Contains("Sin fiebre", ver);
        Assert.Contains("Gastritis", ver);
        Assert.Contains("Reflujo", ver);
        Assert.Contains("Doctora Lopez", ver);

        // Y aparece en "Mis consultas".
        var lista = await medico.Cliente.GetStringAsync("/Consultas");
        Assert.Contains($"Ana {apellidos}", lista);
        Assert.Contains($"/Consultas/Ver/{consulta.Id}", lista);
        Assert.Contains("Gastritis", lista);
        Assert.Contains("y 1 m", lista); // "y 1 más": el segundo diagnóstico
    }

    [Fact]
    public async Task Si_faltan_datos_el_formulario_vuelve_con_el_aviso_y_conserva_lo_escrito()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Datos {PacientesDePrueba.MarcaUnica()}");
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(LunesPasado(), 9));

        // Sin diagnósticos: lo dice el servicio y se conservan las notas.
        var sinDiagnosticos = await RegistrarAsync(medico.Cliente, cita.Id, "Texto que no se debe perder", "", "  ");
        var htmlSinDiagnosticos = await sinDiagnosticos.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, sinDiagnosticos.StatusCode);
        Assert.Contains("Escribe al menos un diagn", htmlSinDiagnosticos);
        Assert.Contains("Texto que no se debe perder", htmlSinDiagnosticos);

        // Sin notas: el aviso sale junto al campo y se conserva el diagnóstico escrito.
        var sinNotas = await RegistrarAsync(medico.Cliente, cita.Id, "", "Dx que se conserva");
        var htmlSinNotas = await sinNotas.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, sinNotas.StatusCode);
        Assert.Contains("Escribe las notas de la consulta.", htmlSinNotas);
        Assert.Contains("value=\"Dx que se conserva\"", htmlSinNotas);

        // Notas demasiado largas: se avisa y no se guarda nada.
        var demasiado = await RegistrarAsync(medico.Cliente, cita.Id, new string('n', 2001), "Dx");
        Assert.Equal(HttpStatusCode.OK, demasiado.StatusCode);
        Assert.Contains("no pueden tener m", await demasiado.Content.ReadAsStringAsync());

        Assert.Empty(await ConsultasDeAsync(cita.Id));
        Assert.Equal(EstadoCita.Programada, await EstadoDeAsync(cita.Id));
    }

    [Fact]
    public async Task Las_notas_y_diagnosticos_con_html_se_muestran_como_texto_y_no_se_ejecutan()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Xss {PacientesDePrueba.MarcaUnica()}");
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(LunesPasado(), 9));

        var envio = await RegistrarAsync(
            medico.Cliente, cita.Id, "<script>alert('x')</script> y <b>negrita</b> & mas", "<img src=x onerror=alert(1)>");
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        var consulta = Assert.Single(await ConsultasDeAsync(cita.Id));
        var ver = await medico.Cliente.GetStringAsync($"/Consultas/Ver/{consulta.Id}");
        var lista = await medico.Cliente.GetStringAsync("/Consultas");

        foreach (var pagina in new[] { ver, lista })
        {
            Assert.DoesNotContain("<script>alert", pagina);
            Assert.DoesNotContain("<img src=x", pagina);
            Assert.DoesNotContain("<b>negrita", pagina);
        }

        Assert.Contains("&lt;script&gt;", ver);
        Assert.Contains("&lt;b&gt;negrita", ver);
        Assert.Contains("&lt;img src", ver);
    }

    // ---------- Cuándo se puede y cuándo no ----------

    [Fact]
    public async Task Una_cita_de_un_dia_futuro_no_ofrece_consulta_y_su_formulario_devuelve_a_la_agenda()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Futura {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(lunes, 9));

        var agenda = await medico.Cliente.GetStringAsync(RutaAgenda(lunes));
        Assert.Contains("badge text-bg-primary\">Programada", agenda);
        Assert.DoesNotContain("/Consultas/", agenda);

        // Aunque alguien escriba la dirección a mano, el formulario no se abre y se explica por qué.
        var abrir = await medico.Cliente.GetAsync($"/Consultas/Registrar/{cita.Id}");
        Assert.Equal(HttpStatusCode.Redirect, abrir.StatusCode);
        var tras = await medico.Cliente.GetStringAsync(abrir.Headers.Location!.OriginalString);
        Assert.Contains("a partir del d", tras);
        Assert.Contains(Barras(lunes), tras);

        Assert.Empty(await ConsultasDeAsync(cita.Id));
    }

    [Fact]
    public async Task Una_cita_que_ya_tiene_consulta_no_se_puede_registrar_otra_vez_ni_con_doble_envio()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Doble {PacientesDePrueba.MarcaUnica()}");
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(LunesPasado(), 9));

        // Se abre el formulario (con su token) y se envía dos veces, como un doble clic o una pestaña repetida.
        var ruta = $"/Consultas/Registrar/{cita.Id}";
        var token = await FormulariosHttp.ObtenerTokenAsync(medico.Cliente, ruta);
        var campos = Formulario("Primera", "Dx uno");
        campos.Add(new KeyValuePair<string, string>("__RequestVerificationToken", token));

        var primero = await medico.Cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));
        var segundo = await medico.Cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));

        Assert.Equal(HttpStatusCode.Redirect, primero.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, segundo.StatusCode);

        // El segundo envío no duplica nada: vuelve a la agenda explicando que la cita ya tiene su consulta.
        var tras = await medico.Cliente.GetStringAsync(segundo.Headers.Location!.OriginalString);
        Assert.Contains("ya tiene su consulta registrada", tras);

        var consulta = Assert.Single(await ConsultasDeAsync(cita.Id));
        Assert.Equal("Primera", consulta.Notas);

        // Abrir el formulario de una cita atendida tampoco funciona.
        var reabrir = await medico.Cliente.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.Redirect, reabrir.StatusCode);
    }

    [Fact]
    public async Task Una_cita_cancelada_no_ofrece_consulta()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Cancelada {PacientesDePrueba.MarcaUnica()}");
        var lunes = LunesPasado();
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(lunes, 9), EstadoCita.Cancelada);

        // La cancelada no aparece en la agenda y su formulario no se abre.
        var agenda = await medico.Cliente.GetStringAsync(RutaAgenda(lunes));
        Assert.DoesNotContain($"/Consultas/Registrar/{cita.Id}", agenda);

        var abrir = await medico.Cliente.GetAsync($"/Consultas/Registrar/{cita.Id}");
        Assert.Equal(HttpStatusCode.Redirect, abrir.StatusCode);
        Assert.Contains("cancelada", await medico.Cliente.GetStringAsync(abrir.Headers.Location!.OriginalString));
    }

    // ---------- Cada médico ve solo lo suyo (RF-16) ----------

    [Fact]
    public async Task Un_medico_no_puede_abrir_registrar_ni_ver_lo_de_otro_medico()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var duena = await CrearMedicoAsync(fabrica, "Doctora Duena");
        var intruso = await CrearMedicoAsync(fabrica, "Doctor Intruso");
        var apellidos = $"Privada {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var otroPaciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Propia {PacientesDePrueba.MarcaUnica()}");
        var lunes = LunesPasado();

        var citaAjena = await CitaAsync(recepcion.Id, paciente.Id, duena.MedicoId, A(lunes, 9));
        var citaSegundaAjena = await CitaAsync(recepcion.Id, paciente.Id, duena.MedicoId, A(lunes, 10));
        var citaPropia = await CitaAsync(recepcion.Id, otroPaciente.Id, intruso.MedicoId, A(lunes, 9));

        // La dueña registra una consulta (la segunda cita queda sin atender).
        await RegistrarAsync(duena.Cliente, citaAjena.Id, "Notas privadas de la dueña", "Dx privado");
        var consulta = Assert.Single(await ConsultasDeAsync(citaAjena.Id));

        // El intruso no puede abrir el formulario de la cita ajena...
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync($"/Consultas/Registrar/{citaSegundaAjena.Id}")).StatusCode);

        // ...ni enviarlo (el token es válido porque sale de SU propio formulario)...
        var envio = await FormulariosHttp.EnviarAsync(
            intruso.Cliente,
            $"/Consultas/Registrar/{citaPropia.Id}",
            $"/Consultas/Registrar/{citaSegundaAjena.Id}",
            Formulario("Notas del intruso", "Dx del intruso"));
        Assert.Equal(HttpStatusCode.NotFound, envio.StatusCode);
        Assert.Empty(await ConsultasDeAsync(citaSegundaAjena.Id));
        Assert.Equal(EstadoCita.Programada, await EstadoDeAsync(citaSegundaAjena.Id));

        // ...ni ver la consulta de la dueña, ni encontrarla en su lista. Una consulta que no existe da lo mismo que una ajena.
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync($"/Consultas/Ver/{consulta.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync("/Consultas/Ver/999999999")).StatusCode);

        var listaDelIntruso = await intruso.Cliente.GetStringAsync("/Consultas");
        Assert.DoesNotContain(apellidos, listaDelIntruso);
        Assert.DoesNotContain("Dx privado", listaDelIntruso);

        // La dueña sí la ve.
        Assert.Contains("Notas privadas de la due", await duena.Cliente.GetStringAsync($"/Consultas/Ver/{consulta.Id}"));
        Assert.Contains(apellidos, await duena.Cliente.GetStringAsync("/Consultas"));
    }

    [Fact]
    public async Task Un_envio_sin_token_antifalsificacion_se_rechaza()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, recepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Token {PacientesDePrueba.MarcaUnica()}");
        var cita = await CitaAsync(recepcion.Id, paciente.Id, medico.MedicoId, A(LunesPasado(), 9));

        var respuesta = await medico.Cliente.PostAsync(
            $"/Consultas/Registrar/{cita.Id}", new FormUrlEncodedContent(Formulario("Sin token", "Dx")));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Empty(await ConsultasDeAsync(cita.Id));
    }

    // ---------- Los demás roles ----------

    [Fact]
    public async Task Recepcion_y_administracion_ven_la_agenda_sin_enlaces_a_consultas()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (administrador, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Roles {PacientesDePrueba.MarcaUnica()}");
        var lunes = LunesPasado();
        var pendiente = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medico.MedicoId, A(lunes, 9));
        var atendida = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medico.MedicoId, A(lunes, 10));
        await RegistrarAsync(medico.Cliente, atendida.Id, "Notas", "Dx");

        // El médico sí ve ambos enlaces: registrar la pendiente y ver la atendida.
        var agendaDelMedico = await medico.Cliente.GetStringAsync(RutaAgenda(lunes));
        Assert.Contains($"/Consultas/Registrar/{pendiente.Id}", agendaDelMedico);
        Assert.Contains("/Consultas/Ver/", agendaDelMedico);

        foreach (var (rol, cliente) in new[] { ("Recepción", recepcion), ("Administrador", administrador) })
        {
            var agenda = await cliente.GetStringAsync(RutaAgendaDe(medico.MedicoId, lunes));
            Assert.True(agenda.Contains("badge text-bg-success\">Atendida"), $"{rol} debe ver la cita atendida.");
            Assert.False(agenda.Contains("/Consultas/"), $"{rol} no debe ver enlaces a consultas.");
        }
    }

    [Fact]
    public async Task El_enlace_de_Consultas_solo_aparece_en_el_menu_y_el_inicio_del_medico()
    {
        await using var fabrica = db.CrearFabrica();

        foreach (var rol in Roles.Todos)
        {
            var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
            var inicio = await cliente.GetStringAsync("/");

            var tieneEnlace = inicio.Contains("href=\"/Consultas\"");
            Assert.True(tieneEnlace == (rol == Roles.Medico), $"El enlace a Consultas {(tieneEnlace ? "no debería" : "debería")} verse para {rol}.");
        }
    }
}
