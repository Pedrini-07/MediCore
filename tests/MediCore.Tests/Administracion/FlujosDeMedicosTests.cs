using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Services.Medicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de Médicos (RF-05) y Horarios (RF-07) como los haría una persona con el navegador.
/// Nota: el HTML escapa las letras con acento (é → &amp;#xE9;), por eso los textos se buscan sin acentos.
/// Los bloques de horario de estas pruebas usan horas (09:30 a 13:30) que NO aparecen en el texto de ayuda de la pantalla,
/// para que un "Assert.Contains" no pase por casualidad.
/// </summary>
public class FlujosDeMedicosTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    // El cuadro de búsqueda repite lo que se escribió (el correo), así que el correo "aparece" aunque no haya resultados.
    // Solo la celda de la tabla prueba que el médico está en la lista.
    private static string CeldaDeCorreo(string correo) => $"<td>{correo}</td>";

    private const string InsigniaActivo = "<span class=\"badge text-bg-success\">Activo</span>";

    private static string RutaLista(string correo, bool incluirInactivos = false) =>
        $"/Medicos?busqueda={Uri.EscapeDataString(correo)}" + (incluirInactivos ? "&incluirInactivos=true" : string.Empty);

    // Las casillas marcadas se envían repetidas con el mismo nombre ("EspecialidadIds"); un Dictionary no permite eso.
    private static List<KeyValuePair<string, string>> Campos(params (string Nombre, string Valor)[] pares) =>
        pares.Select(p => new KeyValuePair<string, string>(p.Nombre, p.Valor)).ToList();

    private static Dictionary<string, string> CamposDeBloque(int medicoId, DayOfWeek dia, string inicio, string fin) =>
        new()
        {
            ["MedicoId"] = medicoId.ToString(),
            ["Dia"] = ((int)dia).ToString(),
            ["HoraInicio"] = inicio,
            ["HoraFin"] = fin,
        };

    [Fact]
    public async Task El_administrador_registra_un_medico_desde_el_formulario_y_aparece_en_la_lista_con_su_especialidad()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var nombreCardio = $"Cardio {Guid.NewGuid():N}";
        var nombreInterna = $"Interna {Guid.NewGuid():N}";
        var cardiologia = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, nombreCardio);
        var interna = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, nombreInterna);
        var usuario = await UsuariosDePrueba.CrearAsync(
            fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, nombre: "Dra. Flujo");

        var pantalla = await admin.GetStringAsync("/Medicos/Create");
        Assert.Contains(usuario.Email!, pantalla); // aparece entre los usuarios disponibles
        Assert.Contains(nombreCardio, pantalla);   // y cada especialidad activa tiene su casilla
        Assert.Contains($"name=\"EspecialidadIds\" id=\"especialidad-{cardiologia}\"", pantalla);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, "/Medicos/Create", "/Medicos/Create",
            Campos(("UsuarioId", usuario.Id), ("EspecialidadIds", cardiologia.ToString()), ("EspecialidadIds", interna.ToString())));

        AssertRedireccion(envio, "/Medicos");
        var lista = await admin.GetStringAsync(RutaLista(usuario.Email!));
        Assert.Contains("registrado. Ahora puedes definir su horario semanal", lista);
        Assert.Contains(CeldaDeCorreo(usuario.Email!), lista);
        Assert.Contains(InsigniaActivo, lista);
        // Las dos especialidades salen como insignias en la misma fila.
        Assert.Contains($">{nombreCardio}</span>", lista);
        Assert.Contains($">{nombreInterna}</span>", lista);

        // Ya tiene perfil: deja de ofrecerse como usuario disponible.
        Assert.DoesNotContain(usuario.Email!, await admin.GetStringAsync("/Medicos/Create"));
    }

    [Fact]
    public async Task La_pantalla_de_registro_no_ofrece_usuarios_sin_el_rol_Medico()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var recepcionista = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Recepcion);
        var desactivado = await UsuariosDePrueba.CrearAsync(
            fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, activo: false);
        var disponible = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        var pantalla = await admin.GetStringAsync("/Medicos/Create");

        Assert.Contains(disponible.Email!, pantalla);
        Assert.DoesNotContain(recepcionista.Email!, pantalla);
        Assert.DoesNotContain(desactivado.Email!, pantalla);
    }

    [Fact]
    public async Task Enviar_el_formulario_de_registro_sin_elegir_especialidad_muestra_el_error_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, "/Medicos/Create", "/Medicos/Create",
            Campos(("UsuarioId", usuario.Id)));

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        Assert.Contains("Selecciona al menos una especialidad.", await envio.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Medicos.AnyAsync(m => m.UsuarioId == usuario.Id));
    }

    [Fact]
    public async Task El_administrador_agrega_y_quita_especialidades_de_un_medico_desde_el_formulario()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var original = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var nueva = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, original);

        // La pantalla marca la especialidad que ya tiene.
        var pantalla = await admin.GetStringAsync($"/Medicos/Edit/{medicoId}");
        Assert.Contains(usuario.Email!, pantalla);
        Assert.Contains($"id=\"especialidad-{original}\" value=\"{original}\" checked", pantalla);

        // Conserva la original y suma la nueva.
        var envio = await FormulariosHttp.EnviarAsync(
            admin, $"/Medicos/Edit/{medicoId}", "/Medicos/Edit",
            Campos(("Id", medicoId.ToString()), ("EspecialidadIds", original.ToString()), ("EspecialidadIds", nueva.ToString())));

        AssertRedireccion(envio, "/Medicos");
        Assert.Contains("Cambios guardados", await admin.GetStringAsync(RutaLista(usuario.Email!)));
        await using (var contexto = db.CrearContexto())
        {
            var ids = await contexto.MedicoEspecialidades.Where(me => me.MedicoId == medicoId).Select(me => me.EspecialidadId).ToListAsync();
            Assert.Equal(new[] { original, nueva }.Order().ToArray(), ids.Order().ToArray());
        }

        // Ahora le quita la original: el médico sigue ACTIVO y visible en la lista, solo cambió su especialidad.
        var quitar = await FormulariosHttp.EnviarAsync(
            admin, $"/Medicos/Edit/{medicoId}", "/Medicos/Edit",
            Campos(("Id", medicoId.ToString()), ("EspecialidadIds", nueva.ToString())));

        AssertRedireccion(quitar, "/Medicos");
        var lista = await admin.GetStringAsync(RutaLista(usuario.Email!));
        Assert.Contains(CeldaDeCorreo(usuario.Email!), lista);
        Assert.Contains(InsigniaActivo, lista);
        await using var lectura = db.CrearContexto();
        Assert.Equal(new[] { nueva }, await lectura.MedicoEspecialidades.Where(me => me.MedicoId == medicoId).Select(me => me.EspecialidadId).ToArrayAsync());
    }

    [Fact]
    public async Task Desmarcar_todas_las_especialidades_muestra_el_error_y_no_cambia_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, $"/Medicos/Edit/{medicoId}", "/Medicos/Edit", Campos(("Id", medicoId.ToString())));

        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        Assert.Contains("Selecciona al menos una especialidad.", await envio.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.Equal(new[] { especialidadId }, await contexto.MedicoEspecialidades.Where(me => me.MedicoId == medicoId).Select(me => me.EspecialidadId).ToArrayAsync());
    }

    [Fact]
    public async Task El_administrador_da_de_baja_y_reactiva_a_un_medico_desde_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var rutaLista = RutaLista(usuario.Email!);

        var baja = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = medicoId.ToString(), ["activo"] = "false" });

        AssertRedireccion(baja, "/Medicos");
        var tras = await admin.GetStringAsync(rutaLista);
        Assert.Contains("dado de baja.", tras); // el aviso de una sola vez
        // Por omisión la lista oculta a los dados de baja, pero AVISA que los hay y ofrece mostrarlos.
        Assert.DoesNotContain(CeldaDeCorreo(usuario.Email!), tras);
        Assert.Contains("de baja que esta lista no muestra", tras);
        Assert.Contains("Mostrarlos", tras);
        var conBajas = await admin.GetStringAsync(RutaLista(usuario.Email!, incluirInactivos: true));
        Assert.Contains(CeldaDeCorreo(usuario.Email!), conBajas);
        Assert.Contains("De baja", conBajas);
        Assert.Contains("Reactivar", conBajas);
        Assert.DoesNotContain("que esta lista no muestra", conBajas); // ya los está mostrando

        var reactivar = await FormulariosHttp.EnviarAsync(
            admin, rutaLista + "&incluirInactivos=true", "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = medicoId.ToString(), ["activo"] = "true" });

        AssertRedireccion(reactivar, "/Medicos");
        var activo = await admin.GetStringAsync(rutaLista);
        Assert.Contains("reactivado", activo);
        Assert.Contains(CeldaDeCorreo(usuario.Email!), activo);
        Assert.Contains(InsigniaActivo, activo);
    }

    [Fact]
    public async Task Desactivar_una_especialidad_con_medicos_activos_se_rechaza_con_aviso_en_la_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var nombre = $"Esp {Guid.NewGuid():N}";
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, nombre);
        await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var rutaLista = $"/Especialidades?busqueda={Uri.EscapeDataString(nombre)}";

        var envio = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, "/Especialidades/CambiarEstado",
            new Dictionary<string, string> { ["id"] = especialidadId.ToString(), ["activa"] = "false" });

        AssertRedireccion(envio, "/Especialidades");
        Assert.Contains("No se puede desactivar", await admin.GetStringAsync(rutaLista));
        await using var contexto = db.CrearContexto();
        Assert.True((await contexto.Especialidades.SingleAsync(e => e.Id == especialidadId)).Activa);
    }

    [Fact]
    public async Task El_administrador_define_el_horario_con_dos_bloques_en_un_dia_y_un_bloque_empalmado_se_rechaza_con_aviso()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var rutaHorario = $"/Medicos/Horarios/{medicoId}";

        var manana = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/AgregarHorario", CamposDeBloque(medicoId, DayOfWeek.Monday, "09:30", "13:30"));
        AssertRedireccion(manana, rutaHorario);
        Assert.Contains("Bloque de horario agregado", await admin.GetStringAsync(rutaHorario));

        var tarde = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/AgregarHorario", CamposDeBloque(medicoId, DayOfWeek.Monday, "16:00", "19:00"));
        AssertRedireccion(tarde, rutaHorario);

        var empalmado = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/AgregarHorario", CamposDeBloque(medicoId, DayOfWeek.Monday, "11:00", "14:00"));
        AssertRedireccion(empalmado, rutaHorario);

        var pantalla = await admin.GetStringAsync(rutaHorario);
        Assert.Contains("Se empalma con el bloque existente", pantalla);
        Assert.Contains("09:30 a 13:30", pantalla);
        Assert.Contains("16:00 a 19:00", pantalla);
        Assert.DoesNotContain("11:00 a 14:00", pantalla);

        using var alcance = fabrica.Services.CreateScope();
        var bloques = await alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>().ListarAsync(medicoId);
        Assert.Equal(2, bloques.Count);
    }

    [Fact]
    public async Task Un_bloque_con_el_fin_antes_del_inicio_o_sin_dia_muestra_el_aviso_y_no_guarda_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var rutaHorario = $"/Medicos/Horarios/{medicoId}";

        var alReves = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/AgregarHorario", CamposDeBloque(medicoId, DayOfWeek.Tuesday, "13:00", "09:00"));
        AssertRedireccion(alReves, rutaHorario);
        Assert.Contains("posterior a la hora de inicio", await admin.GetStringAsync(rutaHorario));

        var sinDia = CamposDeBloque(medicoId, DayOfWeek.Tuesday, "09:00", "10:00");
        sinDia["Dia"] = string.Empty;
        var respuestaSinDia = await FormulariosHttp.EnviarAsync(admin, rutaHorario, "/Medicos/AgregarHorario", sinDia);
        AssertRedireccion(respuestaSinDia, rutaHorario);
        Assert.Contains("Selecciona el d", await admin.GetStringAsync(rutaHorario)); // "Selecciona el día."

        var conHoraRara = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/AgregarHorario", CamposDeBloque(medicoId, DayOfWeek.Tuesday, "9am", "10am"));
        AssertRedireccion(conHoraRara, rutaHorario);
        Assert.Contains("formato", await admin.GetStringAsync(rutaHorario));

        using var alcance = fabrica.Services.CreateScope();
        Assert.Empty(await alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>().ListarAsync(medicoId));
    }

    [Fact]
    public async Task El_administrador_elimina_un_bloque_desde_la_pantalla_del_horario()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var rutaHorario = $"/Medicos/Horarios/{medicoId}";

        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        await servicio.AgregarAsync(medicoId, DayOfWeek.Thursday, new TimeOnly(9, 30), new TimeOnly(13, 30));
        var bloqueId = (await servicio.ListarAsync(medicoId)).Single().Id;
        Assert.Contains("09:30 a 13:30", await admin.GetStringAsync(rutaHorario));

        var envio = await FormulariosHttp.EnviarAsync(
            admin, rutaHorario, "/Medicos/EliminarHorario",
            new Dictionary<string, string> { ["medicoId"] = medicoId.ToString(), ["bloqueId"] = bloqueId.ToString() });

        AssertRedireccion(envio, rutaHorario);
        var pantalla = await admin.GetStringAsync(rutaHorario);
        Assert.Contains("Bloque de horario eliminado", pantalla);
        Assert.DoesNotContain("09:30 a 13:30", pantalla);
        Assert.Empty(await servicio.ListarAsync(medicoId));
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    public async Task Recepcion_y_Medico_consultan_la_lista_y_el_horario_pero_no_ven_botones_para_modificar(string rol)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Esp {Guid.NewGuid():N}");
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        using var alcance = fabrica.Services.CreateScope();
        await alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>()
            .AgregarAsync(medicoId, DayOfWeek.Friday, new TimeOnly(9, 30), new TimeOnly(13, 30));

        var lista = await cliente.GetStringAsync(RutaLista(usuario.Email!));
        Assert.Contains(CeldaDeCorreo(usuario.Email!), lista);
        Assert.Contains("Horario", lista);
        Assert.DoesNotContain("Dar de baja", lista);
        Assert.DoesNotContain("Editar", lista);
        Assert.DoesNotContain("Registrar m", lista); // "Registrar médico"

        var horario = await cliente.GetStringAsync($"/Medicos/Horarios/{medicoId}");
        Assert.Contains("09:30 a 13:30", horario);
        Assert.DoesNotContain("Agregar un bloque", horario);
        Assert.DoesNotContain("Eliminar", horario);
    }

    [Fact]
    public async Task Un_medico_que_no_existe_responde_404_en_editar_y_en_horario()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/Medicos/Edit/{int.MaxValue}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/Medicos/Horarios/{int.MaxValue}")).StatusCode);
    }

    [Fact]
    public async Task Dar_de_baja_a_un_medico_que_no_existe_muestra_el_aviso_en_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, "/Medicos", "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = int.MaxValue.ToString(), ["activo"] = "false" });

        AssertRedireccion(envio, "/Medicos");
        Assert.Contains("no existe", await admin.GetStringAsync("/Medicos"));
    }

    [Fact]
    public async Task Un_medico_dado_de_baja_no_vuelve_a_ofrecerse_para_registrar_pero_pantalla_explica_donde_buscarlo()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, activo: false);

        var registrar = await admin.GetStringAsync("/Medicos/Create");

        Assert.DoesNotContain(usuario.Email!, registrar);       // su perfil sigue existiendo
        Assert.Contains("incluso dado de baja", registrar);     // y la pantalla lo explica
        // Desde la lista (con los dados de baja) se puede editar y reactivar.
        var lista = await admin.GetStringAsync(RutaLista(usuario.Email!, incluirInactivos: true));
        Assert.Contains(CeldaDeCorreo(usuario.Email!), lista);
        Assert.Contains($"/Medicos/Edit/{medicoId}", lista);
        Assert.Contains("Reactivar", lista);
    }

    [Fact]
    public async Task Se_puede_cambiar_la_especialidad_de_un_medico_dado_de_baja_y_luego_reactivarlo()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var vieja = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, activa: false);
        var nueva = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, vieja, activo: false);

        // Reactivarlo así no se puede: su especialidad está desactivada.
        var intento = await FormulariosHttp.EnviarAsync(
            admin, RutaLista(usuario.Email!, incluirInactivos: true), "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = medicoId.ToString(), ["activo"] = "true" });
        AssertRedireccion(intento, "/Medicos");
        Assert.Contains("No se puede reactivar", await admin.GetStringAsync("/Medicos"));

        // La pantalla de edición lo ofrece (con la vieja marcada como desactivada) y se le cambia la especialidad.
        var pantalla = await admin.GetStringAsync($"/Medicos/Edit/{medicoId}");
        Assert.Contains("desactivada</span>", pantalla);
        var edicion = await FormulariosHttp.EnviarAsync(
            admin, $"/Medicos/Edit/{medicoId}", "/Medicos/Edit",
            Campos(("Id", medicoId.ToString()), ("EspecialidadIds", nueva.ToString())));
        AssertRedireccion(edicion, "/Medicos");

        var reactivar = await FormulariosHttp.EnviarAsync(
            admin, RutaLista(usuario.Email!, incluirInactivos: true), "/Medicos/CambiarEstado",
            new Dictionary<string, string> { ["id"] = medicoId.ToString(), ["activo"] = "true" });
        AssertRedireccion(reactivar, "/Medicos");
        var lista = await admin.GetStringAsync(RutaLista(usuario.Email!));
        Assert.Contains("reactivado", lista);
        Assert.Contains(CeldaDeCorreo(usuario.Email!), lista);
    }
}
