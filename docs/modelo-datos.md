# Modelo de datos

Propuesta base del equipo de desarrollo (el documento de análisis menciona 18 tablas pero no incluye el diagrama).
Mientras no exista un diagrama oficial, este documento es la referencia. **Se actualiza en cada etapa.**

Leyenda de estado: ✅ ya existe en la base de datos · ⏳ planificada.

## Diagrama

```mermaid
erDiagram
    AspNetUsers ||--o| Medicos : "es"
    Especialidades ||--o{ Medicos : "tiene"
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
| **Medicos** | ⏳ | Id, UsuarioId, EspecialidadId, Activo | UsuarioId único (1 usuario = 1 médico). FK a Especialidades |
| **HorariosMedico** | ⏳ | Id, MedicoId, DiaSemana, HoraInicio, HoraFin | FK a Medicos. CHECK HoraFin > HoraInicio. Varios bloques por día permitidos |
| **Pacientes** | ⏳ | Id, Nombre, Apellidos, FechaNacimiento, Telefono, Correo?, Activo | Baja lógica |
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
- **Baja lógica** (`Activo`) en pacientes, médicos, medicamentos y usuarios: con historial no se borra físicamente.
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
| RN-07 Permisos por rol | Política global + `[Authorize(Roles)]` por acción | — | ✅ Anónimos (Etapa 0); ✅ Usuarios y Especialidades por rol; guardián por reflexión (1A). Los demás módulos se suman al crearse |
| RN-08 Auditoría de acciones críticas | AuditService | — | ✅ Etapa 0 (servicio y login fallido); ✅ 1A (usuarios y bajas de especialidades) |
| Especialidad: nombre único | EspecialidadService (revisa antes de guardar) | Índice único en `Nombre` | ✅ 1A |
| Un solo administrador no puede quedarse sin acceso | UsuarioService (no desactivarse ni cambiarse el rol) | — | ✅ 1A |
