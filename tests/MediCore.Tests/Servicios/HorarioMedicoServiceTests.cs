using MediCore.Tests.Helpers;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Medicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Servicios;

/// <summary>RF-07: horario semanal de cada médico en bloques de media hora, varios por día y sin empalmes.</summary>
public class HorarioMedicoServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static TimeOnly H(int hora, int minuto = 0) => new(hora, minuto);

    private static async Task<int> CrearMedicoAsync(MediCoreFactory fabrica)
    {
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        return medicoId;
    }

    [Fact]
    public async Task Los_bloques_se_listan_de_lunes_a_domingo_y_por_hora_de_inicio()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);

        // Se agregan en desorden a propósito: domingo primero, y la tarde del lunes antes que su mañana.
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Sunday, H(9), H(10))).Exito);
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(15), H(18))).Exito);
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Wednesday, H(8, 30), H(12, 30))).Exito);
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(8), H(12))).Exito);

        var bloques = await servicio.ListarAsync(medicoId);

        Assert.Equal(
            new[]
            {
                (DayOfWeek.Monday, H(8), H(12)),
                (DayOfWeek.Monday, H(15), H(18)),
                (DayOfWeek.Wednesday, H(8, 30), H(12, 30)),
                (DayOfWeek.Sunday, H(9), H(10)),
            },
            bloques.Select(b => (b.Dia, b.Inicio, b.Fin)).ToArray());
    }

    [Fact]
    public async Task Bloques_seguidos_el_mismo_horario_en_otro_dia_y_el_mismo_horario_en_otro_medico_si_se_permiten()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);
        var otroMedicoId = await CrearMedicoAsync(fabrica);

        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(8), H(12))).Exito);
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(12), H(14))).Exito); // empieza justo donde termina el otro
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Tuesday, H(8), H(12))).Exito); // mismo horario, otro día
        Assert.True((await servicio.AgregarAsync(otroMedicoId, DayOfWeek.Monday, H(8), H(12))).Exito); // mismo horario, otro médico

        Assert.Equal(3, (await servicio.ListarAsync(medicoId)).Count);
        Assert.Single(await servicio.ListarAsync(otroMedicoId));
    }

    [Theory]
    [InlineData(11, 0, 13, 0)] // se empalma por el final del existente
    [InlineData(7, 0, 9, 0)]   // se empalma por el inicio del existente
    [InlineData(9, 0, 10, 0)]  // queda dentro del existente
    [InlineData(7, 0, 13, 0)]  // contiene al existente
    [InlineData(8, 0, 12, 0)]  // es idéntico
    [InlineData(8, 0, 8, 30)]  // empieza a la misma hora
    public async Task Un_bloque_que_se_empalma_con_otro_del_mismo_dia_se_rechaza_con_un_mensaje_claro(
        int horaInicio, int minutoInicio, int horaFin, int minutoFin)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);
        await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(8), H(12));

        var resultado = await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(horaInicio, minutoInicio), H(horaFin, minutoFin));

        Assert.False(resultado.Exito);
        Assert.Contains("empalma", resultado.Error);
        Assert.Contains("08:00 a 12:00", resultado.Error);
        Assert.Single(await servicio.ListarAsync(medicoId));
    }

    [Theory]
    [InlineData(10, 0, 10, 0)]
    [InlineData(10, 0, 9, 30)]
    public async Task El_fin_debe_ser_posterior_al_inicio(int horaInicio, int minutoInicio, int horaFin, int minutoFin)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);

        var resultado = await servicio.AgregarAsync(medicoId, DayOfWeek.Friday, H(horaInicio, minutoInicio), H(horaFin, minutoFin));

        Assert.False(resultado.Exito);
        Assert.Contains("posterior", resultado.Error);
        Assert.Empty(await servicio.ListarAsync(medicoId));
    }

    [Fact]
    public async Task Las_horas_deben_ser_en_punto_o_y_media()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);

        var inicioRaro = await servicio.AgregarAsync(medicoId, DayOfWeek.Friday, H(8, 15), H(9));
        var finRaro = await servicio.AgregarAsync(medicoId, DayOfWeek.Friday, H(8), H(9, 45));
        var conSegundos = await servicio.AgregarAsync(medicoId, DayOfWeek.Friday, new TimeOnly(8, 0, 30), H(9));

        Assert.All(new[] { inicioRaro, finRaro, conSegundos }, r =>
        {
            Assert.False(r.Exito);
            Assert.Contains("en punto o y media", r.Error);
        });
        Assert.Empty(await servicio.ListarAsync(medicoId));
    }

    [Fact]
    public async Task Un_dia_invalido_o_un_medico_inexistente_se_rechazan()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);

        var diaInvalido = await servicio.AgregarAsync(medicoId, (DayOfWeek)9, H(8), H(9));
        var sinMedico = await servicio.AgregarAsync(int.MaxValue, DayOfWeek.Monday, H(8), H(9));

        Assert.False(diaInvalido.Exito);
        Assert.Contains("día válido", diaInvalido.Error);
        Assert.False(sinMedico.Exito);
        Assert.Contains("no existe", sinMedico.Error);
    }

    [Fact]
    public async Task Eliminar_quita_el_bloque_pero_solo_si_pertenece_al_medico_indicado()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IHorarioMedicoService>();
        var medicoId = await CrearMedicoAsync(fabrica);
        var otroMedicoId = await CrearMedicoAsync(fabrica);
        await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(8), H(12));
        var bloqueId = (await servicio.ListarAsync(medicoId)).Single().Id;

        var ajeno = await servicio.EliminarAsync(otroMedicoId, bloqueId);
        var inexistente = await servicio.EliminarAsync(medicoId, int.MaxValue);
        Assert.False(ajeno.Exito);
        Assert.False(inexistente.Exito);
        Assert.Contains("no existe", ajeno.Error);
        Assert.Single(await servicio.ListarAsync(medicoId)); // sigue ahí

        var propio = await servicio.EliminarAsync(medicoId, bloqueId);

        Assert.True(propio.Exito);
        Assert.Empty(await servicio.ListarAsync(medicoId));

        // Con el espacio liberado se puede volver a usar.
        Assert.True((await servicio.AgregarAsync(medicoId, DayOfWeek.Monday, H(8), H(12))).Exito);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_bloques_con_el_fin_antes_del_inicio_o_con_un_dia_invalido()
    {
        // Segunda línea de defensa: se guarda directo con el DbContext, sin pasar por el servicio.
        await using var fabrica = db.CrearFabrica();
        var medicoId = await CrearMedicoAsync(fabrica);

        await using var finAntes = db.CrearContexto();
        finAntes.HorariosMedico.Add(new HorarioMedico { MedicoId = medicoId, DiaSemana = DayOfWeek.Monday, HoraInicio = H(10), HoraFin = H(9) });
        await Assert.ThrowsAsync<DbUpdateException>(() => finAntes.SaveChangesAsync());

        await using var diaInvalido = db.CrearContexto();
        diaInvalido.HorariosMedico.Add(new HorarioMedico { MedicoId = medicoId, DiaSemana = (DayOfWeek)9, HoraInicio = H(9), HoraFin = H(10) });
        await Assert.ThrowsAsync<DbUpdateException>(() => diaInvalido.SaveChangesAsync());
    }

    [Fact]
    public async Task La_base_de_datos_impide_dos_bloques_que_empiezan_a_la_misma_hora_el_mismo_dia()
    {
        await using var fabrica = db.CrearFabrica();
        var medicoId = await CrearMedicoAsync(fabrica);

        await using var contexto = db.CrearContexto();
        contexto.HorariosMedico.Add(new HorarioMedico { MedicoId = medicoId, DiaSemana = DayOfWeek.Monday, HoraInicio = H(8), HoraFin = H(9) });
        contexto.HorariosMedico.Add(new HorarioMedico { MedicoId = medicoId, DiaSemana = DayOfWeek.Monday, HoraInicio = H(8), HoraFin = H(10) });

        await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }
}
