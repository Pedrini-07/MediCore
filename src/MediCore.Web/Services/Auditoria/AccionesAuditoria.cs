namespace MediCore.Web.Services.Auditoria;

/// <summary>
/// Códigos de las acciones que se registran en la auditoría. Se agregan aquí a medida que cada módulo
/// necesite registrar algo (citas, ingresos, movimientos de inventario...).
/// </summary>
public static class AccionesAuditoria
{
    public const string LoginFallido = "LOGIN_FALLIDO";

    // Usuarios y roles (RF-03)
    public const string UsuarioCreado = "USUARIO_CREADO";
    public const string UsuarioRolCambiado = "USUARIO_ROL_CAMBIADO";
    public const string UsuarioActivado = "USUARIO_ACTIVADO";
    public const string UsuarioDesactivado = "USUARIO_DESACTIVADO";

    // Roles personalizados (T-49): se auditan el alta, el cambio de nombre y la eliminación. Los seis roles del sistema no se tocan.
    public const string RolCreado = "ROL_CREADO";
    public const string RolRenombrado = "ROL_RENOMBRADO";
    public const string RolEliminado = "ROL_ELIMINADO";

    // Médicos (RF-05)
    public const string MedicoCreado = "MEDICO_CREADO";
    public const string MedicoEspecialidadesCambiadas = "MEDICO_ESPECIALIDADES_CAMBIADAS";
    public const string MedicoActivado = "MEDICO_ACTIVADO";
    public const string MedicoDesactivado = "MEDICO_DESACTIVADO";

    // Pacientes (RF-04): se auditan el alta, la baja y la reactivación. El detalle lleva solo el nombre (datos ficticios, RNF-03).
    public const string PacienteCreado = "PACIENTE_CREADO";
    public const string PacienteActivado = "PACIENTE_ACTIVADO";
    public const string PacienteDesactivado = "PACIENTE_DESACTIVADO";

    // Citas (RF-08, RF-11): se auditan crear, cancelar y reprogramar. El detalle lleva paciente, médico y hora; al reprogramar, también el horario anterior (datos ficticios, RNF-03).
    public const string CitaCreada = "CITA_CREADA";
    public const string CitaCancelada = "CITA_CANCELADA";
    public const string CitaReprogramada = "CITA_REPROGRAMADA";

    // Consultas (RF-14): se audita el registro. El detalle lleva paciente, médico, cita y cuántos diagnósticos; NUNCA las notas ni el texto de los diagnósticos (RNF-03).
    public const string ConsultaRegistrada = "CONSULTA_REGISTRADA";

    // Diagnósticos (T-51): agregar, editar y retirar un diagnóstico de una consulta ya registrada. Es información clínica, así que cada cambio deja huella
    // (quién, cuándo y a qué paciente), pero el detalle NUNCA lleva el texto del diagnóstico, ni el anterior ni el nuevo (RNF-03).
    public const string DiagnosticoAgregado = "DIAGNOSTICO_AGREGADO";
    public const string DiagnosticoEditado = "DIAGNOSTICO_EDITADO";
    public const string DiagnosticoRetirado = "DIAGNOSTICO_RETIRADO";

    // Habitaciones y camas (RF-17): se auditan las bajas y reactivaciones de habitaciones y sacar una cama de servicio o volver a ponerla. El detalle lleva solo códigos.
    public const string HabitacionActivada = "HABITACION_ACTIVADA";
    public const string HabitacionDesactivada = "HABITACION_DESACTIVADA";
    public const string CamaEnServicio = "CAMA_EN_SERVICIO";
    public const string CamaFueraDeServicio = "CAMA_FUERA_DE_SERVICIO";

    // Catálogo de tipos de habitación (RF-17, T-49): se auditan las bajas y reactivaciones. El detalle lleva solo el nombre del tipo.
    public const string TipoHabitacionActivado = "TIPO_HABITACION_ACTIVADO";
    public const string TipoHabitacionDesactivado = "TIPO_HABITACION_DESACTIVADO";

    // Hospitalización (RF-18, RF-20): se auditan el ingreso y el egreso. El detalle lleva paciente y cama; ningún dato clínico (RNF-03).
    public const string IngresoRegistrado = "INGRESO_REGISTRADO";
    public const string EgresoRegistrado = "EGRESO_REGISTRADO";

    // Inventario de farmacia (RF-22, RF-23, RF-24): se auditan las bajas y reactivaciones de medicamentos, el alta de lotes y cada movimiento.
    // El detalle lleva medicamento, lote y unidades (con signo); nunca pacientes (RNF-03).
    public const string MedicamentoActivado = "MEDICAMENTO_ACTIVADO";
    public const string MedicamentoDesactivado = "MEDICAMENTO_DESACTIVADO";
    public const string LoteRegistrado = "LOTE_REGISTRADO";
    public const string EntradaDeInventario = "INVENTARIO_ENTRADA";
    public const string SalidaDeInventario = "INVENTARIO_SALIDA";
    public const string AjusteDeInventario = "INVENTARIO_AJUSTE";

    // Catálogo de especialidades (RF-06): se auditan las bajas y reactivaciones
    public const string EspecialidadActivada = "ESPECIALIDAD_ACTIVADA";
    public const string EspecialidadDesactivada = "ESPECIALIDAD_DESACTIVADA";
}
