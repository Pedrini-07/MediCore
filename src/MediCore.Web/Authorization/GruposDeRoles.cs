namespace MediCore.Web.Authorization;

/// <summary>
/// Combinaciones de roles que se repiten en varios controladores. Siguen la matriz de permisos de docs/decisiones.md (sección 3).
/// Se usan igual que un rol suelto: [Authorize(Roles = GruposDeRoles.ConsultaPersonalMedico)].
/// </summary>
public static class GruposDeRoles
{
    /// <summary>Quién puede consultar médicos, especialidades y horarios (el Administrador además los gestiona).</summary>
    public const string ConsultaPersonalMedico = Roles.Administrador + "," + Roles.Recepcion + "," + Roles.Medico;

    /// <summary>Quién puede ver la agenda (calendario de citas). Solo Recepción programa; el Médico ve únicamente sus propias citas (sección 3 de decisiones.md).</summary>
    public const string ConsultaAgenda = Roles.Administrador + "," + Roles.Recepcion + "," + Roles.Medico;

    /// <summary>Quién puede consultar pacientes (solo Recepción los registra y modifica). Farmacia y Dirección no entran (sección 3 de decisiones.md).</summary>
    public const string ConsultaPacientes = Roles.Administrador + "," + Roles.Recepcion + "," + Roles.Medico + "," + Roles.Enfermeria;

    /// <summary>Quién ve el tablero de camas y registra ingresos y egresos (sección 3 de decisiones.md). Las habitaciones y camas las administra solo el Administrador.</summary>
    public const string GestionHospitalizacion = Roles.Administrador + "," + Roles.Enfermeria;

    /// <summary>Quién puede consultar medicamentos, lotes, existencias y movimientos. Solo Farmacia los registra (sección 3 de decisiones.md): el Administrador únicamente consulta.</summary>
    public const string ConsultaInventario = Roles.Administrador + "," + Roles.Farmacia;

    /// <summary>Quién ve el dashboard de indicadores (RF-31, RF-32, CU-11): Dirección, que toma decisiones con él, y el Administrador. Es solo consulta.</summary>
    public const string ConsultaDashboard = Roles.Administrador + "," + Roles.Direccion;

    /// <summary>
    /// Cualquier persona con un rol del sistema. Sirve para lo que es de cada usuario y no depende de su función, como ver sus propias
    /// notificaciones (RF-30). Sigue exigiendo un rol: la guardia de ControladoresTests pide que toda acción declare quién la puede usar.
    /// </summary>
    public const string TodosLosRoles =
        Roles.Administrador + "," + Roles.Recepcion + "," + Roles.Medico + "," + Roles.Enfermeria + "," + Roles.Farmacia + "," + Roles.Direccion;
}
