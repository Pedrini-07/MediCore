using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Medicos;
using MediCore.Web.Services.Pacientes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// Docs/decisiones.md, sección 4: no se puede dar de baja a un médico ni a un paciente con citas programadas a futuro, ni quitar un
/// bloque de horario que tiene citas por venir dentro. Se explica el motivo para que la persona sepa qué hacer (cancelar o reprogramar).
///
/// "A futuro" = cita PROGRAMADA que empieza desde "ahora" en adelante. Reloj fijo: miércoles 11 de noviembre de 2026, 10:00.
/// </summary>
public class BajasConCitasTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime Lunes = new(2026, 11, 16); // lunes, en el futuro
    private static readonly DateTime Ayer = new(2026, 11, 10, 9, 0, 0);

    private static DateTime LunesA(int hora, int minuto = 0) => Lunes.AddHours(hora).AddMinutes(minuto);

    private static MedicoService ServicioDeMedicos(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

    private static PacienteService ServicioDePacientes(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

    private static HorarioMedicoService ServicioDeHorarios(AppDbContext contexto) => new(contexto, Reloj);

    private sealed record Escenario(string ActorId, int PacienteId, int MedicoId);

    private async Task<Escenario> PrepararAsync()
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var paciente = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica());
        var (_, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db);
        return new Escenario(actorId, paciente.Id, medicoId);
    }

    private Task<Cita> CitaAsync(Escenario e, DateTime inicio, EstadoCita estado = EstadoCita.Programada) =>
        CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, inicio, estado);

    private async Task<bool> MedicoActivoAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Medicos.Where(m => m.Id == medicoId).Select(m => m.Activo).SingleAsync();
    }

    private async Task<bool> PacienteActivoAsync(int pacienteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Pacientes.Where(p => p.Id == pacienteId).Select(p => p.Activo).SingleAsync();
    }

    private async Task<int> AuditoriasAsync(string entidad, int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.CountAsync(a => a.Entidad == entidad && a.EntidadId == id.ToString());
    }

    // ---------- Dar de baja a un médico ----------

    [Fact]
    public async Task No_se_da_de_baja_a_un_medico_con_una_cita_a_futuro_y_se_explica_por_que()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, LunesA(9));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeMedicos(contexto).CambiarEstadoAsync(e.MedicoId, false, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("No se puede dar de baja al médico", resultado.Error);
        Assert.Contains("1 cita programada a futuro", resultado.Error);
        Assert.Contains("Cancélalas o reprográmalas", resultado.Error);
        Assert.True(await MedicoActivoAsync(e.MedicoId));
        Assert.Equal(0, await AuditoriasAsync("Medico", e.MedicoId)); // lo que no se hizo no se audita
    }

    [Fact]
    public async Task El_mensaje_del_medico_cuenta_cuantas_citas_son()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, LunesA(9));
        await CitaAsync(e, LunesA(9, 30));
        await CitaAsync(e, LunesA(10));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeMedicos(contexto).CambiarEstadoAsync(e.MedicoId, false, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("3 citas programadas a futuro", resultado.Error);
    }

    [Fact]
    public async Task Una_cita_que_empieza_justo_ahora_cuenta_como_a_futuro()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, new DateTime(2026, 11, 11, 10, 0, 0));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeMedicos(contexto).CambiarEstadoAsync(e.MedicoId, false, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.True(await MedicoActivoAsync(e.MedicoId));
    }

    [Fact]
    public async Task Se_da_de_baja_a_un_medico_cuyas_citas_estan_canceladas_atendidas_o_ya_pasaron()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, LunesA(9), EstadoCita.Cancelada);          // cancelada, aunque sea a futuro
        await CitaAsync(e, LunesA(9, 30), EstadoCita.Atendida);       // atendida
        await CitaAsync(e, Ayer);                                      // programada, pero ya pasó

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeMedicos(contexto).CambiarEstadoAsync(e.MedicoId, false, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.False(await MedicoActivoAsync(e.MedicoId));
        Assert.Equal(1, await AuditoriasAsync("Medico", e.MedicoId));
    }

    [Fact]
    public async Task Las_citas_de_otro_medico_no_impiden_dar_de_baja()
    {
        var e = await PrepararAsync();
        var (_, otroMedico) = await MedicosDePrueba.CrearDirectoAsync(db);
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, otroMedico, LunesA(9));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeMedicos(contexto).CambiarEstadoAsync(e.MedicoId, false, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
    }

    // ---------- Dar de baja a un paciente ----------

    [Fact]
    public async Task No_se_da_de_baja_a_un_paciente_con_una_cita_a_futuro_y_se_explica_por_que()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, LunesA(9));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDePacientes(contexto).CambiarEstadoAsync(e.PacienteId, false, e.ActorId);

        Assert.False(resultado.Exito);
        Assert.Contains("No se puede dar de baja al paciente", resultado.Error);
        Assert.Contains("1 cita programada a futuro", resultado.Error);
        Assert.Contains("Cancélalas o reprográmalas", resultado.Error);
        Assert.True(await PacienteActivoAsync(e.PacienteId));
        Assert.Equal(0, await AuditoriasAsync("Paciente", e.PacienteId));
    }

    [Fact]
    public async Task Se_da_de_baja_a_un_paciente_cuyas_citas_estan_canceladas_atendidas_o_ya_pasaron()
    {
        var e = await PrepararAsync();
        await CitaAsync(e, LunesA(9), EstadoCita.Cancelada);
        await CitaAsync(e, LunesA(9, 30), EstadoCita.Atendida);
        await CitaAsync(e, Ayer);

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDePacientes(contexto).CambiarEstadoAsync(e.PacienteId, false, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.False(await PacienteActivoAsync(e.PacienteId));
    }

    [Fact]
    public async Task Las_citas_de_otro_paciente_no_impiden_dar_de_baja()
    {
        var e = await PrepararAsync();
        var otro = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica());
        await CitasDePrueba.CrearAsync(db, e.ActorId, otro.Id, e.MedicoId, LunesA(9));

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDePacientes(contexto).CambiarEstadoAsync(e.PacienteId, false, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Fact]
    public async Task Reactivar_nunca_se_bloquea_por_las_citas()
    {
        var e = await PrepararAsync();
        var deBaja = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica(), activo: false);
        await CitasDePrueba.CrearAsync(db, e.ActorId, deBaja.Id, e.MedicoId, LunesA(9)); // situación heredada de antes de la regla

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDePacientes(contexto).CambiarEstadoAsync(deBaja.Id, true, e.ActorId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.True(await PacienteActivoAsync(deBaja.Id));
    }

    // ---------- Quitar un bloque de horario ----------

    private async Task<int> AgregarBloqueAsync(int medicoId, DayOfWeek dia, string inicio, string fin)
    {
        await MedicosDePrueba.AgregarBloqueAsync(db, medicoId, dia, inicio, fin);

        await using var contexto = db.CrearContexto();
        var bloques = await ServicioDeHorarios(contexto).ListarAsync(medicoId);
        return bloques.Single(b => b.Dia == dia && b.Inicio == TimeOnly.Parse(inicio)).Id;
    }

    private async Task<int> BloquesDeAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        return (await ServicioDeHorarios(contexto).ListarAsync(medicoId)).Count;
    }

    [Fact]
    public async Task No_se_quita_un_bloque_con_citas_a_futuro_dentro_y_se_explica_por_que()
    {
        var e = await PrepararAsync();
        var bloqueId = await AgregarBloqueAsync(e.MedicoId, DayOfWeek.Monday, "08:00", "12:00");
        await CitaAsync(e, LunesA(11, 30)); // la última media hora del bloque

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeHorarios(contexto).EliminarAsync(e.MedicoId, bloqueId);

        Assert.False(resultado.Exito);
        Assert.Contains("No se puede eliminar el bloque", resultado.Error);
        Assert.Contains("1 cita programada a futuro dentro de ese horario", resultado.Error);
        Assert.Contains("Cancélalas o reprográmalas", resultado.Error);
        Assert.Equal(1, await BloquesDeAsync(e.MedicoId));
    }

    [Fact]
    public async Task Se_quita_el_bloque_si_las_citas_son_de_otro_dia_otro_bloque_otro_medico_canceladas_o_pasadas()
    {
        var e = await PrepararAsync();
        var (_, otroMedico) = await MedicosDePrueba.CrearDirectoAsync(db);
        var bloqueId = await AgregarBloqueAsync(e.MedicoId, DayOfWeek.Monday, "08:00", "12:00");
        await AgregarBloqueAsync(e.MedicoId, DayOfWeek.Monday, "12:00", "14:00"); // el bloque de al lado

        await CitaAsync(e, LunesA(12));                                  // empieza justo donde termina el bloque: es del bloque de al lado
        await CitaAsync(e, LunesA(15));                                  // por la tarde, ningún bloque
        await CitaAsync(e, Lunes.AddDays(1).AddHours(9));                // martes
        await CitaAsync(e, LunesA(9), EstadoCita.Cancelada);             // cancelada dentro del bloque
        await CitaAsync(e, new DateTime(2026, 11, 9, 9, 0, 0));          // lunes pasado, programada pero ya pasó
        await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, otroMedico, LunesA(9)); // otro médico

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeHorarios(contexto).EliminarAsync(e.MedicoId, bloqueId);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(1, await BloquesDeAsync(e.MedicoId)); // queda el de al lado
    }

    [Fact]
    public async Task El_mensaje_del_bloque_cuenta_cuantas_citas_hay_dentro()
    {
        var e = await PrepararAsync();
        var bloqueId = await AgregarBloqueAsync(e.MedicoId, DayOfWeek.Monday, "08:00", "12:00");
        await CitaAsync(e, LunesA(8));
        await CitaAsync(e, LunesA(10));
        await CitaAsync(e, Lunes.AddDays(7).AddHours(9)); // el lunes siguiente, también dentro del bloque semanal

        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeHorarios(contexto).EliminarAsync(e.MedicoId, bloqueId);

        Assert.False(resultado.Exito);
        Assert.Contains("3 citas programadas a futuro dentro de ese horario", resultado.Error);
    }
}
