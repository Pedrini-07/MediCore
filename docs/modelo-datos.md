# Modelo de datos

Propuesta base del equipo de desarrollo (el documento de análisis menciona 18 tablas pero no incluye el diagrama).
Mientras no exista un diagrama oficial, este documento es la referencia. **Se actualiza en cada etapa.**

Leyenda de estado: ✅ ya existe en la base de datos · ⏳ planificada.

## Diagrama

```mermaid
erDiagram
    AspNetUsers ||--o| Medicos : "es"
    Medicos ||--|{ MedicoEspecialidades : "tiene"
    Especialidades ||--o{ MedicoEspecialidades : "se asigna en"
    Medicos ||--o{ HorariosMedico : "define"
    Pacientes ||--o{ Citas : "agenda"
    Medicos ||--o{ Citas : "atiende"
    Citas ||--o| Consultas : "genera"
    Consultas ||--o{ Diagnosticos : "registra"
    Habitaciones ||--o{ Camas : "contiene"
    Camas ||--o{ Hospitalizaciones : "aloja"
    Pacientes ||--o{ Hospitalizaciones : "ingresa"
    Medicamentos ||--o{ Lotes : "tiene"
    Lotes ||--o{ MovimientosInventario : "registra"
    AspNetUsers ||--o{ Notificaciones : "recibe"
    AspNetUsers ||--o{ Auditoria : "genera"
    AspNetUsers ||--o{ Citas : "crea"
    AspNetUsers ||--o{ MovimientosInventario : "realiza"
```

## Tablas

| Tabla | Estado | Campos principales | Claves y restricciones |
|---|---|---|---|
| **AspNetUsers** (Identity) | ✅ | Email, PasswordHash, `NombreCompleto`, `Activo` | PK Id. Correo único. Un rol por usuario (AspNetUserRoles) |
| **AspNetRoles** (Identity) | ✅ | Name | Seis roles sembrados al arrancar |
| **Auditoria** | ✅ | Id, UsuarioId?, Accion, Entidad, EntidadId?, Fecha, Detalle? | PK Id (bigint). FK UsuarioId → AspNetUsers (Restrict). Índices: Fecha; (Entidad, EntidadId) |
| **Notificaciones** | ✅ | Id, UsuarioDestinoId, Tipo, Mensaje, Fecha, Leida, ClaveDeduplicacion?, EntidadTipo?, EntidadId? | PK Id (bigint). FK UsuarioDestinoId → AspNetUsers. **Índice único filtrado** (UsuarioDestinoId, ClaveDeduplicacion) donde `Leida = 0` y clave no nula (RN-06) |
| **Especialidades** | ✅ | Id, Nombre (máx. 100), Activa | PK Id. Índice único en Nombre (RF-06). Baja lógica con `Activa` |
| **Medicos** | ✅ | Id, UsuarioId, Activo | **Índice único** en UsuarioId (1 usuario = 1 médico). FK a AspNetUsers (Restrict). Nombre y correo se leen del usuario. Baja lógica |
| **MedicoEspecialidades** | ✅ | MedicoId, EspecialidadId | **Clave primaria compuesta** (MedicoId, EspecialidadId): no se repite una especialidad en un médico. FK a Medicos (Cascade) y a Especialidades (Restrict). Índice en EspecialidadId. Un médico activo tiene al menos una (lo exige el servicio) |
| **HorariosMedico** | ✅ | Id, MedicoId, DiaSemana (0 = domingo … 6 = sábado), HoraInicio, HoraFin (`time(0)`) | FK a Medicos (Cascade). CHECK HoraFin > HoraInicio y DiaSemana entre 0 y 6. **Índice único** (MedicoId, DiaSemana, HoraInicio). Varios bloques por día |
| **Pacientes** | ✅ | Id, Nombre (máx. 80), Apellidos (máx. 100), FechaNacimiento (`date`), Telefono (máx. 20), Correo? (máx. 256), Activo | PK Id. CHECK Nombre, Apellidos y Teléfono no vacíos y FechaNacimiento ≥ 1900-01-01. Índice **no único** (Apellidos, Nombre) para ordenar y buscar. **Sin índice único a propósito**: se permiten homónimos. Baja lógica. La edad no se guarda |
| **Citas** | ⏳ | Id, PacienteId, MedicoId, Inicio, Fin, Estado, FechaCreacion, CreadaPorId, RowVersion | FKs a Pacientes, Medicos, AspNetUsers. Índice (MedicoId, Inicio). CHECK Fin > Inicio (RN-01) |
| **Consultas** | ⏳ | Id, CitaId, Notas, FechaRegistro | **CitaId único** (RN-02) |
| **Diagnosticos** | ⏳ | Id, ConsultaId, Descripcion | FK a Consultas |
| **Habitaciones** | ⏳ | Id, Codigo, Tipo, Activa | Codigo único |
| **Camas** | ⏳ | Id, HabitacionId, Codigo, Estado | FK a Habitaciones. Único (HabitacionId, Codigo) |
| **Hospitalizaciones** | ⏳ | Id, PacienteId, CamaId, FechaIngreso, FechaEgreso? (nulo = activa) | FKs a Pacientes y Camas. **Índice único filtrado** en CamaId donde FechaEgreso es nulo (RN-03) |
| **Medicamentos** | ⏳ | Id, Nombre, StockMinimo, Activo | Nombre único. CHECK StockMinimo ≥ 0 |
| **Lotes** | ⏳ | Id, MedicamentoId, NumeroLote, FechaCaducidad, CantidadInicial | Único (MedicamentoId, NumeroLote) |
| **MovimientosInventario** | ⏳ | Id, LoteId, Tipo, Cantidad (con signo), Fecha, UsuarioId, Observacion? | FKs a Lotes y AspNetUsers. CHECK Cantidad ≠ 0 |
| *Pagos (opcional, RF-35)* | fuera de V1 | — | No se construye salvo que sobre tiempo |

