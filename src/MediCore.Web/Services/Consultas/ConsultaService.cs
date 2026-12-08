using System.Data;
using System.Globalization;
using System.Linq.Expressions;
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

    // Diagnósticos (T-51). Un diagnóstico ajeno y uno que no existe dan el mismo mensaje: no se revela que existe (RF-16).
    private const string MensajeDiagnosticoNoExiste = "El diagnóstico no existe.";

    private const string MensajeConsultaNoExiste = "La consulta no existe.";

    private const string MensajeDiagnosticoRetirado = "Este diagnóstico ya fue retirado, así que no se puede editar.";

    private const string MensajeUnicoDiagnostico =
        "Una consulta necesita al menos un diagnóstico. Edita este diagnóstico, o agrega otro antes de retirarlo.";

    private const string MensajeConflictoDiagnostico =
        "El diagnóstico cambió mientras lo modificabas (otra pestaña o persona lo cambió). Abre la consulta otra vez para ver cómo quedó.";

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

    /// <summary>Por qué no se pueden cambiar los diagnósticos; nulo si sí. Mismo criterio que al registrar: un perfil de médico dado de baja no modifica nada.</summary>
    private static string? MotivoNoModificable(bool medicoActivo) =>
        medicoActivo ? null : "Tu perfil de médico está dado de baja, así que no puedes modificar diagnósticos.";

    /// <summary>Limpia y revisa el texto de UN diagnóstico (agregar o editar). Se escribe en una línea; los espacios sobrantes se quitan.</summary>
    private static (string? Limpio, string? Error) ValidarDiagnostico(string? descripcion)
    {
        var texto = Texto.Normalizar(descripcion);

        if (texto.Length == 0)
        {
            return (null, "Escribe el diagnóstico.");
        }

        if (texto.Length > DiagnosticoConfiguration.LongitudMaximaDescripcion)
        {
            return (null, $"El diagnóstico puede tener como máximo {DiagnosticoConfiguration.LongitudMaximaDescripcion} caracteres.");
        }

        return (texto, null);
    }

    private static bool EstaEntre(IEnumerable<Diagnostico> diagnosticos, string texto) =>
        diagnosticos.Any(d => string.Equals(d.Descripcion, texto, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Carga la consulta que cumple el criterio, SOLO si es de una cita de este médico, con TODOS sus diagnósticos (activos y retirados) y lo que la
    /// auditoría necesita (paciente y médico). Se usa dentro de la transacción de agregar, editar y retirar.
    /// </summary>
    private Task<Consulta?> CargarParaModificarAsync(Expression<Func<Consulta, bool>> criterio, string usuarioId) =>
        db.Consultas
            .Include(c => c.Diagnosticos)
            .Include(c => c.Cita).ThenInclude(cita => cita.Paciente)
            .Include(c => c.Cita).ThenInclude(cita => cita.Medico).ThenInclude(medico => medico.Usuario)
            .Where(c => c.Cita.Medico.UsuarioId == usuarioId)
            .Where(criterio)
            .FirstOrDefaultAsync();

    /// <summary>El detalle de la auditoría: paciente, médico, cita y cuántos diagnósticos activos quedan. NUNCA el texto (RNF-03).</summary>
    private static string DetalleDeDiagnosticos(Consulta consulta, int activos)
    {
        var cuantos = activos == 1 ? "1 diagnóstico activo" : $"{activos} diagnósticos activos";

        return $"{consulta.Cita.Paciente.Nombre} {consulta.Cita.Paciente.Apellidos} con {consulta.Cita.Medico.Usuario.NombreCompleto}, " +
               $"cita del {FechaYHora(consulta.Cita.Inicio)}; quedan {cuantos}";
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
                MedicoActivo = c.Cita.Medico.Activo,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (fila is null)
        {
            return null;
        }

        // Activos y retirados vienen juntos y se separan aquí: es una sola consulta a la base de datos.
        var diagnosticos = await db.Diagnosticos
            .AsNoTracking()
            .Where(d => d.ConsultaId == consultaId)
            .OrderBy(d => d.Id)
            .Select(d => new { d.Id, d.Descripcion, d.Activo })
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
            diagnosticos.Where(d => d.Activo).Select(d => new DiagnosticoDeConsulta(d.Id, d.Descripcion)).ToList(),
            diagnosticos.Where(d => !d.Activo).Select(d => new DiagnosticoDeConsulta(d.Id, d.Descripcion)).ToList(),
            MotivoNoModificable(fila.MedicoActivo));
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
            .Where(d => ids.Contains(d.ConsultaId) && d.Activo)
            .OrderBy(d => d.Id)
            .Select(d => new { d.ConsultaId, d.Descripcion })
            .ToListAsync(cancellationToken);

        var porConsulta = diagnosticos.ToLookup(d => d.ConsultaId, d => d.Descripcion);

        return filas.Convertir(f => new ResumenDeConsulta(
            f.Id, f.CitaId, f.Paciente, f.FechaCita, f.FechaRegistro, porConsulta[f.Id].ToList()));
    }

    // ---------- Diagnósticos de una consulta ya registrada (T-51) ----------

    public async Task<DiagnosticoParaEditar?> ObtenerDiagnosticoAsync(
        int diagnosticoId, string usuarioId, CancellationToken cancellationToken = default)
    {
        // El filtro por médico va EN la consulta: un diagnóstico de otro médico simplemente no aparece (RF-16).
        var fila = await db.Diagnosticos
            .AsNoTracking()
            .Where(d => d.Id == diagnosticoId && d.Consulta.Cita.Medico.UsuarioId == usuarioId)
            .Select(d => new
            {
                d.Id,
                d.ConsultaId,
                Paciente = d.Consulta.Cita.Paciente.Nombre + " " + d.Consulta.Cita.Paciente.Apellidos,
                d.Consulta.Cita.Inicio,
                d.Descripcion,
                d.Activo,
                MedicoActivo = d.Consulta.Cita.Medico.Activo,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null
            ? null
            : new DiagnosticoParaEditar(
                fila.Id,
                fila.ConsultaId,
                fila.Paciente,
                fila.Inicio,
                fila.Descripcion,
                MotivoNoModificable(fila.MedicoActivo) ?? (fila.Activo ? null : MensajeDiagnosticoRetirado));
    }

    public async Task<Resultado> AgregarDiagnosticoAsync(int consultaId, string? descripcion, string usuarioId)
    {
        var (texto, error) = ValidarDiagnostico(descripcion);
        if (texto is null)
        {
            return Resultado.Falla(error!);
        }

        try
        {
            // Serializable: contar los activos, revisar el repetido y guardar van juntos. Si en otra pestaña se agrega otro a la vez,
            // SQL Server hace que una de las dos espere o falle, y nunca se pasa del tope ni queda un repetido.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var consulta = await CargarParaModificarAsync(c => c.Id == consultaId, usuarioId);
            if (consulta is null)
            {
                return Resultado.Falla(MensajeConsultaNoExiste);
            }

            var motivo = MotivoNoModificable(consulta.Cita.Medico.Activo);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            var activos = consulta.Diagnosticos.Where(d => d.Activo).ToList();

            if (activos.Count >= DiagnosticoConfiguration.MaximoPorConsulta)
            {
                return Resultado.Falla(
                    $"Una consulta admite como máximo {DiagnosticoConfiguration.MaximoPorConsulta} diagnósticos. Retira alguno antes de agregar otro.");
            }

            if (EstaEntre(activos, texto))
            {
                return Resultado.Falla($"Esta consulta ya tiene el diagnóstico \"{texto}\".");
            }

            var nuevo = new Diagnostico { ConsultaId = consulta.Id, Descripcion = texto };
            db.Diagnosticos.Add(nuevo);
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                usuarioId,
                AccionesAuditoria.DiagnosticoAgregado,
                "Diagnostico",
                nuevo.Id.ToString(CultureInfo.InvariantCulture),
                DetalleDeDiagnosticos(consulta, activos.Count + 1));

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDiagnostico);
        }
    }

    public async Task<Resultado> EditarDiagnosticoAsync(int diagnosticoId, string? descripcion, string usuarioId)
    {
        var (texto, error) = ValidarDiagnostico(descripcion);
        if (texto is null)
        {
            return Resultado.Falla(error!);
        }

        try
        {
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var consulta = await CargarParaModificarAsync(c => c.Diagnosticos.Any(d => d.Id == diagnosticoId), usuarioId);
            var diagnostico = consulta?.Diagnosticos.FirstOrDefault(d => d.Id == diagnosticoId);
            if (consulta is null || diagnostico is null)
            {
                return Resultado.Falla(MensajeDiagnosticoNoExiste);
            }

            var motivo = MotivoNoModificable(consulta.Cita.Medico.Activo);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            if (!diagnostico.Activo)
            {
                return Resultado.Falla(MensajeDiagnosticoRetirado);
            }

            // El repetido se busca entre los OTROS diagnósticos activos: dejar el propio texto tal cual no choca consigo mismo.
            var activos = consulta.Diagnosticos.Where(d => d.Activo).ToList();
            if (EstaEntre(activos.Where(d => d.Id != diagnosticoId), texto))
            {
                return Resultado.Falla($"Esta consulta ya tiene el diagnóstico \"{texto}\".");
            }

            // Repetir lo mismo no es un error, pero tampoco debe ensuciar la auditoría.
            if (diagnostico.Descripcion == texto)
            {
                return Resultado.Ok();
            }

            diagnostico.Descripcion = texto;
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                usuarioId,
                AccionesAuditoria.DiagnosticoEditado,
                "Diagnostico",
                diagnostico.Id.ToString(CultureInfo.InvariantCulture),
                DetalleDeDiagnosticos(consulta, activos.Count));

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDiagnostico);
        }
    }

    public async Task<Resultado> RetirarDiagnosticoAsync(int diagnosticoId, string usuarioId)
    {
        try
        {
            // Serializable: "queda al menos uno" y el retiro van juntos. Si en dos pestañas se retiran dos diagnósticos distintos a la vez,
            // una de las dos espera o falla, y la consulta nunca se queda sin diagnósticos.
            await using var transaccion = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

            var consulta = await CargarParaModificarAsync(c => c.Diagnosticos.Any(d => d.Id == diagnosticoId), usuarioId);
            var diagnostico = consulta?.Diagnosticos.FirstOrDefault(d => d.Id == diagnosticoId);
            if (consulta is null || diagnostico is null)
            {
                return Resultado.Falla(MensajeDiagnosticoNoExiste);
            }

            var motivo = MotivoNoModificable(consulta.Cita.Medico.Activo);
            if (motivo is not null)
            {
                return Resultado.Falla(motivo);
            }

            // Retirar uno ya retirado no es un error (por ejemplo, un doble clic), pero tampoco debe ensuciar la auditoría.
            if (!diagnostico.Activo)
            {
                return Resultado.Ok();
            }

            var activos = consulta.Diagnosticos.Count(d => d.Activo);
            if (activos <= 1)
            {
                return Resultado.Falla(MensajeUnicoDiagnostico);
            }

            diagnostico.Activo = false;
            await db.SaveChangesAsync();

            await auditoria.RegistrarAsync(
                usuarioId,
                AccionesAuditoria.DiagnosticoRetirado,
                "Diagnostico",
                diagnostico.Id.ToString(CultureInfo.InvariantCulture),
                DetalleDeDiagnosticos(consulta, activos - 1));

            await transaccion.CommitAsync();
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsConflictoOFilaCambiada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeConflictoDiagnostico);
        }
    }
}
