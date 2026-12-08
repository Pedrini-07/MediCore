using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// T-51: el médico abre una consulta ya registrada y desde ahí edita, agrega y retira diagnósticos (el CRUD que pidió el profesor), como lo haría
/// con el navegador. Se comprueba lo que se ve (botones, avisos, la lista de retirados), lo que se guarda, y que un médico no pueda tocar los
/// diagnósticos de otro (RF-16) ni enviar formularios sin el token antifalsificación.
/// La aplicación usa la hora REAL, así que las citas se ponen el lunes pasado (ya pasó). Los textos con acento que salen de datos o avisos
/// vienen codificados en el HTML (é → &amp;#xE9;): se buscan fragmentos sin acentos.
/// </summary>
public class FlujosDeDiagnosticosTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static DateTime LunesPasadoA(int hora)
    {
        var dia = DateOnly.FromDateTime(DateTime.Now).AddDays(-1);
        while (dia.DayOfWeek != DayOfWeek.Monday)
        {
            dia = dia.AddDays(-1);
        }

        return dia.ToDateTime(new TimeOnly(hora, 0));
    }

    private sealed record MedicoConSesion(HttpClient Cliente, ApplicationUser Usuario, int MedicoId);

    /// <summary>Una consulta ya registrada: de qué médico es, cuál es su id y cuál es el apellido (único) de su paciente.</summary>
    private sealed record ConsultaCreada(MedicoConSesion Medico, int ConsultaId, string Apellidos);

    private async Task<MedicoConSesion> CrearMedicoAsync(MediCoreFactory fabrica, string nombre)
    {
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre);

        var cliente = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, usuario.Email!, UsuariosDePrueba.ContrasenaValida);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        return new MedicoConSesion(cliente, usuario, medicoId);
    }

    /// <summary>El médico registra una consulta por la pantalla de siempre, con los diagnósticos indicados (en ese orden).</summary>
    private async Task<ConsultaCreada> RegistrarConsultaAsync(MediCoreFactory fabrica, MedicoConSesion medico, params string[] diagnosticos)
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var apellidos = $"Dx {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos, nacimiento: new DateOnly(1985, 3, 2));
        var cita = await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medico.MedicoId, LunesPasadoA(9));

        var ruta = $"/Consultas/Registrar/{cita.Id}";
        var campos = new List<KeyValuePair<string, string>> { new("Notas", "Notas de la consulta") };
        campos.AddRange(diagnosticos.Select(d => new KeyValuePair<string, string>("Diagnosticos", d)));
        var envio = await FormulariosHttp.EnviarAsync(medico.Cliente, ruta, ruta, campos);
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        await using var contexto = db.CrearContexto();
        var consultaId = await contexto.Consultas.AsNoTracking().Where(c => c.CitaId == cita.Id).Select(c => c.Id).SingleAsync();
        return new ConsultaCreada(medico, consultaId, apellidos);
    }

    private async Task<List<Diagnostico>> DiagnosticosAsync(int consultaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Diagnosticos.AsNoTracking().Where(d => d.ConsultaId == consultaId).OrderBy(d => d.Id).ToListAsync();
    }

    private async Task<string[]> ActivosAsync(int consultaId) =>
        (await DiagnosticosAsync(consultaId)).Where(d => d.Activo).Select(d => d.Descripcion).ToArray();

    private async Task<int> IdDeAsync(int consultaId, string texto) =>
        (await DiagnosticosAsync(consultaId)).First(d => d.Descripcion == texto).Id;

    private static string RutaVer(int consultaId) => $"/Consultas/Ver/{consultaId}";

    private static Task<HttpResponseMessage> EditarAsync(ConsultaCreada c, int diagnosticoId, string texto)
    {
        var ruta = $"/Consultas/EditarDiagnostico/{diagnosticoId}";
        return FormulariosHttp.EnviarAsync(c.Medico.Cliente, ruta, ruta, new Dictionary<string, string> { ["Descripcion"] = texto });
    }

    private static Task<HttpResponseMessage> AgregarAsync(ConsultaCreada c, string texto) =>
        FormulariosHttp.EnviarAsync(
            c.Medico.Cliente, RutaVer(c.ConsultaId), $"/Consultas/AgregarDiagnostico/{c.ConsultaId}",
            new Dictionary<string, string> { ["descripcion"] = texto });

    private static Task<HttpResponseMessage> RetirarAsync(ConsultaCreada c, int diagnosticoId) =>
        FormulariosHttp.EnviarAsync(
            c.Medico.Cliente, RutaVer(c.ConsultaId), $"/Consultas/RetirarDiagnostico/{diagnosticoId}", new Dictionary<string, string>());

    /// <summary>Sigue la redirección de una respuesta y devuelve la página a la que llegó (donde se ve el aviso de una sola vez).</summary>
    private static async Task<string> SeguirAsync(HttpClient cliente, HttpResponseMessage respuesta)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        return await cliente.GetStringAsync(respuesta.Headers.Location!.OriginalString);
    }

    // ---------- El recorrido completo ----------

    [Fact]
    public async Task El_medico_edita_agrega_y_retira_diagnosticos_desde_la_pantalla_de_la_consulta()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Gastritis", "Reflujo");
        var idGastritis = await IdDeAsync(c.ConsultaId, "Gastritis");
        var idReflujo = await IdDeAsync(c.ConsultaId, "Reflujo");

        // La pantalla ofrece editar y retirar cada diagnóstico, y agregar otro.
        var ver = await medico.Cliente.GetStringAsync(RutaVer(c.ConsultaId));
        Assert.Contains($"/Consultas/EditarDiagnostico/{idGastritis}", ver);
        Assert.Contains($"/Consultas/EditarDiagnostico/{idReflujo}", ver);
        Assert.Contains($"/Consultas/RetirarDiagnostico/{idGastritis}", ver);
        Assert.Contains($"/Consultas/RetirarDiagnostico/{idReflujo}", ver);
        Assert.Contains($"/Consultas/AgregarDiagnostico/{c.ConsultaId}", ver);
        Assert.DoesNotContain("diagnosticos-retirados", ver); // todavía no hay retirados

        // Editar: la pantalla trae el texto actual, y al guardar se vuelve a la consulta con el aviso.
        var pantallaDeEdicion = await medico.Cliente.GetStringAsync($"/Consultas/EditarDiagnostico/{idGastritis}");
        Assert.Contains("value=\"Gastritis\"", pantallaDeEdicion);
        Assert.Contains(c.Apellidos, pantallaDeEdicion);

        var editado = await EditarAsync(c, idGastritis, "Gastritis crónica");
        Assert.Equal(RutaVer(c.ConsultaId), editado.Headers.Location!.OriginalString);
        var tras = await SeguirAsync(medico.Cliente, editado);
        Assert.Contains("actualizado.", tras);
        Assert.Contains("Gastritis cr", tras);
        Assert.Equal(new[] { "Gastritis crónica", "Reflujo" }, await ActivosAsync(c.ConsultaId));

        // Agregar.
        var agregado = await AgregarAsync(c, "Hipertensión");
        var trasAgregar = await SeguirAsync(medico.Cliente, agregado);
        Assert.Contains("agregado.", trasAgregar);
        Assert.Equal(new[] { "Gastritis crónica", "Reflujo", "Hipertensión" }, await ActivosAsync(c.ConsultaId));

        // Retirar: sale de la lista activa y aparece aparte, tachado, sin botones.
        var retirado = await RetirarAsync(c, idReflujo);
        var trasRetirar = await SeguirAsync(medico.Cliente, retirado);
        Assert.Contains("retirado. Se conserva en", trasRetirar);
        Assert.Contains("diagnosticos-retirados", trasRetirar);
        Assert.Contains("retirados (1)", trasRetirar);
        Assert.Contains("<s>Reflujo</s>", trasRetirar);
        Assert.DoesNotContain($"/Consultas/EditarDiagnostico/{idReflujo}", trasRetirar);
        Assert.DoesNotContain($"/Consultas/RetirarDiagnostico/{idReflujo}", trasRetirar);
        Assert.Equal(new[] { "Gastritis crónica", "Hipertensión" }, await ActivosAsync(c.ConsultaId));
        Assert.Equal(3, (await DiagnosticosAsync(c.ConsultaId)).Count); // el retirado sigue guardado

        // "Mis consultas" solo muestra los activos.
        var lista = await medico.Cliente.GetStringAsync("/Consultas");
        Assert.Contains("Gastritis cr", lista);
        Assert.DoesNotContain("Reflujo", lista);
    }

    [Fact]
    public async Task Los_avisos_aparecen_una_sola_vez()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");

        var tras = await SeguirAsync(medico.Cliente, await AgregarAsync(c, "Dx 3"));
        Assert.Contains("agregado.", tras);

        var otraVez = await medico.Cliente.GetStringAsync(RutaVer(c.ConsultaId));
        Assert.DoesNotContain("agregado.", otraVez);
    }

    // ---------- Textos que no se aceptan ----------

    [Fact]
    public async Task Editar_con_un_texto_invalido_vuelve_al_formulario_con_el_aviso_y_conserva_lo_escrito()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");

        // Vacío: lo avisa el formulario (campo obligatorio).
        var vacio = await EditarAsync(c, id, "   ");
        Assert.Equal(HttpStatusCode.OK, vacio.StatusCode);
        Assert.Contains("Escribe el diagn", await vacio.Content.ReadAsStringAsync());

        // Repetido (sin distinguir mayúsculas): lo avisa el servicio y se conserva lo que se escribió.
        var repetido = await EditarAsync(c, id, "dx 2");
        var html = await repetido.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Contains("ya tiene el diagn", html);
        Assert.Contains("value=\"dx 2\"", html);

        // Demasiado largo.
        var largo = await EditarAsync(c, id, new string('d', 201));
        Assert.Equal(HttpStatusCode.OK, largo.StatusCode);
        Assert.Contains("200 caracteres", await largo.Content.ReadAsStringAsync());

        Assert.Equal(new[] { "Dx 1", "Dx 2" }, await ActivosAsync(c.ConsultaId));
    }

    [Fact]
    public async Task Agregar_un_texto_repetido_o_vacio_regresa_a_la_consulta_con_el_aviso_de_error()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");

        var repetido = await SeguirAsync(medico.Cliente, await AgregarAsync(c, "DX 1"));
        Assert.Contains("ya tiene el diagn", repetido);

        var vacio = await SeguirAsync(medico.Cliente, await AgregarAsync(c, "  "));
        Assert.Contains("Escribe el diagn", vacio);

        Assert.Equal(new[] { "Dx 1", "Dx 2" }, await ActivosAsync(c.ConsultaId));
    }

    [Fact]
    public async Task Los_diagnosticos_con_html_se_muestran_como_texto_tambien_al_editar_y_agregar()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");

        await EditarAsync(c, id, "<script>alert('x')</script>");
        await AgregarAsync(c, "<img src=x onerror=alert(1)>");

        var ver = await medico.Cliente.GetStringAsync(RutaVer(c.ConsultaId));
        var edicion = await medico.Cliente.GetStringAsync($"/Consultas/EditarDiagnostico/{id}");

        foreach (var pagina in new[] { ver, edicion })
        {
            Assert.DoesNotContain("<script>alert", pagina);
            Assert.DoesNotContain("<img src=x", pagina);
        }

        Assert.Contains("&lt;script&gt;", ver);
        Assert.Contains("&lt;img src", ver);
    }

    // ---------- Las reglas se ven en la pantalla ----------

    [Fact]
    public async Task Con_un_solo_diagnostico_activo_no_se_ofrece_retirarlo_y_si_se_intenta_se_explica()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Único");
        var id = await IdDeAsync(c.ConsultaId, "Único");

        var ver = await medico.Cliente.GetStringAsync(RutaVer(c.ConsultaId));
        Assert.Contains($"/Consultas/EditarDiagnostico/{id}", ver); // editar sí
        Assert.DoesNotContain("/Consultas/RetirarDiagnostico/", ver); // retirar no

        // Aunque alguien envíe el formulario a mano, no se retira.
        var tras = await SeguirAsync(medico.Cliente, await RetirarAsync(c, id));
        Assert.Contains("necesita al menos un diagn", tras);
        Assert.Equal(new[] { "Único" }, await ActivosAsync(c.ConsultaId));
    }

    [Fact]
    public async Task Al_llegar_a_diez_diagnosticos_se_quita_el_formulario_de_agregar_y_se_explica()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var diez = Enumerable.Range(1, 10).Select(i => $"Dx {i}").ToArray();
        var c = await RegistrarConsultaAsync(fabrica, medico, diez);

        var ver = await medico.Cliente.GetStringAsync(RutaVer(c.ConsultaId));
        Assert.DoesNotContain($"/Consultas/AgregarDiagnostico/{c.ConsultaId}", ver);
        Assert.Contains("Retira alguno para poder agregar otro", ver);

        // Enviar a mano el formulario tampoco deja pasar de diez.
        var intento = await SeguirAsync(medico.Cliente, await AgregarAsync(c, "Dx 11"));
        Assert.Contains("admite como m", intento);
        Assert.Equal(10, (await ActivosAsync(c.ConsultaId)).Length);
    }

    [Fact]
    public async Task Un_diagnostico_retirado_ya_no_se_puede_editar_y_se_vuelve_a_la_consulta_con_el_motivo()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");
        await RetirarAsync(c, id);

        var abrir = await medico.Cliente.GetAsync($"/Consultas/EditarDiagnostico/{id}");
        var tras = await SeguirAsync(medico.Cliente, abrir);
        Assert.Contains("ya fue retirado", tras);

        // La pantalla de edición de un retirado ya no se abre (redirige), así que el token se toma de la pantalla de la consulta,
        // como lo haría alguien que envía el formulario a mano.
        var enviar = await FormulariosHttp.EnviarAsync(
            medico.Cliente, RutaVer(c.ConsultaId), $"/Consultas/EditarDiagnostico/{id}", new Dictionary<string, string> { ["Descripcion"] = "Cambio imposible" });
        var trasEnviar = await SeguirAsync(medico.Cliente, enviar);
        Assert.Contains("ya fue retirado", trasEnviar);
        Assert.Equal("Dx 2", (await DiagnosticosAsync(c.ConsultaId)).Single(d => d.Id == id).Descripcion);
    }

    [Fact]
    public async Task Retirar_dos_veces_con_el_mismo_formulario_no_falla_ni_duplica_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2", "Dx 3");
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        // Un doble clic: el mismo formulario (con el mismo token) llega dos veces.
        var ruta = $"/Consultas/RetirarDiagnostico/{id}";
        var token = await FormulariosHttp.ObtenerTokenAsync(medico.Cliente, RutaVer(c.ConsultaId));
        var campos = new[] { new KeyValuePair<string, string>("__RequestVerificationToken", token) };

        var primero = await medico.Cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));
        var segundo = await medico.Cliente.PostAsync(ruta, new FormUrlEncodedContent(campos));

        Assert.Equal(HttpStatusCode.Redirect, primero.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, segundo.StatusCode);
        Assert.Equal(new[] { "Dx 1", "Dx 3" }, await ActivosAsync(c.ConsultaId));
    }

    // ---------- Cada médico solo ve lo suyo (RF-16) ----------

    [Fact]
    public async Task Otro_medico_no_puede_ver_editar_agregar_ni_retirar_diagnosticos_de_una_consulta_ajena()
    {
        await using var fabrica = db.CrearFabrica();
        var dueno = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var intruso = await CrearMedicoAsync(fabrica, "Doctor Ruiz");
        var ajena = await RegistrarConsultaAsync(fabrica, dueno, "Dx 1", "Dx 2");
        var propia = await RegistrarConsultaAsync(fabrica, intruso, "Dx propio 1", "Dx propio 2"); // de aquí sale un token válido para el intruso
        var id = await IdDeAsync(ajena.ConsultaId, "Dx 1");
        var token = await FormulariosHttp.ObtenerTokenAsync(intruso.Cliente, RutaVer(propia.ConsultaId));

        static FormUrlEncodedContent Con(string token, params KeyValuePair<string, string>[] campos) =>
            new(campos.Append(new KeyValuePair<string, string>("__RequestVerificationToken", token)));

        // Ver la consulta y abrir el formulario de edición: como si no existieran.
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync(RutaVer(ajena.ConsultaId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync($"/Consultas/EditarDiagnostico/{id}")).StatusCode);

        // Y los tres envíos, igual.
        var editar = await intruso.Cliente.PostAsync(
            $"/Consultas/EditarDiagnostico/{id}", Con(token, new KeyValuePair<string, string>("Descripcion", "Cambiado por el intruso")));
        var agregar = await intruso.Cliente.PostAsync(
            $"/Consultas/AgregarDiagnostico/{ajena.ConsultaId}", Con(token, new KeyValuePair<string, string>("descripcion", "Dx del intruso")));
        var retirar = await intruso.Cliente.PostAsync($"/Consultas/RetirarDiagnostico/{id}", Con(token));

        Assert.Equal(HttpStatusCode.NotFound, editar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, agregar.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, retirar.StatusCode);
        Assert.Equal(new[] { "Dx 1", "Dx 2" }, await ActivosAsync(ajena.ConsultaId));
        Assert.Equal(2, (await DiagnosticosAsync(ajena.ConsultaId)).Count);

        // Un id que no existe da lo mismo que uno ajeno: no se puede averiguar qué consultas existen.
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.Cliente.GetAsync($"/Consultas/EditarDiagnostico/{int.MaxValue}")).StatusCode);
    }

    // ---------- Seguridad de los formularios ----------

    [Fact]
    public async Task Los_envios_sin_token_antifalsificacion_se_rechazan_y_no_cambian_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");

        var editar = await medico.Cliente.PostAsync(
            $"/Consultas/EditarDiagnostico/{id}", new FormUrlEncodedContent([new KeyValuePair<string, string>("Descripcion", "Sin token")]));
        var agregar = await medico.Cliente.PostAsync(
            $"/Consultas/AgregarDiagnostico/{c.ConsultaId}", new FormUrlEncodedContent([new KeyValuePair<string, string>("descripcion", "Sin token")]));
        var retirar = await medico.Cliente.PostAsync($"/Consultas/RetirarDiagnostico/{id}", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, editar.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, agregar.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, retirar.StatusCode);
        Assert.Equal(new[] { "Dx 1", "Dx 2" }, await ActivosAsync(c.ConsultaId));
    }

    // ---------- Los demás roles ----------

    [Fact]
    public async Task Los_demas_roles_no_ven_los_botones_porque_no_pueden_abrir_la_consulta()
    {
        await using var fabrica = db.CrearFabrica();
        var medico = await CrearMedicoAsync(fabrica, "Doctora Lopez");
        var c = await RegistrarConsultaAsync(fabrica, medico, "Dx 1", "Dx 2");
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");

        foreach (var rol in new[] { Roles.Administrador, Roles.Recepcion, Roles.Enfermeria, Roles.Farmacia, Roles.Direccion })
        {
            var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

            var pantalla = await cliente.GetAsync($"/Consultas/EditarDiagnostico/{id}");
            var envio = await cliente.PostAsync($"/Consultas/RetirarDiagnostico/{id}", new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir la edición de un diagnóstico, pero recibió {(int)pantalla.StatusCode}.");
            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder retirar un diagnóstico, pero recibió {(int)envio.StatusCode}.");
        }

        Assert.Equal(new[] { "Dx 1", "Dx 2" }, await ActivosAsync(c.ConsultaId));
    }

    private static bool EsAccesoDenegado(HttpResponseMessage respuesta) =>
        respuesta.StatusCode == HttpStatusCode.Redirect
        && respuesta.Headers.Location!.OriginalString.Contains("/Account/AccessDenied");
}
