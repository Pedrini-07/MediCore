using System.Data;
using System.Globalization;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Hospitalizaciones;

public class HospitalizacionService(AppDbContext db, IAuditService auditoria, TimeProvider reloj) : IHospitalizacionService
{
    private const string MensajeConflictoDeIngreso =
        "La cama se ocupó o cambió mientras registrabas el ingreso (otra persona la modificó). Revisa el tablero de camas.";

    private const string MensajeConflictoDeEgreso =
        "El egreso ya se registró o la hospitalización cambió mientras lo registrabas (otra persona la modificó). Revisa el tablero de camas.";

    /// <summary>La hora local sin fracciones de segundo: es como se guarda (datetime2(0)), y así el egreso nunca queda "antes" del ingreso por un redondeo.</summary>
    private DateTime Ahora()
    {
        var ahora = reloj.GetLocalNow().DateTime;
        return new DateTime(ahora.Ticks - ahora.Ticks % TimeSpan.TicksPerSecond, ahora.Kind);
    }

    private static string FechaYHora(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public async Task<TableroDeCamas> ObtenerTableroAsync(CancellationToken cancellationToken = default)
    {
        var camas = await db.Camas
            .AsNoTracking()
            .OrderBy(c => c.Habitacion.Codigo)
            .ThenBy(c => c.Codigo)
            .Select(c => new
            {
                c.Id,
                c.Codigo,
                c.Activa,
                c.HabitacionId,
                HabitacionCodigo = c.Habitacion.Codigo,
                HabitacionTipo = c.Habitacion.Tipo.Nombre,
                HabitacionActiva = c.Habitacion.Activa,
            })
            .ToListAsync(cancellationToken);

        // Quién ocupa cada cama hoy. Como máximo hay uno por cama (RN-03, lo garantiza un índice único).
        var ocupantes = (await db.Hospitalizaciones
                .AsNoTracking()
                .Where(h => h.FechaEgreso == null)
                .Select(h => new
                {
                    h.CamaId,
                    h.Id,
                    h.PacienteId,
                    Paciente = h.Paciente.Nombre + " " + h.Paciente.Apellidos,
                    h.FechaIngreso,
                })
                .ToListAsync(cancellationToken))
            .ToDictionary(o => o.CamaId, o => new PacienteEnCama(o.Id, o.PacienteId, o.Paciente, o.FechaIngreso));

        var habitaciones = camas
            .GroupBy(c => c.HabitacionId)
            .Select(grupo =>
            {
                var primera = grupo.First();

                var camasDeLaHabitacion = grupo
                    .Select(c =>
                    {
                        ocupantes.TryGetValue(c.Id, out var paciente);
                        var estado = DescripcionDeCama.Estado(paciente is not null, c.Activa && c.HabitacionActiva);
                        return new CamaDelTablero(c.Id, c.Codigo, estado, paciente);
                    })
                    .ToList();

                return new HabitacionDelTablero(
                    primera.HabitacionId, primera.HabitacionCodigo, primera.HabitacionTipo, primera.HabitacionActiva, camasDeLaHabitacion);
            })
            .ToList();

        var ocupacion = OcupacionDeCamas.Desde(habitaciones.SelectMany(h => h.Camas).Select(c => c.Estado));
        return new TableroDeCamas(ocupacion, habitaciones);
    }

    public async Task<OcupacionDeCamas> ObtenerOcupacionAsync(CancellationToken cancellationToken = default)
    {
        var camas = await db.Camas
            .AsNoTracking()
            .Select(c => new
            {
                Ocupada = c.Hospitalizaciones.Any(h => h.FechaEgreso == null),
                EnServicio = c.Activa && c.Habitacion.Activa,
            })
            .ToListAsync(cancellationToken);

        return OcupacionDeCamas.Desde(camas.Select(c => DescripcionDeCama.Estado(c.Ocupada, c.EnServicio)));
    }

    public async Task<CamaParaIngresar?> ObtenerCamaParaIngresarAsync(int camaId, CancellationToken cancellationToken = default)
    {
        var fila = await db.Camas
            .AsNoTracking()
            .Where(c => c.Id == camaId)
            .Select(c => new
            {
                c.Id,
                c.Codigo,
                HabitacionCodigo = c.Habitacion.Codigo,
                HabitacionTipo = c.Habitacion.Tipo.Nombre,
                EnServicio = c.Activa && c.Habitacion.Activa,
                Ocupada = c.Hospitalizaciones.Any(h => h.FechaEgreso == null),
            })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null
            ? null
            : new CamaParaIngresar(
                fila.Id,
                DescripcionDeCama.Nombre(fila.HabitacionCodigo, fila.Codigo),
                fila.HabitacionCodigo,
                fila.HabitacionTipo,
                DescripcionDeCama.Estado(fila.Ocupada, fila.EnServicio));
    }

    public async Task<DetalleDeHospitalizacion?> ObtenerAsync(int id, CancellationToken cancellationToken = default)
    {
        var fila = await db.Hospitalizaciones
            .AsNoTracking()
            .Where(h => h.Id == id)
            .Select(h => new
            {
                h.Id,
                h.CamaId,
                CamaCodigo = h.Cama.Codigo,
                HabitacionCodigo = h.Cama.Habitacion.Codigo,
                h.PacienteId,
                Paciente = h.Paciente.Nombre + " " + h.Paciente.Apellidos,
                h.FechaIngreso,
                h.FechaEgreso,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null
            ? null
            : new DetalleDeHospitalizacion(
                fila.Id,
                fila.CamaId,
                DescripcionDeCama.Nombre(fila.HabitacionCodigo, fila.CamaCodigo),
                fila.PacienteId,
                fila.Paciente,
                fila.FechaIngreso,
                fila.FechaEgreso);
    }

    public async Task<Resultado> IngresarAsync(NuevoIngreso datos, string actorId)
    {
        try
        {
            // Todo lo que se revisa y el guardado van en UNA transacción serializable (RN-03, RNF-05): si dos personas ocupan la
            // misma cama al mismo tiempo, SQL Server hace que una espere o falle en lugar de dejar pasar a las dos.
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

            var nombrePaciente = $"{paciente.Nombre} {paciente.Apellidos}";

            if (!paciente.Activo)
            {
                return Resultado.Falla("El paciente está dado de baja, así que no se le puede ingresar.");
            }

            var cama = await db.Camas
                .AsNoTracking()
                .Where(c => c.Id == datos.CamaId)
                .Select(c => new { c.Codigo, c.Activa, HabitacionCodigo = c.Habitacion.Codigo, HabitacionActiva = c.Habitacion.Activa })
                .FirstOrDefaultAsync();

            if (cama is null)
            {
                return Resultado.Falla("La cama no existe.");
            }

            var nombreCama = DescripcionDeCama.Nombre(cama.HabitacionCodigo, cama.Codigo);

            if (!cama.Activa || !cama.HabitacionActiva)
            {
                return Resultado.Falla($"La cama {nombreCama} está fuera de servicio.");
            }

            // RN-03 / RF-19: una cama con una hospitalización activa no se asigna.
            if (await db.Hospitalizaciones.AnyAsync(h => h.CamaId == datos.CamaId && h.FechaEgreso == null))
            {
                return Resultado.Falla($"La cama {nombreCama} ya está ocupada por otro paciente.");
            }

            // Un paciente tampoco puede estar en dos camas a la vez.
            var actual = await db.Hospitalizaciones
                .AsNoTracking()
                .Where(h => h.PacienteId == datos.PacienteId && h.FechaEgreso == null)
                .Select(h => new { h.Cama.Codigo, HabitacionCodigo = h.Cama.Habitacion.Codigo })
                .FirstOrDefaultAsync();

            if (actual is not null)
            {
                return Resultado.Falla(
                    $"{nombrePaciente} ya está hospitalizado en la cama {DescripcionDeCama.Nombre(actual.HabitacionCodigo, actual.Codigo)}. Registra primero su egreso.");
            }

            var hospitalizacion = new Hospitalizacion
            {
                PacienteId = datos.PacienteId,
                CamaId = datos.CamaId,
                FechaIngreso = Ahora(),
            };
            db.Hospitalizaciones.Add(hospitalizacion);
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.IngresoRegistrado,
                "Hospitalizacion",
                hospitalizacion.Id.ToString(),
                $"{nombrePaciente} en la cama {nombreCama}");

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflicto(excepcion))
        {
            // Otra persona ocupó esa cama (o al paciente) en el mismo instante y la base de datos nos dejó fuera.
            // Se olvida lo que quedó a medias en este contexto para que no estorbe si se vuelve a usar.
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDeIngreso);
        }
    }

    public async Task<Resultado> EgresarAsync(int hospitalizacionId, string actorId)
    {
        try
        {
            // El egreso y su auditoría son UNA operación (RNF-05). Como la ocupación de la cama se calcula a partir de la hospitalización,
            // cerrarla es lo que libera la cama: no hay un segundo dato que pueda quedar desactualizado.
            await using var transaccion = await db.Database.BeginTransactionAsync();

            var hospitalizacion = await db.Hospitalizaciones
                .Include(h => h.Paciente)
                .Include(h => h.Cama).ThenInclude(c => c.Habitacion)
                .FirstOrDefaultAsync(h => h.Id == hospitalizacionId);

            if (hospitalizacion is null)
            {
                return Resultado.Falla("La hospitalización no existe.");
            }

            var nombrePaciente = $"{hospitalizacion.Paciente.Nombre} {hospitalizacion.Paciente.Apellidos}";
            var nombreCama = DescripcionDeCama.Nombre(hospitalizacion.Cama.Habitacion.Codigo, hospitalizacion.Cama.Codigo);

            if (hospitalizacion.FechaEgreso is not null)
            {
                return Resultado.Falla(
                    $"El egreso de {nombrePaciente} ya estaba registrado ({FechaYHora(hospitalizacion.FechaEgreso.Value)}).");
            }

            var ahora = Ahora();
            if (ahora < hospitalizacion.FechaIngreso)
            {
                return Resultado.Falla("La fecha del egreso no puede ser anterior a la del ingreso.");
            }

            // La huella (RowVersion) que se leyó queda como condición del UPDATE: si otra persona registró el egreso en medio,
            // el UPDATE no encuentra la fila y EF lanza DbUpdateConcurrencyException (se atiende abajo).
            hospitalizacion.FechaEgreso = ahora;
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.EgresoRegistrado,
                "Hospitalizacion",
                hospitalizacion.Id.ToString(),
                $"{nombrePaciente}, cama {nombreCama}, ingresó el {FechaYHora(hospitalizacion.FechaIngreso)}");

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDeEgreso);
        }
    }
}
