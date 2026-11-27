using System.Globalization;
using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Pacientes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Consultas;

public class ConsultaService(AppDbContext db, IAuditService auditoria, TimeProvider reloj) : IConsultaService
{
    // Una cita ajena y una que no existe dan el mismo mensaje: no se revela que la cita existe (RF-16).
    private const string MensajeCitaNoExiste = "La cita no existe.";

    private const string MensajeConflicto =
        "Esta cita ya tiene una consulta o cambió mientras la registrabas (otra persona la modificó). Revisa la agenda para ver cómo quedó.";

    // Lo que devuelve la lista antes de agregarle los diagnósticos.
    private sealed record FilaConsulta(int Id, int CitaId, string Paciente, DateTime FechaCita, DateTime FechaRegistro);

    // Notas y diagnósticos ya limpios y validados.
    private sealed record DatosLimpios(string Notas, IReadOnlyList<string> Diagnosticos);

    private DateTime Ahora() => reloj.GetLocalNow().DateTime;

    private static string Fecha(DateTime fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string FechaYHora(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Por qué no se puede registrar la consulta de una cita; nulo si sí se puede. La consulta se permite desde el DÍA de la cita
    /// (aunque su hora ya haya pasado, para poder cerrar citas que se atendieron y se capturaron tarde), pero no antes.
    /// </summary>
    private string? MotivoNoRegistrable(EstadoCita estado, DateTime inicioDeLaCita, bool medicoActivo)
    {
        if (!medicoActivo)
        {
            return "Tu perfil de médico está dado de baja, así que no puedes registrar consultas.";
        }

        return estado switch
        {
            EstadoCita.Cancelada => "La cita está cancelada, así que no se le puede registrar una consulta.",
            EstadoCita.Atendida => "Esta cita ya tiene su consulta registrada. Una cita tiene una sola consulta.",
            _ when inicioDeLaCita.Date > Ahora().Date =>
                $"La consulta se puede registrar a partir del día de la cita ({Fecha(inicioDeLaCita)}).",
            _ => null,
        };
    }

    /// <summary>
    /// Limpia y revisa lo capturado. Las notas conservan sus saltos de línea (solo se quitan los espacios de los extremos y se unifican
    /// los saltos, porque el navegador cuenta uno por salto pero envía dos). Los diagnósticos se escriben en una línea; las cajas vacías se ignoran.
    /// </summary>
    private static (DatosLimpios? Limpios, string? Error) Validar(NuevaConsulta datos)
    {
        var notas = (datos.Notas ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();

        if (notas.Length == 0)
        {
            return (null, "Las notas de la consulta son obligatorias.");
        }

        if (notas.Length > ConsultaConfiguration.LongitudMaximaNotas)
        {
            return (null, $"Las notas no pueden tener más de {ConsultaConfiguration.LongitudMaximaNotas} caracteres.");
        }

        var diagnosticos = datos.Diagnosticos
            .Select(Texto.Normalizar)
            .Where(d => d.Length > 0)
            .ToList();

        if (diagnosticos.Count == 0)
        {
            return (null, "Escribe al menos un diagnóstico.");
        }

        if (diagnosticos.Count > DiagnosticoConfiguration.MaximoPorConsulta)
        {
            return (null, $"Una consulta admite como máximo {DiagnosticoConfiguration.MaximoPorConsulta} diagnósticos.");
        }

        if (diagnosticos.Any(d => d.Length > DiagnosticoConfiguration.LongitudMaximaDescripcion))
        {
            return (null, $"Cada diagnóstico puede tener como máximo {DiagnosticoConfiguration.LongitudMaximaDescripcion} caracteres.");
        }

        var repetido = diagnosticos
            .GroupBy(d => d, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(grupo => grupo.Count() > 1);

        if (repetido is not null)
        {
            return (null, $"El diagnóstico \"{repetido.Key}\" está repetido. Escríbelo una sola vez.");
        }

        return (new DatosLimpios(notas, diagnosticos), null);
    }

    public async Task<CitaParaConsulta?> ObtenerParaRegistrarAsync(
        int citaId, string usuarioId, CancellationToken cancellationToken = default)
    {
        // El filtro por usuario va EN la consulta: una cita de otro médico simplemente no aparece.
        var fila = await db.Citas
            .AsNoTracking()
            .Where(c => c.Id == citaId && c.Medico.UsuarioId == usuarioId)
            .Select(c => new
            {
                c.Id,
                c.PacienteId,
                Paciente = c.Paciente.Nombre + " " + c.Paciente.Apellidos,
                c.Paciente.FechaNacimiento,
                c.Inicio,
                c.Estado,
                MedicoActivo = c.Medico.Activo,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null
            ? null
            : new CitaParaConsulta(
                fila.Id,
                fila.PacienteId,
                fila.Paciente,
                Edades.Calcular(fila.FechaNacimiento, DateOnly.FromDateTime(fila.Inicio)),
                fila.Inicio,
                fila.Estado,
                MotivoNoRegistrable(fila.Estado, fila.Inicio, fila.MedicoActivo));
    }

    public async Task<Resultado> RegistrarAsync(NuevaConsulta datos, string usuarioId)
    {
        var (limpios, error) = Validar(datos);
        if (limpios is null)
        {
            return Resultado.Falla(error!);
        }

        try
        {
            // Guardar la consulta, marcar la cita como Atendida y auditar son UNA operación (RNF-05): o quedan las tres cosas o ninguna.
            await using var transaccion = await db.Database.BeginTransactionAsync();

            var cita = await db.Citas
                .Include(c => c.Paciente)
                .Include(c => c.Medico).ThenInclude(m => m.Usuario)
                .FirstOrDefaultAsync(c => c.Id == datos.CitaId && c.Medico.UsuarioId == usuarioId);

            if (cita is null)
            {
                return Resultado.Falla(MensajeCitaNoExiste);
            }

            var motivo = MotivoNoRegistrable(cita.Estado, cita.Inicio, cita.Medico.Activo);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            var consulta = new Consulta
            {
                Cita = cita,
                Notas = limpios.Notas,
                FechaRegistro = Ahora(),
                Diagnosticos = limpios.Diagnosticos.Select(d => new Diagnostico { Descripcion = d }).ToList(),
            };
            db.Consultas.Add(consulta);

            // EF usa la versión de la cita que acaba de leer como condición del UPDATE (RowVersion): si otra persona la cambió después
            // (por ejemplo, Recepción la canceló), el UPDATE no encuentra fila y EF lanza DbUpdateConcurrencyException (se atiende abajo).
            // Y si otra consulta de la misma cita ganó la carrera, el índice único UX_Consultas_CitaId rechaza esta (RN-02).
            cita.Estado = EstadoCita.Atendida;
            await db.SaveChangesAsync();

            var cuantos = limpios.Diagnosticos.Count == 1 ? "1 diagnóstico" : $"{limpios.Diagnosticos.Count} diagnósticos";

            // La auditoría dice QUIÉN, A QUIÉN y CUÁNDO, pero no qué se escribió: nada clínico se copia aquí (RNF-03).
            await auditoria.RegistrarAsync(
                usuarioId,
                AccionesAuditoria.ConsultaRegistrada,
                "Consulta",
                consulta.Id.ToString(CultureInfo.InvariantCulture),
                $"{cita.Paciente.Nombre} {cita.Paciente.Apellidos} con {cita.Medico.Usuario.NombreCompleto}, cita del {FechaYHora(cita.Inicio)}; {cuantos}");

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            // Perdió una carrera (otra consulta de la misma cita, o la cita cambió a la vez). No se guardó nada de esta operación;
            // se olvida lo que quedó a medias en este contexto para que no estorbe si se vuelve a usar.
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflicto);
        }
    }

    public async Task<DetalleDeConsulta?> ObtenerAsync(int consultaId, string usuarioId, CancellationToken cancellationToken = default)
    {
        // RF-16: el filtro por médico va en la consulta a la base de datos, no después. Una consulta ajena no se trae ni de lectura.
        var fila = await db.Consultas
            .AsNoTracking()
            .Where(c => c.Id == consultaId && c.Cita.Medico.UsuarioId == usuarioId)
            .Select(c => new
            {
                c.Id,
                c.CitaId,
                c.Cita.PacienteId,
                Paciente = c.Cita.Paciente.Nombre + " " + c.Cita.Paciente.Apellidos,
                c.Cita.Paciente.FechaNacimiento,
                Medico = c.Cita.Medico.Usuario.NombreCompleto,
                c.Cita.Inicio,
                c.FechaRegistro,
                c.Notas,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (fila is null)
        {
            return null;
        }

        var diagnosticos = await db.Diagnosticos
            .AsNoTracking()
            .Where(d => d.ConsultaId == consultaId)
            .OrderBy(d => d.Id)
            .Select(d => d.Descripcion)
            .ToListAsync(cancellationToken);

        return new DetalleDeConsulta(
            fila.Id,
            fila.CitaId,
            fila.PacienteId,
            fila.Paciente,
            Edades.Calcular(fila.FechaNacimiento, DateOnly.FromDateTime(fila.Inicio)),
            fila.Medico,
            fila.Inicio,
            fila.FechaRegistro,
            fila.Notas,
            diagnosticos);
    }

    public async Task<Paginado<ResumenDeConsulta>> ListarAsync(
        string usuarioId, string? busqueda, int pagina, CancellationToken cancellationToken = default)
    {
        var consultas = db.Consultas
            .AsNoTracking()
            .Where(c => c.Cita.Medico.UsuarioId == usuarioId);

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            // El nombre completo se arma con un espacio para que "Ana Torres" encuentre a Nombre = "Ana", Apellidos = "Torres Ruiz".
            consultas = consultas.Where(c => (c.Cita.Paciente.Nombre + " " + c.Cita.Paciente.Apellidos).Contains(texto));
        }

        var filas = await consultas
            .OrderByDescending(c => c.Cita.Inicio)
            .ThenByDescending(c => c.Id)
            .Select(c => new FilaConsulta(
                c.Id, c.CitaId, c.Cita.Paciente.Nombre + " " + c.Cita.Paciente.Apellidos, c.Cita.Inicio, c.FechaRegistro))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);

        // Los diagnósticos de las consultas de ESTA página, en una sola consulta más (en vez de una por fila).
        var ids = filas.Elementos.Select(f => f.Id).ToList();
        var diagnosticos = await db.Diagnosticos
            .AsNoTracking()
            .Where(d => ids.Contains(d.ConsultaId))
            .OrderBy(d => d.Id)
            .Select(d => new { d.ConsultaId, d.Descripcion })
            .ToListAsync(cancellationToken);

        var porConsulta = diagnosticos.ToLookup(d => d.ConsultaId, d => d.Descripcion);

        return filas.Convertir(f => new ResumenDeConsulta(
            f.Id, f.CitaId, f.Paciente, f.FechaCita, f.FechaRegistro, porConsulta[f.Id].ToList()));
    }
}
