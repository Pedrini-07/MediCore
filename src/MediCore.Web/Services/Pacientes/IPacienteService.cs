using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Pacientes;

/// <summary>Lo que se muestra de un paciente. <see cref="Edad"/> se calcula al consultar; no se guarda.</summary>
public record PacienteResumen(
    int Id,
    string Nombre,
    string Apellidos,
    DateOnly FechaNacimiento,
    int Edad,
    string Telefono,
    string? Correo,
    bool Activo)
{
    public string NombreCompleto => $"{Nombre} {Apellidos}";
}

/// <summary>Datos para registrar o editar un paciente. El servicio los limpia y valida; no confía en el formulario.</summary>
public record DatosPaciente(string Nombre, string Apellidos, DateOnly FechaNacimiento, string Telefono, string? Correo);

/// <summary>Registro de pacientes (RF-04): registrar, consultar, editar y dar de baja (datos ficticios).</summary>
public interface IPacienteService
{
    /// <summary>
    /// Lista ordenada por apellidos y nombre. Por defecto solo los activos. <paramref name="busqueda"/> filtra por parte del
    /// nombre completo, del teléfono o del correo.
    /// </summary>
    Task<Paginado<PacienteResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cuántos pacientes dados de baja coinciden con la búsqueda. Sirve para avisar que la lista los está ocultando
    /// (sin ese aviso, un paciente dado de baja parece "perdido").
    /// </summary>
    Task<int> ContarDadosDeBajaAsync(string? busqueda, CancellationToken cancellationToken = default);

    Task<PacienteResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Registra un paciente activo y deja el alta en la auditoría. No impide homónimos.</summary>
    Task<Resultado> CrearAsync(DatosPaciente datos, string actorId, CancellationToken cancellationToken = default);

    /// <summary>Corrige los datos de un paciente (también si está dado de baja). No se audita (no es una acción crítica).</summary>
    Task<Resultado> ActualizarAsync(int id, DatosPaciente datos, CancellationToken cancellationToken = default);

    /// <summary>
    /// Da de baja (baja lógica) o reactiva a un paciente y lo deja en la auditoría. No se puede dar de baja a un paciente con
    /// citas programadas a futuro (primero se cancelan o se reprograman) ni con una hospitalización activa (primero se registra su egreso).
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId, CancellationToken cancellationToken = default);
}
