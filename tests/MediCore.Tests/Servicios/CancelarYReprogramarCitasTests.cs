using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-11 (cancelar y reprogramar citas) y RF-13 (avisar al médico). Se prueba el servicio con la base de datos real: que la cita quede como
/// debe, que se audite, que se avise al médico, que el horario anterior se libere, que las reglas del pasado y de los estados se respeten
/// y que dos personas que tocan la misma cita a la vez no la dejen en un estado imposible.
///
/// Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00. Las citas se ponen el lunes 16 y el martes 17 (siempre futuro).
/// </summary>
public class CancelarYReprogramarCitasTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime Lunes = new(2026, 11, 16);
    private static readonly DateTime Martes = new(2026, 11, 17);
    private static readonly DateTime LunesPasado = new(2026, 11, 9, 9, 0, 0);

    /// <summary>Un texto con el formato correcto de huella (8 bytes en base 64) que no coincide con la de ninguna cita real.</summary>
    private static readonly string VersionInventada = Convert.ToBase64String(new byte[8]);

    private static DateTime LunesA(int hora, int minuto = 0) => Lunes.AddHours(hora).AddMinutes(minuto);

    private static DateTime MartesA(int hora, int minuto = 0) => Martes.AddHours(hora).AddMinutes(minuto);

    private static CitaService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), new NotificacionService(contexto, Reloj), Reloj);

    private sealed record Escenario(string ActorId, int PacienteId, string MarcaPaciente, string MedicoUsuarioId, int MedicoId);

    /// <summary>Un médico que atiende lunes y martes de 08:00 a 12:00, un paciente activo y quien hace las acciones.</summary>
    private async Task<Escenario> PrepararAsync(bool medicoActivo = true, bool usuarioDelMedicoActivo = true)
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(db, marca);
        var (usuarioId, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db, "Dra. Cancelaciones", medicoActivo, usuarioDelMedicoActivo);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Monday, "08:00", "12:00");
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, DayOfWeek.Tuesday, "08:00", "12:00");
        return new Escenario(actorId, paciente.Id, marca, usuarioId, medicoId);
    }

    /// <summary>Inserta una cita tal cual y devuelve su id y la huella con la que la vería una persona en pantalla.</summary>
    private async Task<(int Id, string Version)> CitaAsync(Escenario e, DateTime inicio, EstadoCita estado = EstadoCita.Programada)
    {
        var cita = await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, inicio, estado);
        return (cita.Id, await VersionAsync(cita.Id));
    }

    private async Task<string> VersionAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return (await Servicio(contexto).ObtenerAsync(citaId))!.Version;
    }

    private async Task<Resultado> CancelarAsync(int citaId, string version, string actorId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).CancelarAsync(citaId, version, actorId);
    }

    private async Task<Resultado> ReprogramarAsync(int citaId, DateTime nuevoInicio, string version, string actorId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ReprogramarAsync(citaId, nuevoInicio, version, actorId);
    }

    private async Task<Cita> CitaPorIdAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Citas.AsNoTracking().SingleAsync(c => c.Id == citaId);
    }

    private async Task<List<RegistroAuditoria>> AuditoriaDeAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria
            .AsNoTracking()
            .Where(a => a.Entidad == "Cita" && a.EntidadId == citaId.ToString() && a.Accion != AccionesAuditoria.CitaCreada)
            .ToListAsync();
    }

    private async Task<List<Notificacion>> NotificacionesDeAsync(string usuarioId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioDestinoId == usuarioId)
            .OrderBy(n => n.Id)
            .ToListAsync();
    }

    // ---------- Cancelar ----------

    [Fact]
    public async Task Cancelar_deja_la_cita_cancelada_la_audita_y_avisa_al_medico()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await CancelarAsync(id, version, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(EstadoCita.Cancelada, (await CitaPorIdAsync(id)).Estado);

        var registro = Assert.Single(await AuditoriaDeAsync(id));
        Assert.Equal(AccionesAuditoria.CitaCancelada, registro.Accion);
        Assert.Equal(e.ActorId, registro.UsuarioId);
        Assert.Contains("Ana " + e.MarcaPaciente, registro.Detalle);
        Assert.Contains("Dra. Cancelaciones", registro.Detalle);
        Assert.Contains("16/11/2026 09:00", registro.Detalle);

        // El aviso es para el médico de la cita, sin datos clínicos: solo quién y cuándo.
        var aviso = Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId));
        Assert.Equal(TiposNotificacion.CitaCancelada, aviso.Tipo);
        Assert.False(aviso.Leida);
        Assert.Contains("Ana " + e.MarcaPaciente, aviso.Mensaje);
        Assert.Contains("16/11/2026 09:00", aviso.Mensaje);
        Assert.Equal("Cita", aviso.EntidadTipo);
        Assert.Equal(id.ToString(), aviso.EntidadId);
    }

    [Fact]
    public async Task Cancelar_libera_el_horario_para_programar_otra_cita()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        Assert.True((await CancelarAsync(id, version, e.ActorId)).Exito);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var hueco = (await servicio.ObtenerAgendaAsync(e.MedicoId, DateOnly.FromDateTime(Lunes))).Single(h => h.Inicio == LunesA(9));
        Assert.Null(hueco.Cita);

        var nueva = await servicio.ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(9)), e.ActorId);
        Assert.True(nueva.Exito, nueva.Error);
    }

    [Fact]
    public async Task Cancelar_una_cita_que_no_existe_falla()
    {
        var e = await PrepararAsync();

        var resultado = await CancelarAsync(int.MaxValue, VersionInventada, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
    }

    [Fact]
    public async Task No_se_cancela_dos_veces_la_misma_cita()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        Assert.True((await CancelarAsync(id, version, e.ActorId)).Exito);

        // Un doble clic: la segunda petición llega con la huella vieja.
        var segunda = await CancelarAsync(id, version, e.ActorId);

        Assert.False(segunda.Exito);
        Assert.Contains("ya estaba cancelada", segunda.Error);
        Assert.Single(await AuditoriaDeAsync(id));
        Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task No_se_cancela_una_cita_atendida()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9), EstadoCita.Atendida);

        var resultado = await CancelarAsync(id, version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("ya fue atendida", resultado.Error);
        Assert.Equal(EstadoCita.Atendida, (await CitaPorIdAsync(id)).Estado);
    }

    [Fact]
    public async Task No_se_cancela_una_cita_que_ya_paso()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesPasado);

        var resultado = await CancelarAsync(id, version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("ya pasó", resultado.Error);
        Assert.Equal(EstadoCita.Programada, (await CitaPorIdAsync(id)).Estado);
    }

    [Fact]
    public async Task Se_puede_cancelar_hasta_el_instante_en_que_empieza_la_cita()
    {
        var e = await PrepararAsync();
        var ahora = new DateTime(2026, 11, 11, 10, 0, 0);
        var (aLaHora, versionAhora) = await CitaAsync(e, ahora);
        var (mediaHoraAntes, versionAntes) = await CitaAsync(e, ahora.AddMinutes(-30));

        Assert.True((await CancelarAsync(aLaHora, versionAhora, e.ActorId)).Exito);
        Assert.False((await CancelarAsync(mediaHoraAntes, versionAntes, e.ActorId)).Exito);
    }

    [Fact]
    public async Task Cancelar_con_una_huella_vieja_se_rechaza_y_no_cambia_nada()
    {
        var e = await PrepararAsync();
        var (id, versionQueVioLaPersona) = await CitaAsync(e, LunesA(9));

        // Mientras la persona revisaba la pantalla, alguien más movió la cita.
        Assert.True((await ReprogramarAsync(id, LunesA(10), versionQueVioLaPersona, e.ActorId)).Exito);

        var resultado = await CancelarAsync(id, versionQueVioLaPersona, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("cambió mientras la revisabas", resultado.Error);
        var cita = await CitaPorIdAsync(id);
        Assert.Equal(EstadoCita.Programada, cita.Estado);
        Assert.Equal(LunesA(10), cita.Inicio);
        Assert.DoesNotContain(await AuditoriaDeAsync(id), a => a.Accion == AccionesAuditoria.CitaCancelada);
    }

    [Fact]
    public async Task Cancelar_con_una_huella_inventada_se_rechaza()
    {
        var e = await PrepararAsync();
        var (id, _) = await CitaAsync(e, LunesA(9));

        var resultado = await CancelarAsync(id, VersionInventada, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("cambió mientras la revisabas", resultado.Error);
        Assert.Equal(EstadoCita.Programada, (await CitaPorIdAsync(id)).Estado);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("esto no es base 64!!")]
    [InlineData("AAAA")]                         // base 64 válido pero de 3 bytes: un rowversion mide 8
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // demasiado largo
    public async Task Cancelar_o_reprogramar_con_una_huella_que_no_es_valida_se_rechaza(string version)
    {
        var e = await PrepararAsync();
        var (id, _) = await CitaAsync(e, LunesA(9));

        var cancelar = await CancelarAsync(id, version, e.ActorId);
        var reprogramar = await ReprogramarAsync(id, LunesA(10), version, e.ActorId);

        Assert.False(cancelar.Exito);
        Assert.Contains("qué versión de la cita", cancelar.Error);
        Assert.False(reprogramar.Exito);
        Assert.Contains("qué versión de la cita", reprogramar.Error);

        var cita = await CitaPorIdAsync(id);
        Assert.Equal(EstadoCita.Programada, cita.Estado);
        Assert.Equal(LunesA(9), cita.Inicio);
    }

    [Fact]
    public async Task Una_cancelacion_rechazada_no_deja_auditoria_ni_aviso()
    {
        var e = await PrepararAsync();
        var (pasada, versionPasada) = await CitaAsync(e, LunesPasado);
        var (atendida, versionAtendida) = await CitaAsync(e, LunesA(9), EstadoCita.Atendida);
        var (viva, _) = await CitaAsync(e, LunesA(10));

        await CancelarAsync(pasada, versionPasada, e.ActorId);
        await CancelarAsync(atendida, versionAtendida, e.ActorId);
        await CancelarAsync(viva, VersionInventada, e.ActorId);
        await CancelarAsync(int.MaxValue, VersionInventada, e.ActorId);

        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.RegistrosAuditoria.AnyAsync(a => a.UsuarioId == e.ActorId && a.Accion == AccionesAuditoria.CitaCancelada));
        Assert.Empty(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    [Theory]
    [InlineData(false, true)]  // el perfil del médico está de baja
    [InlineData(true, false)]  // la cuenta de usuario del médico está desactivada
    public async Task Se_puede_cancelar_una_cita_aunque_el_medico_este_de_baja_o_con_la_cuenta_desactivada(bool medicoActivo, bool usuarioActivo)
    {
        // Es la salida de las bajas bloqueadas: cancelar nunca debe depender de que el médico siga disponible.
        var e = await PrepararAsync(medicoActivo, usuarioActivo);
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await CancelarAsync(id, version, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(EstadoCita.Cancelada, (await CitaPorIdAsync(id)).Estado);
        Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId)); // el aviso queda guardado para cuando vuelva
    }

    // ---------- Reprogramar ----------

    [Fact]
    public async Task Reprogramar_mueve_la_misma_cita_la_audita_con_los_dos_horarios_y_avisa_al_medico()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, MartesA(10, 30), version, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        var cita = await CitaPorIdAsync(id); // el mismo id: no se creó otra cita
        Assert.Equal(EstadoCita.Programada, cita.Estado);
        Assert.Equal(MartesA(10, 30), cita.Inicio);
        Assert.Equal(MartesA(11), cita.Fin);
        Assert.Equal(e.PacienteId, cita.PacienteId);
        Assert.Equal(e.MedicoId, cita.MedicoId);
        Assert.Equal(e.ActorId, cita.CreadaPorId); // quien la programó originalmente no cambia

        await using (var contexto = db.CrearContexto())
        {
            Assert.Equal(1, await contexto.Citas.CountAsync(c => c.MedicoId == e.MedicoId));
        }

        var registro = Assert.Single(await AuditoriaDeAsync(id));
        Assert.Equal(AccionesAuditoria.CitaReprogramada, registro.Accion);
        Assert.Equal(e.ActorId, registro.UsuarioId);
        Assert.Contains("Ana " + e.MarcaPaciente, registro.Detalle);
        Assert.Contains("16/11/2026 09:00", registro.Detalle); // el horario anterior se conserva en la auditoría
        Assert.Contains("17/11/2026 10:30", registro.Detalle);

        var aviso = Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId));
        Assert.Equal(TiposNotificacion.CitaReprogramada, aviso.Tipo);
        Assert.Contains("16/11/2026 09:00", aviso.Mensaje);
        Assert.Contains("17/11/2026 10:30", aviso.Mensaje);
    }

    [Fact]
    public async Task Reprogramar_libera_el_horario_anterior_y_ocupa_el_nuevo()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        Assert.True((await ReprogramarAsync(id, MartesA(10), version, e.ActorId)).Exito);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var lunes = await servicio.ObtenerAgendaAsync(e.MedicoId, DateOnly.FromDateTime(Lunes));
        Assert.Null(lunes.Single(h => h.Inicio == LunesA(9)).Cita);

        var martes = await servicio.ObtenerAgendaAsync(e.MedicoId, DateOnly.FromDateTime(Martes));
        Assert.Equal(id, martes.Single(h => h.Inicio == MartesA(10)).Cita?.Id);

        // El hueco viejo se puede volver a reservar.
        var otra = await servicio.ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(9)), e.ActorId);
        Assert.True(otra.Exito, otra.Error);
    }

    [Fact]
    public async Task Reprogramar_al_mismo_horario_falla_y_lo_explica()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, LunesA(9), version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("ya está en ese horario", resultado.Error);
        Assert.Empty(await AuditoriaDeAsync(id));
    }

    [Fact]
    public async Task Reprogramar_a_una_hora_que_no_es_en_punto_ni_y_media_falla()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, LunesA(10, 10), version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("en punto o y media", resultado.Error);
    }

    [Fact]
    public async Task Reprogramar_al_pasado_falla()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, LunesPasado, version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("ya pasó", resultado.Error);
        Assert.Equal(LunesA(9), (await CitaPorIdAsync(id)).Inicio);
    }

    [Theory]
    [InlineData(15)] // lunes por la tarde: el médico atiende hasta las 12:00
    [InlineData(12)] // justo cuando termina el bloque: ya no cabe una cita que empieza a las 12:00
    public async Task Reprogramar_fuera_del_horario_del_medico_falla(int hora)
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, LunesA(hora), version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("fuera del horario", resultado.Error);
        Assert.Equal(LunesA(9), (await CitaPorIdAsync(id)).Inicio);
    }

    [Fact]
    public async Task Reprogramar_a_un_dia_en_que_el_medico_no_atiende_falla()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        var miercoles = new DateTime(2026, 11, 18, 9, 0, 0);

        var resultado = await ReprogramarAsync(id, miercoles, version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("fuera del horario", resultado.Error);
    }

    [Fact]
    public async Task Reprogramar_a_un_hueco_ocupado_falla_y_deja_la_cita_donde_estaba()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        await CitaAsync(e, LunesA(10));

        var resultado = await ReprogramarAsync(id, LunesA(10), version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("ya está ocupado", resultado.Error);
        Assert.Equal(LunesA(9), (await CitaPorIdAsync(id)).Inicio);
        Assert.Empty(await AuditoriaDeAsync(id));
        Assert.Empty(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task Reprogramar_junto_a_otra_cita_no_es_un_empalme()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(11));
        await CitaAsync(e, LunesA(9)); // termina a las 09:30, justo cuando empezará la que se mueve

        var resultado = await ReprogramarAsync(id, LunesA(9, 30), version, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Fact]
    public async Task Reprogramar_al_hueco_de_una_cita_cancelada_si_se_puede()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        await CitaAsync(e, LunesA(10), EstadoCita.Cancelada);

        var resultado = await ReprogramarAsync(id, LunesA(10), version, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(LunesA(10), (await CitaPorIdAsync(id)).Inicio);
    }

    [Fact]
    public async Task No_se_reprograma_una_cita_cancelada_atendida_o_que_ya_paso()
    {
        var e = await PrepararAsync();
        var (cancelada, versionCancelada) = await CitaAsync(e, LunesA(9), EstadoCita.Cancelada);
        var (atendida, versionAtendida) = await CitaAsync(e, LunesA(10), EstadoCita.Atendida);
        var (pasada, versionPasada) = await CitaAsync(e, LunesPasado);

        var r1 = await ReprogramarAsync(cancelada, LunesA(11), versionCancelada, e.ActorId);
        var r2 = await ReprogramarAsync(atendida, LunesA(11), versionAtendida, e.ActorId);
        var r3 = await ReprogramarAsync(pasada, LunesA(11), versionPasada, e.ActorId);

        Assert.Contains("ya estaba cancelada", r1.Error);
        Assert.Contains("ya fue atendida", r2.Error);
        Assert.Contains("ya pasó", r3.Error);
        Assert.False(r1.Exito || r2.Exito || r3.Exito);
        Assert.Empty(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task Reprogramar_una_cita_que_no_existe_falla()
    {
        var e = await PrepararAsync();

        var resultado = await ReprogramarAsync(int.MaxValue, LunesA(10), VersionInventada, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("no existe", resultado.Error);
    }

    [Theory]
    [InlineData(false, true, "dado de baja")]
    [InlineData(true, false, "cuenta del médico está desactivada")]
    public async Task No_se_reprograma_con_un_medico_de_baja_o_con_la_cuenta_desactivada(bool medicoActivo, bool usuarioActivo, string fragmento)
    {
        // Reprogramar equivale a darle una cita nueva al médico, así que sigue la misma regla que programar. Cancelar sí se puede.
        var e = await PrepararAsync(medicoActivo, usuarioActivo);
        var (id, version) = await CitaAsync(e, LunesA(9));

        var resultado = await ReprogramarAsync(id, LunesA(10), version, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmento, resultado.Error);
        Assert.Equal(LunesA(9), (await CitaPorIdAsync(id)).Inicio);
    }

    [Fact]
    public async Task Reprogramar_con_una_huella_vieja_se_rechaza()
    {
        var e = await PrepararAsync();
        var (id, versionQueVioLaPersona) = await CitaAsync(e, LunesA(9));
        Assert.True((await ReprogramarAsync(id, LunesA(10), versionQueVioLaPersona, e.ActorId)).Exito);

        // Otra persona, con la misma pantalla abierta desde antes, intenta moverla a otra hora válida.
        var resultado = await ReprogramarAsync(id, LunesA(11), versionQueVioLaPersona, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("cambió mientras la revisabas", resultado.Error);
        Assert.Equal(LunesA(10), (await CitaPorIdAsync(id)).Inicio);
        Assert.Single(await AuditoriaDeAsync(id));
    }

    [Fact]
    public async Task Una_reprogramacion_rechazada_no_deja_auditoria_ni_aviso()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));
        await CitaAsync(e, LunesA(10));

        await ReprogramarAsync(id, LunesA(9), version, e.ActorId);          // mismo horario
        await ReprogramarAsync(id, LunesA(10), version, e.ActorId);         // ocupado
        await ReprogramarAsync(id, LunesA(15), version, e.ActorId);         // fuera de horario
        await ReprogramarAsync(id, LunesA(11, 10), version, e.ActorId);     // fuera de la cuadrícula
        await ReprogramarAsync(id, LunesA(11), VersionInventada, e.ActorId); // huella vieja

        Assert.Empty(await AuditoriaDeAsync(id));
        Assert.Empty(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task Dos_movimientos_de_la_misma_cita_son_dos_avisos_distintos_y_cancelarla_es_otro_mas()
    {
        var e = await PrepararAsync();
        var (id, version1) = await CitaAsync(e, LunesA(9));

        // El médico no lee nada entre un cambio y otro: cada cambio debe quedar avisado, no pisarse con el anterior.
        Assert.True((await ReprogramarAsync(id, LunesA(10), version1, e.ActorId)).Exito);
        var version2 = await VersionAsync(id);
        Assert.True((await ReprogramarAsync(id, LunesA(11), version2, e.ActorId)).Exito);
        var version3 = await VersionAsync(id);
        Assert.True((await CancelarAsync(id, version3, e.ActorId)).Exito);

        var avisos = await NotificacionesDeAsync(e.MedicoUsuarioId);
        Assert.Equal(3, avisos.Count);
        Assert.Equal(
            new[] { TiposNotificacion.CitaReprogramada, TiposNotificacion.CitaReprogramada, TiposNotificacion.CitaCancelada },
            avisos.Select(a => a.Tipo).ToArray());
        Assert.All(avisos, a => Assert.False(a.Leida));
        Assert.Contains("era el 16/11/2026 10:00", avisos[1].Mensaje); // el segundo aviso parte del horario al que llegó el primero
    }

    // ---------- Programar también avisa al médico (RF-13) ----------

    [Fact]
    public async Task Programar_una_cita_avisa_al_medico()
    {
        var e = await PrepararAsync();

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(9)), e.ActorId);
            Assert.True(resultado.Exito, resultado.Error);
        }

        var aviso = Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId));
        Assert.Equal(TiposNotificacion.CitaProgramada, aviso.Tipo);
        Assert.False(aviso.Leida);
        Assert.Contains("Ana " + e.MarcaPaciente, aviso.Mensaje);
        Assert.Contains("16/11/2026 09:00", aviso.Mensaje);
        Assert.Equal("Cita", aviso.EntidadTipo);
    }

    [Fact]
    public async Task Una_programacion_rechazada_no_avisa_al_medico()
    {
        var e = await PrepararAsync();

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        await servicio.ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(15)), e.ActorId);      // fuera de horario
        await servicio.ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(9, 10)), e.ActorId);   // fuera de la cuadrícula
        await servicio.ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesPasado), e.ActorId);     // pasado

        Assert.Empty(await NotificacionesDeAsync(e.MedicoUsuarioId));
    }

    // ---------- Dos personas a la vez (RN-01, RNF-05) ----------

    [Fact]
    public async Task Si_una_persona_cancela_y_otra_reprograma_a_la_vez_con_la_misma_huella_solo_una_gana()
    {
        var e = await PrepararAsync();
        var (id, version) = await CitaAsync(e, LunesA(9));

        var salida = new TaskCompletionSource();
        var cancelar = Task.Run(async () =>
        {
            await salida.Task;
            return await CancelarAsync(id, version, e.ActorId);
        });
        var reprogramar = Task.Run(async () =>
        {
            await salida.Task;
            return await ReprogramarAsync(id, MartesA(10), version, e.ActorId);
        });
        salida.SetResult();
        var resultados = await Task.WhenAll(cancelar, reprogramar);

        Assert.Single(resultados, r => r.Exito);
        var perdedora = Assert.Single(resultados, r => !r.Exito);
        Assert.False(string.IsNullOrWhiteSpace(perdedora.Error));

        // La cita quedó en UNO de los dos estados posibles, nunca mezclado, y con un solo aviso y una sola auditoría.
        var cita = await CitaPorIdAsync(id);
        var cancelada = cita.Estado == EstadoCita.Cancelada;
        if (cancelada)
        {
            Assert.Equal(LunesA(9), cita.Inicio);
        }
        else
        {
            Assert.Equal(EstadoCita.Programada, cita.Estado);
            Assert.Equal(MartesA(10), cita.Inicio);
        }

        var registro = Assert.Single(await AuditoriaDeAsync(id));
        Assert.Equal(cancelada ? AccionesAuditoria.CitaCancelada : AccionesAuditoria.CitaReprogramada, registro.Accion);
        var aviso = Assert.Single(await NotificacionesDeAsync(e.MedicoUsuarioId));
        Assert.Equal(cancelada ? TiposNotificacion.CitaCancelada : TiposNotificacion.CitaReprogramada, aviso.Tipo);
    }

    [Fact]
    public async Task Si_dos_citas_se_reprograman_al_mismo_hueco_a_la_vez_solo_una_lo_logra()
    {
        var e = await PrepararAsync();
        var (primera, versionPrimera) = await CitaAsync(e, LunesA(9));
        var (segunda, versionSegunda) = await CitaAsync(e, LunesA(9, 30));

        var salida = new TaskCompletionSource();
        var moverPrimera = Task.Run(async () =>
        {
            await salida.Task;
            return await ReprogramarAsync(primera, MartesA(10), versionPrimera, e.ActorId);
        });
        var moverSegunda = Task.Run(async () =>
        {
            await salida.Task;
            return await ReprogramarAsync(segunda, MartesA(10), versionSegunda, e.ActorId);
        });
        salida.SetResult();
        var resultados = await Task.WhenAll(moverPrimera, moverSegunda);

        Assert.Single(resultados, r => r.Exito);
        var perdedora = Assert.Single(resultados, r => !r.Exito);
        Assert.Contains("ya está ocupado", perdedora.Error);

        // En el martes a las 10:00 quedó exactamente una cita; la otra sigue en su horario original.
        await using var contexto = db.CrearContexto();
        var citas = await contexto.Citas.AsNoTracking().Where(c => c.MedicoId == e.MedicoId).ToListAsync();
        Assert.Single(citas, c => c.Inicio == MartesA(10));
        Assert.Single(citas, c => c.Inicio == LunesA(9) || c.Inicio == LunesA(9, 30));
        Assert.All(citas, c => Assert.Equal(EstadoCita.Programada, c.Estado));

        // Solo la ganadora dejó aviso y auditoría de reprogramación.
        var avisos = await NotificacionesDeAsync(e.MedicoUsuarioId);
        Assert.Single(avisos);
        Assert.Equal(1, await contexto.RegistrosAuditoria.CountAsync(a => a.UsuarioId == e.ActorId && a.Accion == AccionesAuditoria.CitaReprogramada));
    }
}
