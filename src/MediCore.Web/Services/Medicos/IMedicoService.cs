using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Medicos;

/// <summary>
/// Un médico tal como se muestra en las listas. <see cref="UsuarioActivo"/> avisa si la cuenta con la que
/// inicia sesión está desactivada (el perfil de médico puede seguir activo).
/// </summary>
public record MedicoResumen(
    int Id,
    string UsuarioId,
    string Nombre,
    string Correo,
    IReadOnlyList<EspecialidadResumen> Especialidades,
    bool Activo,
    bool UsuarioActivo)
{
    /// <summary>Las especialidades en una línea ("Cardiología, Medicina interna"), para encabezados y mensajes.</summary>
    public string EspecialidadesTexto => string.Join(", ", Especialidades.Select(e => e.Nombre));

    /// <summary>¿Puede recibir citas nuevas? Hace falta que el perfil esté activo Y que su cuenta de usuario también lo esté.</summary>
    public bool Disponible => Activo && UsuarioActivo;
}

/// <summary>Un usuario con rol Médico que todavía no tiene perfil de médico (candidato para vincular).</summary>
public record UsuarioDisponible(string Id, string Nombre, string Correo);

public record NuevoMedico(string UsuarioId, IReadOnlyCollection<int> EspecialidadIds);

/// <summary>
/// Lo único que se edita de un médico son sus especialidades (el usuario vinculado no cambia).
/// <paramref name="EspecialidadIds"/> es el conjunto COMPLETO que debe quedar, no solo lo que cambió.
/// </summary>
public record EdicionMedico(int Id, IReadOnlyCollection<int> EspecialidadIds);

/// <summary>Registro de médicos y sus especialidades (RF-05). Las operaciones de escritura se auditan (RF-34).</summary>
public interface IMedicoService
{
    /// <summary>
    /// Lista ordenada por nombre. Por defecto solo los activos; <paramref name="busqueda"/> filtra por nombre,
    /// correo o cualquiera de sus especialidades.
    /// </summary>
    Task<Paginado<MedicoResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default);

    Task<MedicoResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>El perfil de médico de un usuario (por ejemplo, de quien inició sesión), o nulo si ese usuario no tiene perfil.</summary>
    Task<MedicoResumen?> ObtenerPorUsuarioAsync(string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>Todos los médicos con perfil activo, ordenados por nombre y sin paginar (para elegir de una lista, como en la agenda).</summary>
    Task<IReadOnlyList<MedicoResumen>> ListarActivosAsync(CancellationToken cancellationToken = default);

    /// <summary>Cuántos médicos están dados de baja (la lista normal los oculta; sirve para avisarlo).</summary>
    Task<int> ContarDadosDeBajaAsync(CancellationToken cancellationToken = default);

    /// <summary>Usuarios activos con rol Médico que aún no tienen perfil de médico, ordenados por nombre.</summary>
    Task<IReadOnlyList<UsuarioDisponible>> ListarUsuariosDisponiblesAsync(CancellationToken cancellationToken = default);

    /// <summary>Crea el perfil con al menos una especialidad, todas activas.</summary>
    Task<Resultado> CrearAsync(NuevoMedico datos, string actorId);

    /// <summary>
    /// Deja al médico exactamente con las especialidades indicadas (agrega las nuevas y quita las que faltan).
    /// Debe quedar al menos una y las que se agregan deben estar activas.
    /// </summary>
    Task<Resultado> CambiarEspecialidadesAsync(EdicionMedico datos, string actorId);

    /// <summary>
    /// Da de baja o reactiva el perfil de médico. No toca la cuenta de usuario. No se puede dar de baja a un médico con citas
    /// programadas a futuro: primero se cancelan o se reprograman.
    /// </summary>
    Task<Resultado> CambiarEstadoAsync(int id, bool activo, string actorId);
}