## Decisiones de diseño

- **El stock no se guarda, se calcula.** El stock de un lote es la suma de sus movimientos (entrada positiva, salida negativa,
  ajuste con signo). Guardar un número y además los movimientos crearía dos fuentes de verdad que pueden desincronizarse
  (escenario E3 del documento). El alta de un lote genera automáticamente su movimiento de entrada inicial.
- **Muchos a muchos con tabla intermedia:** un médico tiene varias especialidades y una especialidad la tienen varios médicos; la tabla `MedicoEspecialidades` guarda cada pareja.
- **Un médico no duplica datos de su usuario:** nombre y correo viven solo en `AspNetUsers`; `Medicos` guarda el vínculo, la especialidad y el estado.
- **Baja lógica** (`Activo`) en pacientes, médicos, medicamentos y usuarios: con historial no se borra físicamente.
- **La edad se calcula, no se guarda.** Se obtiene de la fecha de nacimiento y la fecha de hoy cada vez que se consulta; un número guardado quedaría mal en cada cumpleaños (misma idea que el stock). La fecha de nacimiento es `date` (sin hora) para que no la corra un día ninguna conversión de zona horaria.
- **Pacientes homónimos:** dos pacientes pueden compartir nombre, apellidos y fecha de nacimiento; solo el `Id` identifica a un paciente. La lista muestra teléfono y correo para distinguirlos.
- **Hora local** (`datetime2` sin zona): un solo hospital, sin husos horarios.
- **Nombres de tablas:** plural en español (`Citas`); `Auditoria` se conserva en singular por ser un sustantivo colectivo.
- **Longitudes explícitas** en todos los textos y campos opcionales marcados con `?` (RNF-04).

## Cómo se protege cada regla

| Regla | Servicio | Base de datos | Prueba |
|---|---|---|---|
| RN-01 Citas sin traslape y dentro de horario | Validación dentro de transacción serializable | Índice + RowVersion | ⏳ Etapa 2 |
| RN-02 Una consulta por cita | ConsultaService | UNIQUE en CitaId | ⏳ Etapa 3 |
| RN-03 Una cama, una hospitalización activa | Ingreso y egreso en transacción | Índice único filtrado | ⏳ Etapa 4 |
| RN-04 / RN-05 Stock por lote, no negativo, sin lotes vencidos | InventarioService | CHECK Cantidad ≠ 0 | ⏳ Etapa 5 |
| RN-06 Notificaciones sin duplicados | NotificacionService | Índice único filtrado | ✅ Etapa 0 |
| RN-07 Permisos por rol | Política global + `[Authorize(Roles)]` por acción | — | ✅ Anónimos (Etapa 0); ✅ Usuarios, Especialidades, Médicos y Pacientes por rol; guardián por reflexión (1A, 1B y 1C). Los demás módulos se suman al crearse |
| RN-08 Auditoría de acciones críticas | AuditService | — | ✅ Etapa 0 (servicio y login fallido); ✅ 1A (usuarios y bajas de especialidades); ✅ 1B (alta, cambio de especialidad y baja de médicos); ✅ 1C (alta, baja y reactivación de pacientes) |
| Especialidad: nombre único | EspecialidadService (revisa antes de guardar) | Índice único en `Nombre` | ✅ 1A |
| Un solo administrador no puede quedarse sin acceso | UsuarioService (no desactivarse ni cambiarse el rol) | — | ✅ 1A |
| Un usuario, un perfil de médico (RF-05) | MedicoService (revisa antes y traduce el choque simultáneo en un mensaje) | Índice único en `UsuarioId` | ✅ 1B |
| Solo usuarios activos con rol Médico pueden ser médicos | MedicoService | — | ✅ 1B |
| Un usuario vinculado a un médico no cambia de rol | UsuarioService | — | ✅ 1B |
| Una especialidad con médicos activos no se desactiva; un médico no se reactiva con alguna especialidad desactivada | EspecialidadService / MedicoService | — | ✅ 1B |
| Un médico tiene al menos una especialidad, sin repetir ninguna (RF-05, T-27) | MedicoService (valida la selección y que las que se agregan estén activas) | Clave primaria compuesta (MedicoId, EspecialidadId) | ✅ 1B |
| Horario: medias horas, fin posterior al inicio, sin empalmes (RF-07) | HorarioMedicoService | CHECK de horas y de día; índice único (médico, día, inicio) | ✅ 1B |
| Paciente: datos obligatorios, fecha de nacimiento posible y teléfono con formato (RF-04) | PacienteService (limpia espacios; revisa largos, fecha no futura ni anterior a 1900, teléfono de 7 a 15 dígitos y correo) | CHECK de no vacíos y de fecha mínima | ✅ 1C |
| Solo Recepción registra, edita y da de baja pacientes (RN-07) | `[Authorize(Roles = Recepcion)]` en cada acción de escritura | — | ✅ 1C |
| Dar de baja a un paciente con citas futuras o hospitalización activa | Se define en las Etapas 2 y 4 (hoy esas tablas no existen) | — | ⏳ Etapas 2 y 4 |
