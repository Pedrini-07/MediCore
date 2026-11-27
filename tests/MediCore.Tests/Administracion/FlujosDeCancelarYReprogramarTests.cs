using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de cancelar y reprogramar (RF-11), los avisos al médico (RF-13) y su bandeja (RF-30 mínima), como los haría una
/// persona con el navegador. La aplicación usa la hora REAL, así que las citas se ponen el próximo lunes (mañana o después).
/// Los textos con acento que vienen de datos o mensajes salen codificados en el HTML (é → &amp;#xE9;): se buscan fragmentos sin acentos.
/// </summary>
public partial class FlujosDeCancelarYReprogramarTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [GeneratedRegex("name=\"version\" value=\"([^\"]+)\"")]
    private static partial Regex PatronDeLaVersion();

    private static string Iso(DateOnly dia) => dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Hora(DateOnly dia, int hora, int minuto = 0) => $"{Iso(dia)}T{hora:00}:{minuto:00}";

    private static string Barras(DateOnly dia) => dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DateTime A(DateOnly dia, int hora, int minuto = 0) => dia.ToDateTime(new TimeOnly(hora, minuto));

    private static DateOnly ProximoLunes() => CitasDePrueba.ProximoDia(DayOfWeek.Monday);

    private static string RutaCalendario(int medicoId, DateOnly dia) => $"/Citas?medicoId={medicoId}&fecha={Iso(dia)}";

    /// <summary>La huella tal como la lee el navegador: el HTML la trae codificada (por ejemplo "=" como "&amp;#x3D;") y se decodifica al enviarla.</summary>
    private static string VersionDePantalla(string html)
    {
        var coincidencia = PatronDeLaVersion().Match(html);
        Assert.True(coincidencia.Success, "La pantalla no trae la huella (version) de la cita.");
        return WebUtility.HtmlDecode(coincidencia.Groups[1].Value);
    }

    private async Task<(int MedicoId, ApplicationUser Usuario)> CrearMedicoConHorarioAsync(MediCoreFactory fabrica, string nombre)
    {
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Monday, "08:00", "12:00");
        return (medicoId, usuario);
    }

    private static async Task<HttpClient> IniciarSesionComoMedicoAsync(MediCoreFactory fabrica, ApplicationUser usuario)
    {
        var cliente = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, usuario.Email!, UsuariosDePrueba.ContrasenaValida);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return cliente;
    }

    /// <summary>Abre la pantalla de confirmar, envía el formulario y sigue la redirección hasta la pantalla que se ve después.</summary>
    private static async Task<(HttpResponseMessage Envio, string Pantalla)> CancelarYSeguirAsync(HttpClient cliente, int citaId)
    {
        var ruta = $"/Citas/Cancelar/{citaId}";
        var version = VersionDePantalla(await cliente.GetStringAsync(ruta));

        var envio = await FormulariosHttp.EnviarAsync(cliente, ruta, ruta, new Dictionary<string, string> { ["version"] = version });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        return (envio, await cliente.GetStringAsync(envio.Headers.Location!.OriginalString));
    }

    private async Task<Cita> CitaAsync(string actorId, int pacienteId, int medicoId, DateTime inicio, EstadoCita estado = EstadoCita.Programada) =>
        await CitasDePrueba.CrearAsync(db, actorId, pacienteId, medicoId, inicio, estado);

    // ---------- Cancelar ----------

    [Fact]
    public async Task Recepcion_cancela_una_cita_desde_la_pantalla_de_confirmacion()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Cancelar {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));

        // El calendario ofrece los dos botones en una cita programada que todavía no empieza.
        var calendario = await recepcion.GetStringAsync(RutaCalendario(medicoId, lunes));
        Assert.Contains($"/Citas/Cancelar/{cita.Id}", calendario);
        Assert.Contains($"/Citas/Reprogramar/{cita.Id}", calendario);

        // Antes de cancelar se piden los datos para confirmar.
        var confirmacion = await recepcion.GetStringAsync($"/Citas/Cancelar/{cita.Id}");
        Assert.Contains("Cancelar cita", confirmacion);
        Assert.Contains($"Ana {apellidos}", confirmacion);
        Assert.Contains("Doctora Ruiz", confirmacion);
        Assert.Contains("cancelar la cita", confirmacion);
        Assert.Contains("No, conservarla", confirmacion);

        var (envio, tras) = await CancelarYSeguirAsync(recepcion, cita.Id);

        Assert.StartsWith("/Citas?", envio.Headers.Location!.OriginalString);
        Assert.Contains($"Cita cancelada: Ana {apellidos} con Doctora Ruiz, {Barras(lunes)} 09:00.", tras);
        Assert.DoesNotContain($"<span class=\"paciente-cita\">Ana {apellidos}</span>", tras);
        Assert.Contains("badge text-bg-light border\">Libre", tras); // el horario quedó libre

        await using var contexto = db.CrearContexto();
        Assert.Equal(EstadoCita.Cancelada, (await contexto.Citas.SingleAsync(c => c.Id == cita.Id)).Estado);
        Assert.True(await contexto.RegistrosAuditoria.AnyAsync(a =>
            a.Entidad == "Cita" && a.EntidadId == cita.Id.ToString() && a.Accion == "CITA_CANCELADA" && a.UsuarioId == usuarioRecepcion.Id));
    }

    [Fact]
    public async Task Cancelar_con_una_pantalla_vieja_avisa_que_la_cita_cambio_y_no_la_cancela()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Vieja {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));

        // La persona abre la confirmación... y mientras decide, alguien más mueve la cita.
        var ruta = $"/Citas/Cancelar/{cita.Id}";
        var versionQueVio = VersionDePantalla(await recepcion.GetStringAsync(ruta));
        using (var alcance = fabrica.Services.CreateScope())
        {
            var movida = await alcance.ServiceProvider.GetRequiredService<ICitaService>()
                .ReprogramarAsync(cita.Id, A(lunes, 10), versionQueVio, usuarioRecepcion.Id);
            Assert.True(movida.Exito, movida.Error);
        }

        var envio = await FormulariosHttp.EnviarAsync(recepcion, ruta, ruta, new Dictionary<string, string> { ["version"] = versionQueVio });
        var tras = await recepcion.GetStringAsync(envio.Headers.Location!.OriginalString);

        Assert.Contains("mientras la revisabas", tras);
        await using var contexto = db.CrearContexto();
        var guardada = await contexto.Citas.SingleAsync(c => c.Id == cita.Id);
        Assert.Equal(EstadoCita.Programada, guardada.Estado);
        Assert.Equal(A(lunes, 10), guardada.Inicio);
    }

    [Fact]
    public async Task Una_cita_cancelada_o_pasada_no_se_puede_cancelar_ni_reprogramar_desde_la_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Cerrada {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cancelada = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9), EstadoCita.Cancelada);
        var pasada = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, DateTime.Now.AddDays(-3).Date.AddHours(9));

        foreach (var (cita, fragmento) in new[] { (cancelada, "ya estaba cancelada"), (pasada, "ya pas") })
        {
            foreach (var accion in new[] { "Cancelar", "Reprogramar" })
            {
                // No hay pantalla que mostrar: se regresa al calendario con la explicación.
                var respuesta = await recepcion.GetAsync($"/Citas/{accion}/{cita.Id}");
                Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
                Assert.StartsWith("/Citas?", respuesta.Headers.Location!.OriginalString);

                var pantalla = await recepcion.GetStringAsync(respuesta.Headers.Location.OriginalString);
                Assert.Contains(fragmento, pantalla);
            }
        }
    }

    [Fact]
    public async Task El_calendario_no_ofrece_cancelar_ni_reprogramar_en_citas_que_ya_pasaron()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Antigua {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunesPasado = DateOnly.FromDateTime(DateTime.Now).AddDays(-1);
        while (lunesPasado.DayOfWeek != DayOfWeek.Monday)
        {
            lunesPasado = lunesPasado.AddDays(-1);
        }

        await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunesPasado, 9));

        var html = await recepcion.GetStringAsync(RutaCalendario(medicoId, lunesPasado));

        Assert.Contains($"Ana {apellidos}", html);
        Assert.DoesNotContain("/Citas/Cancelar/", html);
        Assert.DoesNotContain("/Citas/Reprogramar/", html);
    }

    [Fact]
    public async Task Cancelar_o_reprogramar_una_cita_que_no_existe_da_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        Assert.Equal(HttpStatusCode.NotFound, (await recepcion.GetAsync($"/Citas/Cancelar/{int.MaxValue}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await recepcion.GetAsync($"/Citas/Reprogramar/{int.MaxValue}")).StatusCode);
    }

    // ---------- Reprogramar ----------

    [Fact]
    public async Task Recepcion_reprograma_una_cita_eligiendo_otro_horario_y_el_medico_recibe_el_aviso()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, usuarioMedico) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Mover {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));

        var ruta = $"/Citas/Reprogramar/{cita.Id}";
        var pantalla = await recepcion.GetStringAsync(ruta);
        Assert.Contains("Reprogramar cita", pantalla);
        Assert.Contains($"Ana {apellidos}", pantalla);
        Assert.Contains("Horario actual", pantalla);
        Assert.Contains("Mover a esta hora", pantalla);
        Assert.Contains($"name=\"nuevoInicio\" value=\"{Hora(lunes, 10, 30)}\"", pantalla);

        var envio = await FormulariosHttp.EnviarAsync(recepcion, ruta, ruta, new Dictionary<string, string>
        {
            ["nuevoInicio"] = Hora(lunes, 10, 30),
            ["version"] = VersionDePantalla(pantalla),
        });

        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        Assert.StartsWith("/Citas?", envio.Headers.Location!.OriginalString);
        var tras = await recepcion.GetStringAsync(envio.Headers.Location.OriginalString);
        Assert.Contains($"Cita reprogramada: Ana {apellidos} con Doctora Ruiz, de {Barras(lunes)} 09:00 a {Barras(lunes)} 10:30.", tras);
        Assert.Contains($"<span class=\"paciente-cita\">Ana {apellidos}</span>", tras);

        await using var contexto = db.CrearContexto();
        var guardada = await contexto.Citas.SingleAsync(c => c.MedicoId == medicoId); // sigue siendo UNA cita
        Assert.Equal(cita.Id, guardada.Id);
        Assert.Equal(A(lunes, 10, 30), guardada.Inicio);
        Assert.True(await contexto.RegistrosAuditoria.AnyAsync(a =>
            a.EntidadId == cita.Id.ToString() && a.Accion == "CITA_REPROGRAMADA" && a.UsuarioId == usuarioRecepcion.Id));

        // El médico lo ve en su bandeja.
        var medico = await IniciarSesionComoMedicoAsync(fabrica, usuarioMedico);
        var bandeja = await medico.GetStringAsync("/Notificaciones");
        Assert.Contains("Se reprogram", bandeja);
        Assert.Contains($"la cita de Ana {apellidos}", bandeja);
        Assert.Contains($"{Barras(lunes)} 09:00", bandeja);
        Assert.Contains($"{Barras(lunes)} 10:30", bandeja);
    }

    [Fact]
    public async Task Reprogramar_a_una_hora_ocupada_vuelve_a_elegir_con_el_aviso_y_no_mueve_la_cita()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Ocupada {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));
        await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 10, 30));

        var ruta = $"/Citas/Reprogramar/{cita.Id}";
        var version = VersionDePantalla(await recepcion.GetStringAsync(ruta));
        var envio = await FormulariosHttp.EnviarAsync(recepcion, ruta, ruta, new Dictionary<string, string>
        {
            ["nuevoInicio"] = Hora(lunes, 10, 30),
            ["version"] = version,
        });

        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        Assert.StartsWith(ruta, envio.Headers.Location!.OriginalString);
        var tras = await recepcion.GetStringAsync(envio.Headers.Location.OriginalString);
        Assert.Contains("ya est", tras);
        Assert.Contains("ocupado", tras);
        Assert.Contains("badge text-bg-primary\">Ocupado", tras);
        Assert.Contains("Mover a esta hora", tras); // se puede elegir otra hora

        await using var contexto = db.CrearContexto();
        Assert.Equal(A(lunes, 9), (await contexto.Citas.SingleAsync(c => c.Id == cita.Id)).Inicio);
    }

    [Fact]
    public async Task Reprogramar_navega_entre_dias_y_explica_cuando_el_medico_no_atiende()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, _) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz"); // solo lunes
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Dias {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));

        var martes = await recepcion.GetStringAsync($"/Citas/Reprogramar/{cita.Id}?fecha={Iso(lunes.AddDays(1))}");

        Assert.Contains("no atiende los martes", martes);
        Assert.DoesNotContain("Mover a esta hora", martes);
    }

    [Fact]
    public async Task Con_el_medico_de_baja_se_ve_el_calendario_pero_no_se_ofrece_mover()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, "Doctor De Baja", activo: false);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Monday, "08:00", "12:00");
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Baja {PacientesDePrueba.MarcaUnica()}");
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));

        var pantalla = await recepcion.GetStringAsync($"/Citas/Reprogramar/{cita.Id}");

        Assert.Contains("no puede recibir citas", pantalla);
        Assert.DoesNotContain("Mover a esta hora", pantalla);

        // Cancelar sigue siendo posible: es la salida para poder dar de baja al médico.
        var (_, tras) = await CancelarYSeguirAsync(recepcion, cita.Id);
        Assert.Contains("Cita cancelada", tras);
    }

    // ---------- Quién ve qué ----------

    [Fact]
    public async Task Administrador_y_medico_ven_la_cita_pero_no_los_botones_de_cancelar_ni_reprogramar()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (medicoId, usuarioMedico) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Solo mirar {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        await CitaAsync(actorId, paciente.Id, medicoId, A(lunes, 9));
        var medico = await IniciarSesionComoMedicoAsync(fabrica, usuarioMedico);

        foreach (var cliente in new[] { admin, medico })
        {
            var html = await cliente.GetStringAsync(RutaCalendario(medicoId, lunes));

            Assert.Contains($"Ana {apellidos}", html);
            Assert.DoesNotContain("Cancelar", html);
            Assert.DoesNotContain("Reprogramar", html);
        }
    }

    // ---------- Notificaciones: avisos y bandeja ----------

    [Fact]
    public async Task El_medico_ve_el_contador_y_el_aviso_de_una_cancelacion_y_al_leerlo_el_contador_desaparece()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, usuarioRecepcion) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, usuarioMedico) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Aviso {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var cita = await CitaAsync(usuarioRecepcion.Id, paciente.Id, medicoId, A(lunes, 9));
        await CancelarYSeguirAsync(recepcion, cita.Id);

        var medico = await IniciarSesionComoMedicoAsync(fabrica, usuarioMedico);

        // El menú muestra cuántas tiene sin leer.
        var inicio = await medico.GetStringAsync("/");
        Assert.Contains("<span class=\"contador-menu\">1<span class=\"visually-hidden\"> sin leer</span></span>", inicio);

        // La bandeja la muestra como nueva, con quién y cuándo.
        var bandeja = await medico.GetStringAsync("/Notificaciones");
        Assert.Contains("Se cancel", bandeja);
        Assert.Contains($"la cita de Ana {apellidos}", bandeja);
        Assert.Contains($"{Barras(lunes)} 09:00", bandeja);
        Assert.Contains("Nueva</span>", bandeja);

        await using var contexto = db.CrearContexto();
        var notificacion = await contexto.Notificaciones.SingleAsync(n => n.UsuarioDestinoId == usuarioMedico.Id);
        Assert.Equal("CITA_CANCELADA", notificacion.Tipo);

        // Al marcarla como leída, deja de contar y de verse como nueva.
        var envio = await FormulariosHttp.EnviarAsync(medico, "/Notificaciones", "/Notificaciones/MarcarLeida", new Dictionary<string, string>
        {
            ["id"] = notificacion.Id.ToString(),
            ["soloSinLeer"] = "false",
            ["pagina"] = "1",
        });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        var despues = await medico.GetStringAsync(envio.Headers.Location!.OriginalString);
        Assert.DoesNotContain("Nueva</span>", despues);
        Assert.DoesNotContain("Marcar como le", despues);
        Assert.DoesNotContain("contador-menu", await medico.GetStringAsync("/"));
    }

    [Fact]
    public async Task Programar_una_cita_tambien_avisa_al_medico()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (medicoId, usuarioMedico) = await CrearMedicoConHorarioAsync(fabrica, "Doctora Ruiz");
        var apellidos = $"Nueva {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);
        var lunes = ProximoLunes();
        var rutaPaso2 = $"/Citas/Programar?medicoId={medicoId}&inicio={Hora(lunes, 9)}&busqueda={Uri.EscapeDataString(apellidos)}";

        var envio = await FormulariosHttp.EnviarAsync(recepcion, rutaPaso2, "/Citas/Programar", new Dictionary<string, string>
        {
            ["medicoId"] = medicoId.ToString(),
            ["inicio"] = Hora(lunes, 9),
            ["pacienteId"] = paciente.Id.ToString(),
        });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        var medico = await IniciarSesionComoMedicoAsync(fabrica, usuarioMedico);
        var bandeja = await medico.GetStringAsync("/Notificaciones");
        Assert.Contains("Se program", bandeja);
        Assert.Contains("cita nueva", bandeja);
        Assert.Contains($"Ana {apellidos}", bandeja);
    }

    [Fact]
    public async Task Marcar_todas_como_leidas_vacia_la_bandeja_y_el_filtro_sin_leer_solo_muestra_las_pendientes()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var marca = PacientesDePrueba.MarcaUnica();

        // Una ya leída y dos pendientes.
        using (var alcance = fabrica.Services.CreateScope())
        {
            var servicio = alcance.ServiceProvider.GetRequiredService<INotificacionService>();
            await servicio.CrearAsync(usuario.Id, "TIPO_DE_PRUEBA", $"Leida {marca}");
            await servicio.CrearAsync(usuario.Id, "TIPO_DE_PRUEBA", $"Pendiente uno {marca}");
            await servicio.CrearAsync(usuario.Id, "TIPO_DE_PRUEBA", $"Pendiente dos {marca}");
            var yaLeida = await alcance.ServiceProvider.GetRequiredService<AppDbContext>().Notificaciones
                .Where(n => n.UsuarioDestinoId == usuario.Id && n.Mensaje == $"Leida {marca}")
                .Select(n => n.Id)
                .SingleAsync();
            await servicio.MarcarLeidaAsync(yaLeida, usuario.Id);
        }

        var pendientes = await cliente.GetStringAsync("/Notificaciones?soloSinLeer=true");
        Assert.Contains($"Pendiente uno {marca}", pendientes);
        Assert.Contains($"Pendiente dos {marca}", pendientes);
        Assert.DoesNotContain($"Leida {marca}", pendientes);

        var todas = await cliente.GetStringAsync("/Notificaciones");
        Assert.Contains($"Leida {marca}", todas);
        Assert.Contains("Marcar todas como le", todas);

        var envio = await FormulariosHttp.EnviarAsync(cliente, "/Notificaciones", "/Notificaciones/MarcarTodasLeidas",
            new Dictionary<string, string> { ["soloSinLeer"] = "false" });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        var tras = await cliente.GetStringAsync(envio.Headers.Location!.OriginalString);
        Assert.Contains("Marcaste 2 notificaciones como le", tras);
        Assert.DoesNotContain("Nueva</span>", tras);
        Assert.DoesNotContain("Marcar todas como le", tras);
        Assert.DoesNotContain("contador-menu", tras);
    }

    [Fact]
    public async Task Nadie_puede_marcar_ni_ver_la_notificacion_de_otra_persona()
    {
        await using var fabrica = db.CrearFabrica();
        var (_, duena) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var (intruso, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var mensaje = $"Privado {PacientesDePrueba.MarcaUnica()}";

        using (var alcance = fabrica.Services.CreateScope())
        {
            await alcance.ServiceProvider.GetRequiredService<INotificacionService>().CrearAsync(duena.Id, "TIPO_DE_PRUEBA", mensaje);
        }

        await using var contexto = db.CrearContexto();
        var id = await contexto.Notificaciones.Where(n => n.UsuarioDestinoId == duena.Id).Select(n => n.Id).SingleAsync();

        // Su bandeja no la muestra...
        Assert.DoesNotContain(mensaje, await intruso.GetStringAsync("/Notificaciones"));

        // ...y conocer el número no sirve: se responde como si no existiera y no se toca.
        var envio = await FormulariosHttp.EnviarAsync(intruso, "/Notificaciones", "/Notificaciones/MarcarLeida", new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
            ["soloSinLeer"] = "false",
            ["pagina"] = "1",
        });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        Assert.Contains("no existe", await intruso.GetStringAsync(envio.Headers.Location!.OriginalString));
        Assert.False((await contexto.Notificaciones.AsNoTracking().SingleAsync(n => n.Id == id)).Leida);
    }
}
