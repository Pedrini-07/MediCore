using System.Data;
using System.Globalization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Medicos;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Citas;

public class CitaService(AppDbContext db, IAuditService auditoria, TimeProvider reloj) : ICitaService
{
    private const string MensajeEmpalme =
        "Ese horario ya está ocupado: el médico tiene otra cita que se empalma. Elige otra hora.";

    // Lo que devuelve la consulta de citas del día; ACita() deja solo lo que necesita la pantalla.
    private sealed record FilaCita(int Id, int PacienteId, string Paciente, EstadoCita Estado, DateTime Inicio, DateTime Fin)
    {
        public CitaDelDia ACita() => new(Id, PacienteId, Paciente, Estado);
    }

    private DateTime Ahora() => reloj.GetLocalNow().DateTime;

    public async Task<IReadOnlyList<HuecoDeAgenda>> ObtenerAgendaAsync(
        int medicoId, DateOnly fecha, CancellationToken cancellationToken = default)
    {
        var bloques = await db.HorariosMedico
            .AsNoTracking()
            .Where(h => h.MedicoId == medicoId && h.DiaSemana == fecha.DayOfWeek)
            .OrderBy(h => h.HoraInicio)
            .Select(h => new { h.HoraInicio, h.HoraFin })
            .ToListAsync(cancellationToken);

        var desde = fecha.ToDateTime(TimeOnly.MinValue);
        var hasta = desde.AddDays(1);

        // Las canceladas no cuentan: su hueco vuelve a estar libre.
        var citas = await db.Citas
            .AsNoTracking()
            .Where(c => c.MedicoId == medicoId && c.Estado != EstadoCita.Cancelada && c.Inicio >= desde && c.Inicio < hasta)
            .OrderBy(c => c.Inicio)
            .Select(c => new FilaCita(
                c.Id, c.PacienteId, c.Paciente.Nombre + " " + c.Paciente.Apellidos, c.Estado, c.Inicio, c.Fin))
            .ToListAsync(cancellationToken);

        var ahora = Ahora();
        var duracion = TimeSpan.FromMinutes(Agenda.MinutosPorCita);
        var huecos = new List<HuecoDeAgenda>();
        var ubicadas = new HashSet<int>();

        foreach (var bloque in bloques)
        {
            var finDelBloque = fecha.ToDateTime(bloque.HoraFin);

            // Solo caben las medias horas completas dentro del bloque (se usa DateTime y no TimeOnly para no "dar la vuelta" a medianoche).
            for (var inicio = fecha.ToDateTime(bloque.HoraInicio); inicio + duracion <= finDelBloque; inicio += duracion)
            {
                var cita = citas.FirstOrDefault(c => c.Inicio == inicio);
                if (cita is not null)
                {
                    ubicadas.Add(cita.Id);
                }

                huecos.Add(new HuecoDeAgenda(inicio, inicio + duracion, cita?.ACita(), YaPaso: inicio < ahora));
            }
        }

        // Una cita que ya no cae en el horario actual (por ejemplo, de cuando el médico atendía a otra hora) no debe desaparecer de la vista.
        foreach (var cita in citas.Where(c => !ubicadas.Contains(c.Id)))
        {
            huecos.Add(new HuecoDeAgenda(cita.Inicio, cita.Fin, cita.ACita(), YaPaso: cita.Inicio < ahora, FueraDeHorario: true));
        }

        return huecos.OrderBy(h => h.Inicio).ToList();
    }

