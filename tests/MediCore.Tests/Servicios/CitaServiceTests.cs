using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Notificaciones;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-08, RF-09, RF-12 y RN-01: programar citas y ver la agenda de un médico. Las reglas viven en el servicio y la base de datos
/// las respalda (índice único y restricciones), por eso se prueban las dos capas, y también el caso de dos reservas simultáneas.
///
/// Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00. Casi todas las citas se programan el lunes 16,
/// que siempre queda en el futuro, así las pruebas no dependen del día en que se corran.
/// </summary>
public class CitaServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime Lunes = new(2026, 11, 16);
    private static readonly DateTime Martes = new(2026, 11, 17);

    private static DateTime LunesA(int hora, int minuto = 0) => Lunes.AddHours(hora).AddMinutes(minuto);

    private static CitaService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), new NotificacionService(contexto, Reloj), Reloj);

    /// <summary>Lo que necesita casi cada prueba: quién programa, un paciente activo y un médico activo con su horario.</summary>
    private sealed record Escenario(string ActorId, int PacienteId, int MedicoId, string MarcaPaciente);

    /// <summary>Por omisión el médico atiende los lunes de 08:00 a 12:00 (ocho citas de media hora).</summary>
    private async Task<Escenario> PrepararAsync(
        string inicio = "08:00", string fin = "12:00", DayOfWeek dia = DayOfWeek.Monday)
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(db, marca);
        var (_, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, dia, inicio, fin);
        return new Escenario(actorId, paciente.Id, medicoId, marca);
    }

    private async Task<Resultado> ProgramarAsync(Escenario e, DateTime inicio, int? pacienteId = null)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ProgramarAsync(new NuevaCita(pacienteId ?? e.PacienteId, e.MedicoId, inicio), e.ActorId);
    }

    private async Task<List<Cita>> CitasDelMedicoAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Citas.AsNoTracking().Where(c => c.MedicoId == medicoId).OrderBy(c => c.Inicio).ToListAsync();
    }

    private async Task<IReadOnlyList<HuecoDeAgenda>> AgendaAsync(int medicoId, DateTime dia)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ObtenerAgendaAsync(medicoId, DateOnly.FromDateTime(dia));
    }

    private static SqlException? ErrorDeSql(Exception excepcion)
    {
        for (Exception? actual = excepcion; actual is not null; actual = actual.InnerException)
        {
            if (actual is SqlException sql)
            {
                return sql;
            }
        }

        return null;
    }

    [Fact]
    public void Las_fechas_de_las_pruebas_son_los_dias_que_dicen_ser()
    {
        // Si alguien cambia las fechas de arriba, las demás pruebas dejarían de probar lo que dicen: esta lo avisa.
        Assert.Equal(DayOfWeek.Wednesday, Reloj.GetLocalNow().DayOfWeek);
        Assert.Equal(DayOfWeek.Monday, Lunes.DayOfWeek);
        Assert.Equal(DayOfWeek.Tuesday, Martes.DayOfWeek);
    }

    // ---------- Programar: el caso feliz ----------

    [Fact]
    public async Task Programar_guarda_una_cita_de_30_minutos_y_audita_la_creacion()
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, LunesA(9));

        Assert.True(resultado.Exito, resultado.Error);
        var cita = Assert.Single(await CitasDelMedicoAsync(e.MedicoId));
        Assert.Equal(e.PacienteId, cita.PacienteId);
        Assert.Equal(EstadoCita.Programada, cita.Estado);
        Assert.Equal(LunesA(9), cita.Inicio);
        Assert.Equal(LunesA(9, 30), cita.Fin);
        Assert.Equal(e.ActorId, cita.CreadaPorId);
        Assert.Equal(new DateTime(2026, 11, 11, 10, 0, 0), cita.FechaCreacion);

        await using var contexto = db.CrearContexto();
        var auditoria = await contexto.RegistrosAuditoria
            .Where(a => a.Entidad == "Cita" && a.EntidadId == cita.Id.ToString())
            .ToListAsync();
        var registro = Assert.Single(auditoria);
        Assert.Equal(AccionesAuditoria.CitaCreada, registro.Accion);
        Assert.Equal(e.ActorId, registro.UsuarioId);
        Assert.Contains("Ana " + e.MarcaPaciente, registro.Detalle);
        Assert.Contains("Médico de prueba", registro.Detalle);
        Assert.Contains("16/11/2026 09:00", registro.Detalle);
    }

    [Theory]
    [InlineData(8, 0)]   // la primera media hora del bloque
    [InlineData(8, 30)]
    [InlineData(11, 30)] // la última: termina justo cuando termina el bloque
    public async Task Se_puede_programar_en_cualquier_media_hora_completa_del_bloque(int hora, int minuto)
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, LunesA(hora, minuto));

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Single(await CitasDelMedicoAsync(e.MedicoId));
    }

    // ---------- Programar: hora y fecha ----------

    [Theory]
    [InlineData(9, 15, 0)]
    [InlineData(9, 45, 0)]
    [InlineData(9, 0, 30)] // aunque caiga en punto, no puede traer segundos
    public async Task La_hora_debe_ser_en_punto_o_y_media(int hora, int minuto, int segundo)
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, LunesA(hora, minuto).AddSeconds(segundo));

        Assert.False(resultado.Exito);
        Assert.Contains("en punto o y media", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Theory]
    [InlineData(2026, 11, 11, 9, 30)] // hoy, media hora antes de "ahora" (10:00)
    [InlineData(2026, 11, 10, 9, 0)]  // ayer
    [InlineData(2026, 10, 12, 9, 0)]  // el mes pasado
    public async Task No_se_programan_citas_en_el_pasado(int anio, int mes, int dia, int hora, int minuto)
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, new DateTime(anio, mes, dia, hora, minuto, 0));

        Assert.False(resultado.Exito);
        Assert.Contains("ya pasó", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Fact]
    public async Task Una_cita_que_empieza_justo_ahora_todavia_se_puede_programar()
    {
        // El pasado es lo que empezó ANTES de este momento. "Ahora" (10:00) todavía no pasó.
        var e = await PrepararAsync(dia: DayOfWeek.Wednesday);

        var resultado = await ProgramarAsync(e, new DateTime(2026, 11, 11, 10, 0, 0));

        Assert.True(resultado.Exito, resultado.Error);
    }

    // ---------- Programar: paciente y médico ----------

    [Fact]
    public async Task No_se_programa_para_un_paciente_que_no_existe()
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, LunesA(9), pacienteId: 987_654_321);

        Assert.False(resultado.Exito);
        Assert.Equal("El paciente no existe.", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Fact]
    public async Task No_se_programa_para_un_paciente_dado_de_baja()
    {
        var e = await PrepararAsync();
        var deBaja = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica(), activo: false);

        var resultado = await ProgramarAsync(e, LunesA(9), pacienteId: deBaja.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Fact]
    public async Task No_se_programa_con_un_medico_que_no_existe()
    {
        var e = await PrepararAsync();

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ProgramarAsync(new NuevaCita(e.PacienteId, 987_654_321, LunesA(9)), e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Equal("El médico no existe.", resultado.Error);
    }

    [Fact]
    public async Task No_se_programa_con_un_medico_dado_de_baja()
    {
        var e = await PrepararAsync();
        var (_, medicoDeBaja) = await MedicosDePrueba.CrearDirectoAsync(db, activo: false);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoDeBaja, DayOfWeek.Monday, "08:00", "12:00");

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ProgramarAsync(new NuevaCita(e.PacienteId, medicoDeBaja, LunesA(9)), e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(medicoDeBaja));
    }

    [Fact]
    public async Task No_se_programa_con_un_medico_cuya_cuenta_esta_desactivada()
    {
        var e = await PrepararAsync();
        var (_, medicoSinCuenta) = await MedicosDePrueba.CrearDirectoAsync(db, usuarioActivo: false);
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoSinCuenta, DayOfWeek.Monday, "08:00", "12:00");

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ProgramarAsync(new NuevaCita(e.PacienteId, medicoSinCuenta, LunesA(9)), e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("cuenta del médico está desactivada", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(medicoSinCuenta));
    }

    // ---------- Programar: dentro del horario del médico ----------

    [Theory]
    [InlineData(7, 30)]  // antes de que empiece el bloque
    [InlineData(12, 0)]  // justo cuando el bloque termina: ya no hay lugar
    [InlineData(15, 0)]  // por la tarde, sin bloque
    public async Task No_se_programa_fuera_del_horario_del_medico(int hora, int minuto)
    {
        var e = await PrepararAsync();

        var resultado = await ProgramarAsync(e, LunesA(hora, minuto));

        Assert.False(resultado.Exito);
        Assert.Contains("fuera del horario de atención", resultado.Error);
        Assert.Contains($"lunes a las {hora:00}:{minuto:00}", resultado.Error);
        Assert.Empty(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Fact]
    public async Task No_se_programa_un_dia_en_que_el_medico_no_atiende()
    {
        var e = await PrepararAsync(); // solo lunes

        var resultado = await ProgramarAsync(e, Martes.AddHours(9));

        Assert.False(resultado.Exito);
        Assert.Contains("martes a las 09:00", resultado.Error);
    }

    [Fact]
    public async Task La_cita_completa_debe_caber_en_el_bloque()
    {
        // El servicio de horarios solo permite bloques en punto o y media, pero la regla de la cita no se apoya en eso:
        // aquí el bloque (insertado directo) termina 11:45, así que la cita de las 11:30 terminaría a las 12:00, ya fuera.
        var e = await PrepararAsync("08:00", "11:45");

        var tarde = await ProgramarAsync(e, LunesA(11, 30));
        var cabe = await ProgramarAsync(e, LunesA(11, 0));

        Assert.False(tarde.Exito);
        Assert.Contains("fuera del horario de atención", tarde.Error);
        Assert.True(cabe.Exito, cabe.Error);
    }

    [Fact]
    public async Task Una_cita_no_puede_cruzar_la_medianoche_aunque_el_bloque_termine_a_las_23_30()
    {
        // 23:30 + 30 minutos = 00:00 del día siguiente. Comparando solo las horas, "00:00" parecería caber en cualquier bloque.
        var e = await PrepararAsync("22:00", "23:30");

        var cruza = await ProgramarAsync(e, LunesA(23, 30));
        var cabe = await ProgramarAsync(e, LunesA(23, 0));

        Assert.False(cruza.Exito);
        Assert.Contains("fuera del horario de atención", cruza.Error);
        Assert.True(cabe.Exito, cabe.Error);
    }

    [Fact]
    public async Task Con_varios_bloques_se_programa_en_cualquiera_pero_no_en_el_hueco_entre_ellos()
    {
        var e = await PrepararAsync("08:00", "10:00");
        await MedicosDePrueba.AgregarBloqueAsync(db, e.MedicoId, DayOfWeek.Monday, "15:00", "17:00");

        Assert.True((await ProgramarAsync(e, LunesA(9, 30))).Exito);
        Assert.True((await ProgramarAsync(e, LunesA(16, 30))).Exito);
        Assert.False((await ProgramarAsync(e, LunesA(12, 0))).Exito);
        Assert.Equal(2, (await CitasDelMedicoAsync(e.MedicoId)).Count);
    }

    // ---------- Programar: sin empalmes (RN-01) ----------

    [Fact]
    public async Task No_se_programan_dos_citas_del_mismo_medico_a_la_misma_hora()
    {
        var e = await PrepararAsync();
        var otroPaciente = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica());
        Assert.True((await ProgramarAsync(e, LunesA(9))).Exito);

        var resultado = await ProgramarAsync(e, LunesA(9), pacienteId: otroPaciente.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("ya está ocupado", resultado.Error);
        var unica = Assert.Single(await CitasDelMedicoAsync(e.MedicoId));
        Assert.Equal(e.PacienteId, unica.PacienteId); // se quedó la primera
    }

    [Fact]
    public async Task Las_citas_seguidas_no_se_empalman()
    {
        var e = await PrepararAsync();

        Assert.True((await ProgramarAsync(e, LunesA(9))).Exito);
        Assert.True((await ProgramarAsync(e, LunesA(9, 30))).Exito); // empieza justo cuando termina la anterior
        Assert.True((await ProgramarAsync(e, LunesA(8, 30))).Exito); // termina justo cuando empieza la de las 9:00

        Assert.Equal(3, (await CitasDelMedicoAsync(e.MedicoId)).Count);
    }

    [Fact]
    public async Task La_misma_hora_con_otro_medico_si_se_permite()
    {
        var e = await PrepararAsync();
        var (_, otroMedico) = await MedicosDePrueba.CrearDirectoAsync(db);
        await MedicosDePrueba.AgregarBloqueAsync(db, otroMedico, DayOfWeek.Monday, "08:00", "12:00");
        Assert.True((await ProgramarAsync(e, LunesA(9))).Exito);

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ProgramarAsync(new NuevaCita(e.PacienteId, otroMedico, LunesA(9)), e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Theory]
    [InlineData(9, 0)]  // 09:00-09:30 choca con el inicio de 09:15-09:45
    [InlineData(9, 30)] // 09:30-10:00 choca con el final de 09:15-09:45
    public async Task Tambien_se_detecta_el_empalme_con_una_cita_que_no_empieza_a_la_misma_hora(int hora, int minuto)
    {
        // El servicio no crea citas fuera de la cuadrícula, pero la regla de empalme no depende de eso: se prueba con una cita insertada directo.
        var e = await PrepararAsync();
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9, 15));

        var resultado = await ProgramarAsync(e, LunesA(hora, minuto));

        Assert.False(resultado.Exito);
        Assert.Contains("ya está ocupado", resultado.Error);
        Assert.Single(await CitasDelMedicoAsync(e.MedicoId));
    }

    [Fact]
    public async Task Una_cita_cancelada_libera_su_horario()
    {
        var e = await PrepararAsync();
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9), EstadoCita.Cancelada);

        var resultado = await ProgramarAsync(e, LunesA(9));

        Assert.True(resultado.Exito, resultado.Error);
        var citas = await CitasDelMedicoAsync(e.MedicoId);
        Assert.Equal(2, citas.Count);
        Assert.Single(citas, c => c.Estado == EstadoCita.Cancelada);
        Assert.Single(citas, c => c.Estado == EstadoCita.Programada);
    }

    [Fact]
    public async Task Una_cita_atendida_sigue_ocupando_su_horario()
    {
        var e = await PrepararAsync();
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9), EstadoCita.Atendida);

        var resultado = await ProgramarAsync(e, LunesA(9));

        Assert.False(resultado.Exito);
        Assert.Contains("ya está ocupado", resultado.Error);
    }

    [Fact]
    public async Task Una_programacion_rechazada_no_deja_auditoria()
    {
        var e = await PrepararAsync();
        Assert.True((await ProgramarAsync(e, LunesA(9))).Exito);

        await ProgramarAsync(e, LunesA(9));           // empalme
        await ProgramarAsync(e, LunesA(15));          // fuera de horario
        await ProgramarAsync(e, LunesA(9, 10));       // fuera de la cuadrícula

        await using var contexto = db.CrearContexto();
        var cuantas = await contexto.RegistrosAuditoria.CountAsync(a => a.UsuarioId == e.ActorId && a.Accion == AccionesAuditoria.CitaCreada);
        Assert.Equal(1, cuantas);
    }

    // ---------- Dos reservas al mismo tiempo (RN-01, RNF-05) ----------

    [Fact]
    public async Task Si_varias_personas_reservan_la_misma_hora_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 6;
        var e = await PrepararAsync();

        // Todas esperan en la misma "línea de salida" y arrancan juntas, cada una con su propia conexión, como si fueran
        // seis recepcionistas distintas en seis computadoras.
        var salida = new TaskCompletionSource();
        var reservas = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            await using var contextoDeReserva = db.CrearContexto();
            return await Servicio(contextoDeReserva).ProgramarAsync(new NuevaCita(e.PacienteId, e.MedicoId, LunesA(9)), e.ActorId);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(reservas);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.Contains("ya está ocupado", r.Error));

        var citas = await CitasDelMedicoAsync(e.MedicoId);
        var cita = Assert.Single(citas);
        Assert.Equal(EstadoCita.Programada, cita.Estado);

        // Las que perdieron no dejan nada a medias: ni cita ni registro de auditoría.
        await using var contexto = db.CrearContexto();
        var auditorias = await contexto.RegistrosAuditoria.CountAsync(a => a.UsuarioId == e.ActorId && a.Accion == AccionesAuditoria.CitaCreada);
        Assert.Equal(1, auditorias);
    }

    // ---------- La base de datos como última defensa ----------

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_citas_programadas_del_mismo_medico_a_la_misma_hora()
    {
        var e = await PrepararAsync();
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() =>
            CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9)));

        var sql = ErrorDeSql(error);
        Assert.NotNull(sql);
        Assert.Contains("UX_Citas_MedicoId_Inicio_Programada", sql.Message);
    }

    [Fact]
    public async Task La_base_de_datos_permite_la_misma_hora_si_la_otra_cita_esta_cancelada_o_es_de_otro_medico()
    {
        var e = await PrepararAsync();
        var (_, otroMedico) = await MedicosDePrueba.CrearDirectoAsync(db);

        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9), EstadoCita.Cancelada);
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9), EstadoCita.Cancelada); // varias canceladas, sin problema
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9));                       // y una programada
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, otroMedico, LunesA(9));                       // otro médico, misma hora

        Assert.Equal(3, (await CitasDelMedicoAsync(e.MedicoId)).Count);
    }

    [Theory]
    [InlineData(0)]   // termina en el mismo instante en que empieza
    [InlineData(-30)] // termina antes de empezar
    public async Task La_base_de_datos_rechaza_una_cita_que_no_termina_despues_de_empezar(int minutosDeDuracion)
    {
        var e = await PrepararAsync();
        var cita = CitasDePrueba.Nueva(e.ActorId, e.PacienteId, e.MedicoId, LunesA(9));
        cita.Fin = cita.Inicio.AddMinutes(minutosDeDuracion);

        await using var contexto = db.CrearContexto();
        contexto.Citas.Add(cita);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());

        Assert.Contains("CK_Citas_Fin_Mayor", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_un_estado_desconocido()
    {
        var e = await PrepararAsync();

        await using var contexto = db.CrearContexto();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Citas (PacienteId, MedicoId, Inicio, Fin, Estado, FechaCreacion, CreadaPorId)
             VALUES ({e.PacienteId}, {e.MedicoId}, {LunesA(9)}, {LunesA(9, 30)}, 'Rota', {Reloj.GetLocalNow().DateTime}, {e.ActorId})
             """));

        Assert.Contains("CK_Citas_Estado", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task El_estado_se_guarda_como_texto_legible()
    {
        var e = await PrepararAsync();
        var cita = await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(9));

        await using var contexto = db.CrearContexto();
        var texto = await contexto.Database
            .SqlQuery<string>($"SELECT Estado AS Value FROM Citas WHERE Id = {cita.Id}")
            .SingleAsync();

        Assert.Equal("Programada", texto);
    }

    // ---------- Agenda del día (RF-12) ----------

    [Fact]
    public async Task La_agenda_divide_el_bloque_en_medias_horas_libres()
    {
        var e = await PrepararAsync("08:00", "10:00");

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.Equal(
            new[] { LunesA(8), LunesA(8, 30), LunesA(9), LunesA(9, 30) },
            agenda.Select(h => h.Inicio).ToArray());
        Assert.All(agenda, h =>
        {
            Assert.True(h.Libre);
            Assert.False(h.YaPaso);
            Assert.False(h.FueraDeHorario);
            Assert.Equal(h.Inicio.AddMinutes(30), h.Fin);
        });
    }

    [Fact]
    public async Task La_agenda_de_un_dia_sin_horario_esta_vacia()
    {
        var e = await PrepararAsync();

        Assert.Empty(await AgendaAsync(e.MedicoId, Martes));
    }

    [Fact]
    public async Task La_agenda_con_dos_bloques_no_muestra_el_hueco_entre_ellos()
    {
        var e = await PrepararAsync("08:00", "09:00");
        await MedicosDePrueba.AgregarBloqueAsync(db, e.MedicoId, DayOfWeek.Monday, "10:00", "11:00");

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.Equal(
            new[] { LunesA(8), LunesA(8, 30), LunesA(10), LunesA(10, 30) },
            agenda.Select(h => h.Inicio).ToArray());
    }

    [Fact]
    public async Task La_agenda_solo_muestra_medias_horas_completas()
    {
        // Bloque insertado directo que termina a las 09:45: la media hora de las 09:30 no cabe.
        var e = await PrepararAsync("08:00", "09:45");

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.Equal(new[] { LunesA(8), LunesA(8, 30), LunesA(9) }, agenda.Select(h => h.Inicio).ToArray());
    }

    [Fact]
    public async Task La_agenda_de_un_bloque_que_termina_a_las_23_30_no_da_la_vuelta_a_medianoche()
    {
        var e = await PrepararAsync("22:00", "23:30");

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.Equal(new[] { LunesA(22), LunesA(22, 30), LunesA(23) }, agenda.Select(h => h.Inicio).ToArray());
    }

    [Fact]
    public async Task La_agenda_muestra_la_cita_en_su_hueco_con_el_nombre_del_paciente()
    {
        var e = await PrepararAsync("08:00", "10:00");
        Assert.True((await ProgramarAsync(e, LunesA(9))).Exito);

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        var ocupado = Assert.Single(agenda, h => !h.Libre);
        Assert.Equal(LunesA(9), ocupado.Inicio);
        Assert.Equal("Ana " + e.MarcaPaciente, ocupado.Cita!.Paciente);
        Assert.Equal(e.PacienteId, ocupado.Cita.PacienteId);
        Assert.Equal(EstadoCita.Programada, ocupado.Cita.Estado);
        Assert.Equal(3, agenda.Count(h => h.Libre));
    }

    [Fact]
    public async Task La_agenda_muestra_las_citas_atendidas_pero_no_las_canceladas()
    {
        var e = await PrepararAsync("08:00", "10:00");
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(8), EstadoCita.Cancelada);
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(8, 30), EstadoCita.Atendida);

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.True(agenda.Single(h => h.Inicio == LunesA(8)).Libre); // la cancelada dejó libre su hueco
        Assert.Equal(EstadoCita.Atendida, agenda.Single(h => h.Inicio == LunesA(8, 30)).Cita!.Estado);
    }

    [Fact]
    public async Task La_agenda_no_mezcla_citas_de_otro_medico_ni_de_otro_dia()
    {
        var e = await PrepararAsync("08:00", "10:00");
        var (_, otroMedico) = await MedicosDePrueba.CrearDirectoAsync(db);
        await MedicosDePrueba.AgregarBloqueAsync(db, otroMedico, DayOfWeek.Monday, "08:00", "10:00");
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, otroMedico, LunesA(9));                 // otro médico, mismo día
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, Lunes.AddDays(7).AddHours(9)); // mismo médico, otro lunes

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.All(agenda, h => Assert.True(h.Libre));
    }

    [Fact]
    public async Task La_agenda_marca_lo_que_ya_paso_segun_el_reloj()
    {
        // "Ahora" son las 10:00 del miércoles 11: las 08:00 a 09:30 ya pasaron; las 10:00 en adelante todavía no.
        var e = await PrepararAsync(dia: DayOfWeek.Wednesday);

        var agenda = await AgendaAsync(e.MedicoId, new DateTime(2026, 11, 11));

        Assert.Equal(
            new[] { true, true, true, true, false, false, false, false },
            agenda.Select(h => h.YaPaso).ToArray());
    }

    [Fact]
    public async Task Una_cita_fuera_del_horario_actual_se_conserva_a_la_vista_y_en_su_lugar()
    {
        // El médico cambió su horario después de que se agendaron estas citas: no deben desaparecer de la pantalla.
        var e = await PrepararAsync("09:00", "10:00");
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(7));
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, LunesA(14));

        var agenda = await AgendaAsync(e.MedicoId, Lunes);

        Assert.Equal(
            new[] { LunesA(7), LunesA(9), LunesA(9, 30), LunesA(14) },
            agenda.Select(h => h.Inicio).ToArray());
        Assert.Equal(new[] { true, false, false, true }, agenda.Select(h => h.FueraDeHorario).ToArray());
        Assert.False(agenda.First().Libre);
        Assert.False(agenda.Last().Libre);
    }
}
