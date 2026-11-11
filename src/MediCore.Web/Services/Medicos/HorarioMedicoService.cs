using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Medicos;

public class HorarioMedicoService(AppDbContext db) : IHorarioMedicoService
{
    // Las citas duran 30 minutos (valor por defecto aprobado), así que los bloques se miden en medias horas.
    private const int MinutosPorBloque = 30;

    public async Task<IReadOnlyList<BloqueHorario>> ListarAsync(int medicoId, CancellationToken cancellationToken = default)
    {
        var bloques = await db.HorariosMedico
            .AsNoTracking()
            .Where(h => h.MedicoId == medicoId)
            .Select(h => new BloqueHorario(h.Id, h.DiaSemana, h.HoraInicio, h.HoraFin))
            .ToListAsync(cancellationToken);

        // La semana empieza el lunes; se ordena en memoria porque son pocos bloques por médico.
        return bloques
            .OrderBy(b => DiasSemana.Posicion(b.Dia))
            .ThenBy(b => b.Inicio)
            .ToList();
    }

    public async Task<Resultado> AgregarAsync(int medicoId, DayOfWeek dia, TimeOnly inicio, TimeOnly fin)
    {
        if (!Enum.IsDefined(dia))
        {
            return Resultado.Falla("Selecciona un día válido.");
        }

        if (!EsMediaHora(inicio) || !EsMediaHora(fin))
        {
            return Resultado.Falla("Las horas deben ser en punto o y media (por ejemplo 08:00 o 08:30).");
        }

        if (fin <= inicio)
        {
            return Resultado.Falla("La hora de fin debe ser posterior a la hora de inicio.");
        }

        if (!await db.Medicos.AnyAsync(m => m.Id == medicoId))
        {
            return Resultado.Falla("El médico no existe.");
        }

        // Dos bloques se empalman si cada uno empieza antes de que el otro termine.
        // Que uno termine justo cuando empieza el otro (12:00 y 12:00) NO es un empalme.
        var empalmado = await db.HorariosMedico
            .AsNoTracking()
            .Where(h => h.MedicoId == medicoId && h.DiaSemana == dia && h.HoraInicio < fin && h.HoraFin > inicio)
            .OrderBy(h => h.HoraInicio)
            .FirstOrDefaultAsync();

        if (empalmado is not null)
        {
            return Resultado.Falla(
                $"Se empalma con el bloque existente del {DiasSemana.Nombre(dia).ToLowerInvariant()} " +
                $"de {DiasSemana.Hora(empalmado.HoraInicio)} a {DiasSemana.Hora(empalmado.HoraFin)}.");
        }

        db.HorariosMedico.Add(new HorarioMedico
        {
            MedicoId = medicoId,
            DiaSemana = dia,
            HoraInicio = inicio,
            HoraFin = fin,
        });
        await db.SaveChangesAsync();

        return Resultado.Ok();
    }

    public async Task<Resultado> EliminarAsync(int medicoId, int bloqueId)
    {
        var bloque = await db.HorariosMedico.FirstOrDefaultAsync(h => h.Id == bloqueId && h.MedicoId == medicoId);
        if (bloque is null)
        {
            return Resultado.Falla("El bloque de horario no existe.");
        }

        db.HorariosMedico.Remove(bloque);
        await db.SaveChangesAsync();

        return Resultado.Ok();
    }

    private static bool EsMediaHora(TimeOnly hora) =>
        hora.Ticks % TimeSpan.TicksPerMinute == 0 && hora.Minute % MinutosPorBloque == 0;
}