    public async Task<Resultado> ProgramarAsync(NuevaCita datos, string actorId)
    {
        var inicio = datos.Inicio;

        if (!Agenda.EstaEnLaCuadricula(inicio))
        {
            return Resultado.Falla("La hora de la cita debe ser en punto o y media (por ejemplo 09:00 o 09:30).");
        }

        if (inicio < Ahora())
        {
            return Resultado.Falla("No se pueden programar citas en una fecha u hora que ya pasó.");
        }

        var fin = inicio.AddMinutes(Agenda.MinutosPorCita);

        try
        {
            // Todo lo que se revisa y el guardado van en UNA transacción serializable (RN-01): si dos personas reservan la misma
            // hora al mismo tiempo, SQL Server hace que una espere o falle en lugar de dejar pasar a las dos.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var paciente = await db.Pacientes
                .AsNoTracking()
                .Where(p => p.Id == datos.PacienteId)
                .Select(p => new { p.Nombre, p.Apellidos, p.Activo })
                .FirstOrDefaultAsync();

            if (paciente is null)
            {
                return Resultado.Falla("El paciente no existe.");
            }

            if (!paciente.Activo)
            {
                return Resultado.Falla("El paciente está dado de baja.");
            }

            var medico = await db.Medicos
                .AsNoTracking()
                .Where(m => m.Id == datos.MedicoId)
                .Select(m => new { m.Activo, UsuarioActivo = m.Usuario.Activo, Nombre = m.Usuario.NombreCompleto })
                .FirstOrDefaultAsync();

            if (medico is null)
            {
                return Resultado.Falla("El médico no existe.");
            }

            if (!medico.Activo)
            {
                return Resultado.Falla("El médico está dado de baja.");
            }

            if (!medico.UsuarioActivo)
            {
                return Resultado.Falla("La cuenta del médico está desactivada, así que no puede recibir citas nuevas.");
            }

            // Dentro de su horario (RN-01): la cita ENTERA debe caber en un solo bloque de ese día de la semana.
            // Una cita que cruzaría la medianoche nunca cabe (los bloques son de un solo día).
            var horaInicio = TimeOnly.FromDateTime(inicio);
            var horaFin = TimeOnly.FromDateTime(fin);
            var dentroDelHorario = fin.Date == inicio.Date
                && await db.HorariosMedico.AnyAsync(h =>
                    h.MedicoId == datos.MedicoId
                    && h.DiaSemana == inicio.DayOfWeek
                    && h.HoraInicio <= horaInicio
                    && h.HoraFin >= horaFin);

            if (!dentroDelHorario)
            {
                return Resultado.Falla(
                    "La hora elegida queda fuera del horario de atención del médico " +
                    $"({DiasSemana.Nombre(inicio.DayOfWeek).ToLowerInvariant()} a las {DiasSemana.Hora(horaInicio)}). " +
                    "Revisa su horario semanal.");
            }

            // Sin empalmes (RN-01): dos citas se empalman si cada una empieza antes de que la otra termine.
            // Que una termine justo cuando empieza la otra NO es un empalme. Una cancelada ya no ocupa el horario.
            var empalmada = await db.Citas.AnyAsync(c =>
                c.MedicoId == datos.MedicoId
                && c.Estado != EstadoCita.Cancelada
                && c.Inicio < fin
                && c.Fin > inicio);

            if (empalmada)
            {
                return Resultado.Falla(MensajeEmpalme);
            }

            var cita = new Cita
            {
                PacienteId = datos.PacienteId,
                MedicoId = datos.MedicoId,
                Inicio = inicio,
                Fin = fin,
                Estado = EstadoCita.Programada,
                FechaCreacion = Ahora(),
                CreadaPorId = actorId,
            };
            db.Citas.Add(cita);
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.CitaCreada,
                "Cita",
                cita.Id.ToString(),
                $"{paciente.Nombre} {paciente.Apellidos} con {medico.Nombre}, {inicio.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}");

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (EsConflictoDeConcurrencia(excepcion))
        {
            // Otra persona reservó esa hora en el mismo instante y la base de datos nos dejó fuera.
            // Se olvida lo que quedó a medias en este contexto para que no estorbe si se vuelve a usar.
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeEmpalme);
        }
    }

    /// <summary>
    /// ¿Perdió esta operación una carrera con otra? SQL Server avisa de dos maneras: eligiéndola como "víctima" de un bloqueo mutuo
    /// (error 1205) o rechazando un duplicado del índice único (errores 2601 y 2627). Cualquier otro error SÍ debe salir como error.
    /// </summary>
    private static bool EsConflictoDeConcurrencia(Exception excepcion)
    {
        Exception? actual = excepcion;
        while (actual is not null)
        {
            if (actual is SqlException { Number: 1205 or 2601 or 2627 })
            {
                return true;
            }

            actual = actual.InnerException;
        }

        return false;
    }
}
