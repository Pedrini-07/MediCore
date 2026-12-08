using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Consultas;

/// <summary>Lo que el médico captura en el formulario. <paramref name="Diagnosticos"/> trae las cajas tal cual (las vacías se ignoran).</summary>
public record NuevaConsulta(int CitaId, string? Notas, IReadOnlyCollection<string?> Diagnosticos);

/// <summary>
/// La cita sobre la que se va a registrar una consulta, con lo que la pantalla necesita mostrar. <see cref="MotivoNoRegistrable"/> trae la
/// explicación cuando la consulta ya no se puede (o todavía no se puede) registrar; es nulo si sí se puede.
/// <see cref="Edad"/> es la edad del paciente el día de la cita.
/// </summary>
public record CitaParaConsulta(
    int CitaId,
    int PacienteId,
    string Paciente,
    int Edad,
    DateTime Inicio,
    EstadoCita Estado,
    string? MotivoNoRegistrable)
{
    public bool SePuedeRegistrar => MotivoNoRegistrable is null;
}

/// <summary>Una fila de "Mis consultas".</summary>
public record ResumenDeConsulta(
    int Id,
    int CitaId,
    string Paciente,
    DateTime FechaCita,
    DateTime FechaRegistro,
    IReadOnlyList<string> Diagnosticos);

/// <summary>Un diagnóstico de una consulta, tal como lo muestra la pantalla.</summary>
public record DiagnosticoDeConsulta(int Id, string Descripcion);

/// <summary>
/// Una consulta completa, con sus notas y diagnósticos (RF-14, RF-15). <see cref="Diagnosticos"/> son los activos (del más viejo al más nuevo) y
/// <see cref="Retirados"/> los que el médico retiró (T-51), que solo se muestran aparte. <see cref="MotivoNoModificable"/> trae la explicación
/// cuando los diagnósticos ya no se pueden cambiar (el perfil del médico está dado de baja); es nulo si sí se pueden.
/// </summary>
public record DetalleDeConsulta(
    int Id,
    int CitaId,
    int PacienteId,
    string Paciente,
    int Edad,
    string Medico,
    DateTime FechaCita,
    DateTime FechaRegistro,
    string Notas,
    IReadOnlyList<DiagnosticoDeConsulta> Diagnosticos,
    IReadOnlyList<DiagnosticoDeConsulta> Retirados,
    string? MotivoNoModificable)
{
    public bool SePuedeModificar => MotivoNoModificable is null;

    /// <summary>Se ofrece "Agregar" mientras no se llegue al tope de diagnósticos activos.</summary>
    public bool SePuedeAgregar => SePuedeModificar && Diagnosticos.Count < DiagnosticoConfiguration.MaximoPorConsulta;

    /// <summary>Se ofrece "Retirar" solo si queda más de uno: una consulta siempre conserva al menos un diagnóstico activo.</summary>
    public bool SePuedeRetirar => SePuedeModificar && Diagnosticos.Count > 1;
}

/// <summary>
/// Un diagnóstico para mostrar su formulario de edición. <see cref="MotivoNoEditable"/> trae la explicación cuando ya no se puede editar
/// (está retirado, o el perfil del médico está dado de baja); es nulo si sí se puede.
/// </summary>
public record DiagnosticoParaEditar(
    int Id,
    int ConsultaId,
    string Paciente,
    DateTime FechaCita,
    string Descripcion,
    string? MotivoNoEditable)
{
    public bool SePuedeEditar => MotivoNoEditable is null;
}

