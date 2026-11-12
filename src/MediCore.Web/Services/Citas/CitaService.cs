using System.Data;
using System.Globalization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Medicos;
using MediCore.Web.Services.Notificaciones;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Citas;

public class CitaService(AppDbContext db, IAuditService auditoria, INotificacionService notificaciones, TimeProvider reloj) : ICitaService
{
    private const string MensajeEmpalme =
        "Ese horario ya está ocupado: el médico tiene otra cita que se empalma. Elige otra hora.";

    private const string MensajeCitaCambio =
        "La cita cambió mientras la revisabas (otra persona la modificó). Ábrela de nuevo para ver cómo quedó.";

    private const string MensajeVersionInvalida =
        "No se pudo comprobar qué versión de la cita estabas viendo. Ábrela de nuevo e inténtalo otra vez.";

    // Lo que devuelve la consulta de citas del día; ACita() deja solo lo que necesita la pantalla.
    private sealed record FilaCita(int Id, int PacienteId, string Paciente, EstadoCita Estado, DateTime Inicio, DateTime Fin)
    {
        public CitaDelDia ACita() => new(Id, PacienteId, Paciente, Estado);
    }

    private DateTime Ahora() => reloj.GetLocalNow().DateTime;

    private static string Texto(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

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

            var (errorDeHorario, nombreMedico, usuarioDelMedicoId) = await ValidarMedicoYHorarioAsync(datos.MedicoId, inicio, fin, citaIgnoradaId: null);
            if (errorDeHorario is not null)
            {
                return Resultado.Falla(errorDeHorario);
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
                $"{paciente.Nombre} {paciente.Apellidos} con {nombreMedico}, {Texto(inicio)}");

            // RF-13: el médico se entera de la cita nueva en su bandeja. Va en la misma transacción que la cita (RNF-05).
            await notificaciones.CrearAsync(
                usuarioDelMedicoId,
                TiposNotificacion.CitaProgramada,
                $"Se programó una cita nueva: {paciente.Nombre} {paciente.Apellidos}, {Texto(inicio)}.",
                claveDeduplicacion: $"{TiposNotificacion.CitaProgramada}:{cita.Id}",
                entidadTipo: "Cita",
                entidadId: cita.Id.ToString());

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
    /// Las reglas que dependen del médico y su agenda, iguales para programar y para reprogramar: que exista y esté disponible, que la
    /// cita ENTERA quepa en un bloque de su horario de ese día (RN-01) y que no se empalme con otra cita que siga ocupando horario.
    /// <paramref name="citaIgnoradaId"/> es la cita que se está moviendo: no cuenta como "otra" (si no, chocaría consigo misma).
    /// Debe llamarse dentro de la transacción serializable. Devuelve el mensaje de error (o nulo si todo está bien), el nombre del médico y el id de su usuario (a quien se le avisa).
    /// </summary>
    private async Task<(string? Error, string Medico, string UsuarioId)> ValidarMedicoYHorarioAsync(
        int medicoId, DateTime inicio, DateTime fin, int? citaIgnoradaId)
    {
        var medico = await db.Medicos
            .AsNoTracking()
            .Where(m => m.Id == medicoId)
            .Select(m => new { m.Activo, UsuarioActivo = m.Usuario.Activo, Nombre = m.Usuario.NombreCompleto, m.UsuarioId })
            .FirstOrDefaultAsync();

        if (medico is null)
        {
            return ("El médico no existe.", string.Empty, string.Empty);
        }

        if (!medico.Activo)
        {
            return ("El médico está dado de baja.", medico.Nombre, medico.UsuarioId);
        }

        if (!medico.UsuarioActivo)
        {
            return ("La cuenta del médico está desactivada, así que no puede recibir citas nuevas.", medico.Nombre, medico.UsuarioId);
        }

        // Dentro de su horario (RN-01): la cita ENTERA debe caber en un solo bloque de ese día de la semana.
        // Una cita que cruzaría la medianoche nunca cabe (los bloques son de un solo día).
        var horaInicio = TimeOnly.FromDateTime(inicio);
        var horaFin = TimeOnly.FromDateTime(fin);
        var dentroDelHorario = fin.Date == inicio.Date
            && await db.HorariosMedico.AnyAsync(h =>
                h.MedicoId == medicoId
                && h.DiaSemana == inicio.DayOfWeek
                && h.HoraInicio <= horaInicio
                && h.HoraFin >= horaFin);

        if (!dentroDelHorario)
        {
            return (
                "La hora elegida queda fuera del horario de atención del médico " +
                $"({DiasSemana.Nombre(inicio.DayOfWeek).ToLowerInvariant()} a las {DiasSemana.Hora(horaInicio)}). " +
                "Revisa su horario semanal.",
                medico.Nombre,
                medico.UsuarioId);
        }

        // Sin empalmes (RN-01): dos citas se empalman si cada una empieza antes de que la otra termine.
        // Que una termine justo cuando empieza la otra NO es un empalme. Una cancelada ya no ocupa el horario.
        var ignorada = citaIgnoradaId ?? 0;
        var empalmada = await db.Citas.AnyAsync(c =>
            c.MedicoId == medicoId
            && c.Id != ignorada
            && c.Estado != EstadoCita.Cancelada
            && c.Inicio < fin
            && c.Fin > inicio);

        return (empalmada ? MensajeEmpalme : null, medico.Nombre, medico.UsuarioId);
    }

    /// <summary>Por qué una cita ya no se puede cancelar ni reprogramar; nulo si todavía se puede (Programada y sin empezar).</summary>
    private string? MotivoNoModificable(EstadoCita estado, DateTime inicio) => estado switch
    {
        EstadoCita.Cancelada => "La cita ya estaba cancelada.",
        EstadoCita.Atendida => "La cita ya fue atendida, así que ya no se puede cancelar ni reprogramar.",
        _ when inicio < Ahora() => "La cita ya pasó, así que ya no se puede cancelar ni reprogramar.",
        _ => null,
    };

    /// <summary>La "huella" (RowVersion) viaja como texto en el formulario; si llega alterada o vacía, no se puede confiar en ella.</summary>
    private static bool TryLeerVersion(string? texto, out byte[] version)
    {
        version = [];
        if (string.IsNullOrWhiteSpace(texto))
        {
            return false;
        }

        try
        {
            version = Convert.FromBase64String(texto);

            // Un rowversion de SQL Server mide siempre 8 bytes: cualquier otra cosa es un texto inventado o dañado.
            return version.Length == 8;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private Task<Cita?> CargarParaModificarAsync(int citaId) =>
        db.Citas
            .Include(c => c.Paciente)
            .Include(c => c.Medico).ThenInclude(m => m.Usuario)
            .FirstOrDefaultAsync(c => c.Id == citaId);

    public async Task<DetalleDeCita?> ObtenerAsync(int citaId, CancellationToken cancellationToken = default)
    {
        var fila = await db.Citas
            .AsNoTracking()
            .Where(c => c.Id == citaId)
            .Select(c => new
            {
                c.Id,
                c.PacienteId,
                Paciente = c.Paciente.Nombre + " " + c.Paciente.Apellidos,
                c.MedicoId,
                Medico = c.Medico.Usuario.NombreCompleto,
                c.Inicio,
                c.Fin,
                c.Estado,
                c.RowVersion,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null
            ? null
            : new DetalleDeCita(
                fila.Id, fila.PacienteId, fila.Paciente, fila.MedicoId, fila.Medico, fila.Inicio, fila.Fin, fila.Estado,
                Convert.ToBase64String(fila.RowVersion), MotivoNoModificable(fila.Estado, fila.Inicio));
    }

    public async Task<Resultado> CancelarAsync(int citaId, string version, string actorId)
    {
        if (!TryLeerVersion(version, out var versionVista))
        {
            return Resultado.Falla(MensajeVersionInvalida);
        }

        try
        {
            // Cambiar la cita, auditar y avisar al médico son UNA operación (RNF-05): o quedan las tres cosas o ninguna.
            await using var transaccion = await db.Database.BeginTransactionAsync();

            var cita = await CargarParaModificarAsync(citaId);
            if (cita is null)
            {
                return Resultado.Falla("La cita no existe.");
            }

            var motivo = MotivoNoModificable(cita.Estado, cita.Inicio);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            // La huella que vio quien cancela pasa a ser la "original" para el UPDATE: si la cita cambió desde entonces,
            // el UPDATE no encuentra fila y EF lanza DbUpdateConcurrencyException (se atiende abajo).
            db.Entry(cita).Property(c => c.RowVersion).OriginalValue = versionVista;
            cita.Estado = EstadoCita.Cancelada;
            await db.SaveChangesAsync();

            var paciente = $"{cita.Paciente.Nombre} {cita.Paciente.Apellidos}";
            var medico = cita.Medico.Usuario.NombreCompleto;
            var cuando = Texto(cita.Inicio);

            await auditoria.RegistrarAsync(
                actorId, AccionesAuditoria.CitaCancelada, "Cita", cita.Id.ToString(), $"{paciente} con {medico}, {cuando}");

            await notificaciones.CrearAsync(
                cita.Medico.UsuarioId,
                TiposNotificacion.CitaCancelada,
                $"Se canceló la cita de {paciente} del {cuando}.",
                claveDeduplicacion: $"{TiposNotificacion.CitaCancelada}:{cita.Id}",
                entidadTipo: "Cita",
                entidadId: cita.Id.ToString());

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (excepcion is DbUpdateConcurrencyException || EsConflictoDeConcurrencia(excepcion))
        {
            // Otra persona modificó la cita a la vez: o el UPDATE no encontró la huella que vio quien cancela, o SQL Server eligió
            // esta operación como "víctima" de un bloqueo mutuo con la otra. En ambos casos no se guardó nada de esta operación.
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeCitaCambio);
        }
    }

    public async Task<Resultado> ReprogramarAsync(int citaId, DateTime nuevoInicio, string version, string actorId)
    {
        if (!TryLeerVersion(version, out var versionVista))
        {
            return Resultado.Falla(MensajeVersionInvalida);
        }

        if (!Agenda.EstaEnLaCuadricula(nuevoInicio))
        {
            return Resultado.Falla("La hora de la cita debe ser en punto o y media (por ejemplo 09:00 o 09:30).");
        }

        if (nuevoInicio < Ahora())
        {
            return Resultado.Falla("No se pueden programar citas en una fecha u hora que ya pasó.");
        }

        var nuevoFin = nuevoInicio.AddMinutes(Agenda.MinutosPorCita);

        try
        {
            // Igual que al programar: revisar el nuevo horario y guardarlo van en una transacción serializable, para que dos personas
            // que mueven citas al mismo hueco no pasen las dos.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var cita = await CargarParaModificarAsync(citaId);
            if (cita is null)
            {
                return Resultado.Falla("La cita no existe.");
            }

            var motivo = MotivoNoModificable(cita.Estado, cita.Inicio);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            if (nuevoInicio == cita.Inicio)
            {
                return Resultado.Falla("La cita ya está en ese horario. Elige otro día u hora.");
            }

            var (errorDeHorario, _, _) = await ValidarMedicoYHorarioAsync(cita.MedicoId, nuevoInicio, nuevoFin, citaIgnoradaId: cita.Id);
            if (errorDeHorario is not null)
            {
                return Resultado.Falla(errorDeHorario);
            }

            var inicioAnterior = cita.Inicio;
            db.Entry(cita).Property(c => c.RowVersion).OriginalValue = versionVista;
            cita.Inicio = nuevoInicio;
            cita.Fin = nuevoFin;
            await db.SaveChangesAsync();

            var paciente = $"{cita.Paciente.Nombre} {cita.Paciente.Apellidos}";
            var medico = cita.Medico.Usuario.NombreCompleto;

            // La auditoría conserva el horario anterior: la cita es la misma fila, así que sin esto se perdería (RN-08).
            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.CitaReprogramada,
                "Cita",
                cita.Id.ToString(),
                $"{paciente} con {medico}: de {Texto(inicioAnterior)} a {Texto(nuevoInicio)}");

            // La clave incluye el nuevo horario: dos movimientos distintos de la misma cita son avisos distintos, y el médico
            // no debe quedarse con un aviso viejo sin leer que ya no es cierto.
            await notificaciones.CrearAsync(
                cita.Medico.UsuarioId,
                TiposNotificacion.CitaReprogramada,
                $"Se reprogramó la cita de {paciente}: era el {Texto(inicioAnterior)} y ahora es el {Texto(nuevoInicio)}.",
                claveDeduplicacion: $"{TiposNotificacion.CitaReprogramada}:{cita.Id}:{nuevoInicio.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}",
                entidadTipo: "Cita",
                entidadId: cita.Id.ToString());

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeCitaCambio);
        }
        catch (Exception excepcion) when (EsConflictoDeConcurrencia(excepcion))
        {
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
