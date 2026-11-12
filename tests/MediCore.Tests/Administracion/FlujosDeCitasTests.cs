using System.Globalization;
using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de la Agenda (RF-08, RF-09, RF-12) como los haría una persona con el navegador.
/// Aquí la aplicación usa la hora REAL (no un reloj fijo), así que las citas se programan el próximo lunes (mañana o después).
/// Los textos con acento que vienen de datos o mensajes salen codificados en el HTML (é → &amp;#xE9;): se buscan fragmentos sin acentos.
/// </summary>
public class FlujosDeCitasTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static string Iso(DateOnly dia) => dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Hora(DateOnly dia, int hora, int minuto = 0) => $"{Iso(dia)}T{hora:00}:{minuto:00}";

    private static string Barras(DateOnly dia) => dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DateOnly HoyReal() => DateOnly.FromDateTime(DateTime.Now);

    private static DateOnly ProximoLunes() => CitasDePrueba.ProximoDia(DayOfWeek.Monday);

    private static string RutaCalendario(int medicoId, DateOnly dia) => $"/Citas?medicoId={medicoId}&fecha={Iso(dia)}";

    private static string RutaProgramar(int medicoId, string inicio, string? busqueda = null) =>
        $"/Citas/Programar?medicoId={medicoId}&inicio={inicio}" + (busqueda is null ? string.Empty : $"&busqueda={Uri.EscapeDataString(busqueda)}");

    private static string CeldaDePaciente(string apellidos, string nombre) => $"<td>{apellidos}, {nombre}</td>";

    private static Dictionary<string, string> Campos(int medicoId, string inicio, int pacienteId) =>
        new() { ["medicoId"] = medicoId.ToString(), ["inicio"] = inicio, ["pacienteId"] = pacienteId.ToString() };

    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    /// <summary>Un médico con su cuenta (rol Médico) y un horario de lunes de 08:00 a 12:00.</summary>
    private async Task<(int MedicoId, ApplicationUser Usuario)> CrearMedicoConHorarioAsync(MediCoreFactory fabrica, string nombre)
    {
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Monday, "08:00", "12:00");
        return (medicoId, usuario);
    }

    /// <summary>Envía el formulario de "Programar con este paciente" y sigue la redirección hasta la pantalla que se ve después.</summary>
    private static async Task<(HttpResponseMessage Envio, string Pantalla)> ProgramarYSeguirAsync(
        HttpClient cliente, string rutaDelFormulario, int medicoId, string inicio, int pacienteId)
    {
        var envio = await FormulariosHttp.EnviarAsync(cliente, rutaDelFormulario, "/Citas/Programar", Campos(medicoId, inicio, pacienteId));
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        var pantalla = await cliente.GetStringAsync(envio.Headers.Location!.OriginalString);
        return (envio, pantalla);
    }

    // ---------- Recepción programa ----------

    [Fact]
    public async Task Recepcion_programa_una_cita_en_dos_pasos_y_la_ve_en_el_calendario()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Cita {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();

        // Paso 1: el calendario ofrece "Programar" en las horas libres.
        var calendario = await recepcion.GetStringAsync(RutaCalendario(medicoId, lunes));
        Assert.Contains("badge text-bg-light border\">Libre", calendario);
        Assert.Contains("/Citas/Programar", calendario);

        // Paso 2: ya con médico y hora, se busca y se elige al paciente.
        var rutaPaso2 = RutaProgramar(medicoId, Hora(lunes, 9), apellidos);
        var eleccion = await recepcion.GetStringAsync(rutaPaso2);
        Assert.Contains(CeldaDePaciente(apellidos, "Ana"), eleccion);
        Assert.Contains("Programar con este paciente", eleccion);

        var (envio, tras) = await ProgramarYSeguirAsync(recepcion, rutaPaso2, medicoId, Hora(lunes, 9), paciente.Id);

        Assert.StartsWith("/Citas?", envio.Headers.Location!.OriginalString);
        Assert.Contains($"Cita programada: Ana {apellidos} con Doctora Ruiz, {Barras(lunes)} 09:00.", tras);
        Assert.Contains($"<span class=\"paciente-cita\">Ana {apellidos}</span>", tras);
        Assert.Contains("badge text-bg-primary\">Programada", tras);

        // Quedó guardada con quien la programó y en la auditoría.
        await using var contexto = db.CrearContexto();
        var cita = await contexto.Citas.SingleAsync(c => c.MedicoId == medicoId);
        Assert.Equal(lunes.ToDateTime(new TimeOnly(9, 0)), cita.Inicio);
        Assert.Equal(paciente.Id, cita.PacienteId);
        Assert.Equal(usuarioRecepcion.Id, cita.CreadaPorId);
        Assert.True(await contexto.RegistrosAuditoria.AnyAsync(a =>
            a.Entidad == "Cita" && a.EntidadId == cita.Id.ToString() && a.Accion == "CITA_CREADA" && a.UsuarioId == usuarioRecepcion.Id));
    }

    [Fact]
    public async Task Programar_una_hora_ya_ocupada_vuelve_al_paso_dos_con_el_aviso_y_no_crea_otra_cita()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Ocupada {PacientesDePrueba.MarcaUnica()}";
        var primero = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Primero {PacientesDePrueba.MarcaUnica()}");
        var segundo = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, primero.Id, medicoId, lunes.ToDateTime(new TimeOnly(9, 0)));
        var rutaPaso2 = RutaProgramar(medicoId, Hora(lunes, 9), apellidos);

        var (envio, pantalla) = await ProgramarYSeguirAsync(recepcion, rutaPaso2, medicoId, Hora(lunes, 9), segundo.Id);

        Assert.StartsWith("/Citas/Programar?", envio.Headers.Location!.OriginalString);
        Assert.Contains("ya est", pantalla);
        Assert.Contains("ocupado", pantalla);
        Assert.Contains("Programar con este paciente", pantalla); // sigue en el paso dos, para intentar otra cosa
        await using var contexto = db.CrearContexto();
        Assert.Equal(1, await contexto.Citas.CountAsync(c => c.MedicoId == medicoId));
    }

    [Fact]
    public async Task Programar_fuera_del_horario_muestra_el_aviso_y_no_crea_la_cita()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Tarde {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();

        var (_, pantalla) = await ProgramarYSeguirAsync(
            recepcion, RutaProgramar(medicoId, Hora(lunes, 9), apellidos), medicoId, Hora(lunes, 15), paciente.Id);

        Assert.Contains("fuera del horario", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Citas.AnyAsync(c => c.MedicoId == medicoId));
    }

    [Fact]
    public async Task Programar_en_una_hora_que_no_es_en_punto_ni_y_media_muestra_el_aviso()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Rara {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();

        var (_, pantalla) = await ProgramarYSeguirAsync(
            recepcion, RutaProgramar(medicoId, Hora(lunes, 9), apellidos), medicoId, Hora(lunes, 9, 15), paciente.Id);

        Assert.Contains("en punto o y media", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Citas.AnyAsync(c => c.MedicoId == medicoId));
    }

    [Fact]
    public async Task Programar_en_el_pasado_muestra_el_aviso_y_no_crea_la_cita()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Ayer {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();

        var (_, pantalla) = await ProgramarYSeguirAsync(
            recepcion, RutaProgramar(medicoId, Hora(lunes, 9), apellidos), medicoId, Hora(HoyReal().AddDays(-1), 9), paciente.Id);

        Assert.Contains("No se pueden programar citas", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Citas.AnyAsync(c => c.MedicoId == medicoId));
    }

    [Fact]
    public async Task Programar_para_un_paciente_dado_de_baja_muestra_el_aviso()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var activo = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Activo {PacientesDePrueba.MarcaUnica()}");
        var deBaja = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Baja {PacientesDePrueba.MarcaUnica()}", activo: false);
        var lunes = ProximoLunes();

        // La pantalla de elegir paciente solo ofrece a los activos; un envío directo con un paciente de baja igual se rechaza.
        var (_, pantalla) = await ProgramarYSeguirAsync(
            recepcion, RutaProgramar(medicoId, Hora(lunes, 9), activo.Apellidos), medicoId, Hora(lunes, 9), deBaja.Id);

        Assert.Contains("dado de baja", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Citas.AnyAsync(c => c.MedicoId == medicoId));
    }

    [Fact]
    public async Task La_pantalla_de_elegir_paciente_no_ofrece_pacientes_dados_de_baja()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var marca = PacientesDePrueba.MarcaUnica();
        var activo = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Activo {marca}");
        var deBaja = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Baja {marca}", activo: false);

        var pantalla = await recepcion.GetStringAsync(RutaProgramar(medicoId, Hora(ProximoLunes(), 9), marca));

        Assert.Contains(CeldaDePaciente(activo.Apellidos, "Ana"), pantalla);
        Assert.DoesNotContain(CeldaDePaciente(deBaja.Apellidos, "Ana"), pantalla);
    }

    [Fact]
    public async Task Programar_sin_indicar_la_hora_regresa_al_calendario_y_con_un_medico_inexistente_da_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        AssertRedireccion(await recepcion.GetAsync("/Citas/Programar?medicoId=1"), "/Citas");
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await recepcion.GetAsync(RutaProgramar(int.MaxValue, Hora(ProximoLunes(), 9)))).StatusCode);
    }

    // ---------- Calendario ----------

    [Fact]
    public async Task El_calendario_de_un_dia_sin_horario_lo_explica()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz"); // solo lunes
        var martes = ProximoLunes().AddDays(1);

        var html = await recepcion.GetStringAsync(RutaCalendario(medicoId, martes));

        Assert.Contains("no atiende los martes", html);
        Assert.DoesNotContain("Programar", html);
    }

    [Fact]
    public async Task En_un_dia_que_ya_paso_el_calendario_no_ofrece_programar()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var lunesPasado = HoyReal().AddDays(-1);
        while (lunesPasado.DayOfWeek != DayOfWeek.Monday)
        {
            lunesPasado = lunesPasado.AddDays(-1);
        }

        var html = await recepcion.GetStringAsync(RutaCalendario(medicoId, lunesPasado));

        Assert.Contains("Sin cita", html);
        Assert.DoesNotContain("badge text-bg-light border\">Libre", html);
        Assert.DoesNotContain("Programar", html);
    }

    // ---------- Quién ve qué ----------

    [Fact]
    public async Task Un_medico_solo_ve_su_propia_agenda_aunque_pida_la_de_otro_medico()
    {
        await using var fabrica = db.CrearFabrica();
        var marca = PacientesDePrueba.MarcaUnica();
        var (propioId, propioUsuario) = await CrearMedicoConHorarioAsync(fabrica, $"Doctora Propia {marca}");
        var (ajenoId, _) = await CrearMedicoConHorarioAsync(fabrica, $"Doctor Ajeno {marca}");
        var pacientePropio = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Mio {marca}");
        var pacienteAjeno = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Ajeno {marca}");
        var lunes = ProximoLunes();
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, pacientePropio.Id, propioId, lunes.ToDateTime(new TimeOnly(9, 0)));
        await CitasDePrueba.CrearAsync(db, actorId, pacienteAjeno.Id, ajenoId, lunes.ToDateTime(new TimeOnly(9, 0)));

        var medico = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(medico, propioUsuario.Email!, UsuariosDePrueba.ContrasenaValida);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var propia = await medico.GetStringAsync(RutaCalendario(propioId, lunes));
        var pidiendoLaAjena = await medico.GetStringAsync(RutaCalendario(ajenoId, lunes));

        foreach (var html in new[] { propia, pidiendoLaAjena })
        {
            Assert.Contains($"Doctora Propia {marca}", html);
            Assert.Contains($"Ana Mio {marca}", html);
            Assert.DoesNotContain($"Doctor Ajeno {marca}", html);
            Assert.DoesNotContain($"Ana Ajeno {marca}", html);
            Assert.DoesNotContain("name=\"medicoId\"", html); // no hay selector de médico
            Assert.DoesNotContain("Programar", html);         // el médico consulta, no programa
        }
    }

    [Fact]
    public async Task El_administrador_ve_la_agenda_de_cualquier_medico_pero_no_programa()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var marca = PacientesDePrueba.MarcaUnica();
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, $"Doctora Uno {marca}");
        await CrearMedicoConHorarioAsync(fabrica, $"Doctor Dos {marca}");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Visto {marca}");
        var lunes = ProximoLunes();
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medicoId, lunes.ToDateTime(new TimeOnly(9, 0)));

        var html = await admin.GetStringAsync(RutaCalendario(medicoId, lunes));

        Assert.Contains("name=\"medicoId\"", html);
        Assert.Contains($"Doctor Dos {marca}", html); // el selector ofrece a los demás
        Assert.Contains($"Ana Visto {marca}", html);
        Assert.DoesNotContain("Programar", html);
    }

    [Fact]
    public async Task Un_usuario_medico_sin_perfil_de_medico_ve_el_aviso_en_lugar_de_la_agenda()
    {
        await using var fabrica = db.CrearFabrica();
        var (medico, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Medico);

        var html = await medico.GetStringAsync("/Citas");

        Assert.Contains("no tiene un perfil de", html);
        Assert.DoesNotContain("tabla-agenda", html);
    }

    // ---------- Las bajas bloqueadas se explican en pantalla ----------

    [Fact]
    public async Task Dar_de_baja_a_un_medico_con_citas_a_futuro_se_rechaza_con_aviso_en_la_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (medicoId, usuario) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Con cita {PacientesDePrueba.MarcaUnica()}");
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medicoId, ProximoLunes().ToDateTime(new TimeOnly(9, 0)));
        var rutaLista = $"/Medicos?busqueda={Uri.EscapeDataString(usuario.Email!)}";

        var envio = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = medicoId.ToString(), ["activo"] = "false" });

        AssertRedireccion(envio, "/Medicos");
        var pantalla = await admin.GetStringAsync(rutaLista);
        Assert.Contains("No se puede dar de baja al", pantalla);
        Assert.Contains("1 cita programada a futuro", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.True((await contexto.Medicos.SingleAsync(m => m.Id == medicoId)).Activo);
    }

    [Fact]
    public async Task Dar_de_baja_a_un_paciente_con_citas_a_futuro_se_rechaza_con_aviso_en_la_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Con cita {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medicoId, ProximoLunes().ToDateTime(new TimeOnly(9, 0)));
        var rutaLista = $"/Pacientes?busqueda={Uri.EscapeDataString(apellidos)}";

        var envio = await FormulariosHttp.EnviarAsync(
            recepcion, rutaLista, "/Pacientes/CambiarEstado",
            new Dictionary<string, string> { ["id"] = paciente.Id.ToString(), ["activo"] = "false" });

        AssertRedireccion(envio, "/Pacientes");
        var pantalla = await recepcion.GetStringAsync(rutaLista);
        Assert.Contains("No se puede dar de baja al paciente", pantalla);
        Assert.Contains("1 cita programada a futuro", pantalla);
        await using var contexto = db.CrearContexto();
        Assert.True((await contexto.Pacientes.SingleAsync(p => p.Id == paciente.Id)).Activo);
    }

    [Fact]
    public async Task Eliminar_un_bloque_de_horario_con_citas_a_futuro_se_rechaza_con_aviso_en_la_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Con cita {PacientesDePrueba.MarcaUnica()}");
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medicoId, ProximoLunes().ToDateTime(new TimeOnly(9, 0)));
        var rutaHorario = $"/Medicos/Horarios/{medicoId}";
        await using var contexto = db.CrearContexto();
        var bloqueId = (await contexto.HorariosMedico.SingleAsync(h => h.MedicoId == medicoId)).Id;

        var envio = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/EliminarHorario",
            new Dictionary<string, string> { ["medicoId"] = medicoId.ToString(), ["bloqueId"] = bloqueId.ToString() });

        AssertRedireccion(envio, rutaHorario);
        var pantalla = await admin.GetStringAsync(rutaHorario);
        Assert.Contains("No se puede eliminar el bloque", pantalla);
        Assert.Contains("1 cita programada a futuro", pantalla);
        Assert.True(await contexto.HorariosMedico.AnyAsync(h => h.Id == bloqueId));
    }
}