/// <summary>
/// Registro y consulta de consultas médicas (RF-14, RF-15, RF-16, CU-06). Cada método recibe el id del USUARIO que tiene la sesión
/// abierta y solo trabaja con las citas y consultas de SU perfil de médico: una consulta ajena se trata como inexistente (RF-16).
/// El registro se audita (RF-34), sin guardar el contenido clínico en la auditoría (RNF-03).
/// <para>
/// Una vez registrada, las NOTAS de la consulta no cambian, pero sus diagnósticos sí se pueden agregar, editar y retirar (T-51). Retirar es una
/// baja lógica: el diagnóstico se conserva y se muestra aparte. Esas tres operaciones tienen las mismas reglas: solo el médico de la cita, con su
/// perfil activo; entre 1 y 10 diagnósticos activos; sin repetidos dentro de la consulta (sin distinguir mayúsculas); todo en una transacción serializable
/// junto con su auditoría (RNF-05), de modo que dos pestañas a la vez no pueden dejar la consulta sin diagnósticos ni con uno repetido.
/// </para>
/// </summary>
public interface IConsultaService
{
    /// <summary>
    /// La cita (solo si es del médico indicado) con el motivo por el que no se puede registrar su consulta, si lo hay.
    /// Nulo si la cita no existe o es de otro médico: no se distingue, para no revelar que existe.
    /// </summary>
    Task<CitaParaConsulta?> ObtenerParaRegistrarAsync(int citaId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registra la consulta de una cita (RF-14) con sus diagnósticos (RF-15). Falla si: faltan notas o diagnósticos o pasan los largos permitidos,
    /// la cita no es de este médico, su perfil está dado de baja, la cita está cancelada o ya tiene consulta (RN-02), o todavía no llega
    /// el día de la cita (se puede registrar el mismo día aunque la hora ya pasó, o días después). Todo (consulta, diagnósticos, cita
    /// Atendida y auditoría) va en una sola transacción (RNF-05); si dos intentos chocan, solo uno gana.
    /// </summary>
    Task<Resultado> RegistrarAsync(NuevaConsulta datos, string usuarioId);

    /// <summary>La consulta completa, solo si es de una cita de este médico (RF-16). Nulo si no existe o es ajena.</summary>
    Task<DetalleDeConsulta?> ObtenerAsync(int consultaId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Las consultas de este médico, de la cita más reciente a la más antigua, paginadas (RNF-06). <paramref name="busqueda"/> filtra por
    /// nombre del paciente. Los diagnósticos que se listan son solo los activos.
    /// </summary>
    Task<Paginado<ResumenDeConsulta>> ListarAsync(
        string usuarioId, string? busqueda, int pagina, CancellationToken cancellationToken = default);

    /// <summary>
    /// Un diagnóstico (activo o retirado) para editarlo, solo si es de una consulta de este médico. Nulo si no existe o es ajeno (RF-16).
    /// </summary>
    Task<DiagnosticoParaEditar?> ObtenerDiagnosticoAsync(int diagnosticoId, string usuarioId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Agrega un diagnóstico a una consulta ya registrada. Falla si el texto está vacío o pasa del largo permitido, ya hay diez activos, el texto
    /// repite uno activo de la misma consulta, la consulta no es de este médico, o su perfil está dado de baja. Se audita (<c>DIAGNOSTICO_AGREGADO</c>).
    /// </summary>
    Task<Resultado> AgregarDiagnosticoAsync(int consultaId, string? descripcion, string usuarioId);

    /// <summary>
    /// Cambia el texto de un diagnóstico activo. Mismas reglas que al agregar (el repetido se busca entre los OTROS diagnósticos activos).
    /// Dejarlo igual no es un error, pero no se audita. El texto anterior se sobrescribe. Se audita (<c>DIAGNOSTICO_EDITADO</c>).
    /// </summary>
    Task<Resultado> EditarDiagnosticoAsync(int diagnosticoId, string? descripcion, string usuarioId);

    /// <summary>
    /// Retira un diagnóstico (baja lógica: se conserva y se muestra aparte). Falla si es el ÚNICO activo de la consulta (siempre queda al menos
    /// uno), si no es de este médico o si su perfil está dado de baja. Retirar uno ya retirado no es un error y no se audita.
    /// Se audita (<c>DIAGNOSTICO_RETIRADO</c>).
    /// </summary>
    Task<Resultado> RetirarDiagnosticoAsync(int diagnosticoId, string usuarioId);
}
