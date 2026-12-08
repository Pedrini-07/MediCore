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
    TiposHabitacion ||--o{ Habitaciones : "clasifica"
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

## Cómo se relacionan los diagnósticos

`Diagnosticos` no tiene datos de la persona ni del médico: cuelga de **una consulta**, y desde ella se llega al resto. Cada flecha es una llave foránea (FK).

```mermaid
erDiagram
    Pacientes ||--o{ Citas : "tiene (PacienteId)"
    Medicos ||--o{ Citas : "atiende (MedicoId)"
    AspNetUsers ||--o| Medicos : "es (UsuarioId, único)"
    AspNetUsers ||--o{ Citas : "programa (CreadaPorId)"
    Citas ||--o| Consultas : "genera (CitaId, único)"
    Consultas ||--|{ Diagnosticos : "registra (ConsultaId)"
    Medicos ||--|{ MedicoEspecialidades : "tiene"
    Especialidades ||--o{ MedicoEspecialidades : "se asigna en"

    Diagnosticos {
        int Id PK
        int ConsultaId FK
        string Descripcion "máx. 200, no vacía"
        bool Activo "falso = retirado (baja lógica, T-51)"
    }
    Consultas {
        int Id PK
        int CitaId FK "único: una consulta por cita (RN-02)"
        string Notas "máx. 2000, no vacías"
        datetime FechaRegistro
    }
    Citas {
        int Id PK
        int PacienteId FK
        int MedicoId FK
        datetime Inicio
        datetime Fin
        string Estado "Programada, Cancelada o Atendida"
        string CreadaPorId FK
    }
```

Cómo leerlo:

- **Una consulta tiene de 1 a 10 diagnósticos activos** (regla del servicio) y cada diagnóstico pertenece a una sola consulta. Los **retirados** (`Activo` en falso, T-51) se conservan pero no cuentan para ese límite. Por eso `Diagnosticos` lleva la llave `ConsultaId`. Si alguna vez se borrara una consulta, sus diagnósticos se borrarían con ella (cascada), porque no tienen sentido solos.
- **Una cita genera como máximo una consulta (1 a 1).** La llave `CitaId` está en `Consultas` y es única, así la base de datos misma impide una segunda consulta para la misma cita.
- **El paciente y el médico están en la cita, no en el diagnóstico.** Para saber de quién es un diagnóstico se sigue el camino `Diagnosticos → Consultas → Citas → Pacientes` (y `→ Medicos → AspNetUsers` para el nombre del médico). Así los datos de la persona viven en un solo lugar.
- **Solo el médico de la cita** registra y ve sus diagnósticos (RN-07); se filtra por `Citas.MedicoId` dentro de la consulta SQL.
- **Son parte del expediente:** las notas no se editan ni se borran; los diagnósticos se editan y se retiran (baja lógica, T-51) pero la fila nunca se borra, y la auditoría no copia su contenido (RNF-03).

### ¿Y los lotes? `Diagnosticos` y `Lotes` no están relacionadas

Pregunta que puede hacer el profesor: **en la V1 no hay ninguna relación entre `Diagnosticos` y `Lotes`**, ni directa ni a través de otras tablas del negocio. Son dos mundos separados; solo conviven en el Dashboard, que muestra los indicadores de citas y de existencias críticas uno al lado del otro, sin cruzarlos:

| Mundo clínico | Mundo de farmacia |
|---|---|
| `Pacientes` → `Citas` → `Consultas` → `Diagnosticos` | `Medicamentos` → `Lotes` → `MovimientosInventario` |

- **Lo único que tienen en común es la tabla de usuarios** (`AspNetUsers`): `Citas.CreadaPorId`, `Medicos.UsuarioId` y `MovimientosInventario.UsuarioId` apuntan a ella. Eso solo responde «quién hizo qué»; no conecta un diagnóstico con un lote.
- **Un diagnóstico no dice qué medicamento se indicó**, y **una salida de inventario no dice a qué paciente, consulta ni diagnóstico se surtió**.
- **Es a propósito.** El documento de análisis no pide esa relación (RF-14 y RF-15 son consultas y diagnósticos; RF-22 a RF-28 son medicamentos, lotes y existencias), y T-39 decidió que las salidas **no se ligan a pacientes**: mezclaría datos clínicos con el inventario (RNF-03) y el stock se controla por lote (RN-04), no por paciente.
- **Si el profesor quisiera esa relación** haría falta una tabla nueva de recetas (qué medicamento se indica en una consulta) y, opcionalmente, que la salida del lote apunte a esa receta. Sería un cambio de alcance de la V1: no está construido y se consulta antes de hacerlo.

## Tablas

| Tabla | Estado | Campos principales | Claves y restricciones |
|---|---|---|---|
| **AspNetUsers** (Identity) | ✅ | Email, PasswordHash, `NombreCompleto`, `Activo` | PK Id. Correo único. Un rol por usuario (AspNetUserRoles) |
| **AspNetRoles** (Identity) | ✅ | Name | Seis roles del sistema sembrados al arrancar, más los roles **personalizados** que agrega el Administrador (máximo 20; T-49). Los seis del sistema no se renombran ni se eliminan: sus permisos están en el código por nombre (RN-07) |
| **Auditoria** | ✅ | Id, UsuarioId?, Accion, Entidad, EntidadId?, Fecha, Detalle? | PK Id (bigint). FK UsuarioId → AspNetUsers (Restrict). Índices: Fecha; (Entidad, EntidadId) |
| **Notificaciones** | ✅ | Id, UsuarioDestinoId, Tipo, Mensaje, Fecha, Leida, **Descartada**, ClaveDeduplicacion?, EntidadTipo?, EntidadId? | PK Id (bigint). FK UsuarioDestinoId → AspNetUsers. **Índice único filtrado** (UsuarioDestinoId, ClaveDeduplicacion) donde `Leida = 0` y clave no nula (RN-06). **Baja lógica con `Descartada`** (T-49): la persona descarta un aviso de su bandeja y la fila se conserva (no toca `Leida`, para que la deduplicación siga funcionando). Desde la 2B se llena con avisos de citas (`CITA_PROGRAMADA`, `CITA_CANCELADA`, `CITA_REPROGRAMADA`; EntidadTipo `Cita`, EntidadId = id de la cita) y la bandeja las lista y marca como leídas. Desde la 5B, con alertas de inventario: `STOCK_MINIMO` (EntidadTipo `Medicamento`, clave `STOCK_MINIMO:{medicamento}:{Bajo o SinExistencias}:{aaaammdd}`) y `CADUCIDAD_PROXIMA` (EntidadTipo `Lote`, clave `CADUCIDAD_PROXIMA:{lote}:{aaaammdd}`); la fecha en la clave limita a un aviso por situación y por día (T-44). Sin cambios de esquema |
| **Especialidades** | ✅ | Id, Nombre (máx. 100), Activa | PK Id. Índice único en Nombre (RF-06). Baja lógica con `Activa` |
| **Medicos** | ✅ | Id, UsuarioId, Activo | **Índice único** en UsuarioId (1 usuario = 1 médico). FK a AspNetUsers (Restrict). Nombre y correo se leen del usuario. Baja lógica |
| **MedicoEspecialidades** | ✅ | MedicoId, EspecialidadId | **Clave primaria compuesta** (MedicoId, EspecialidadId): no se repite una especialidad en un médico. FK a Medicos (Cascade) y a Especialidades (Restrict). Índice en EspecialidadId. Un médico activo tiene al menos una (lo exige el servicio) |
| **HorariosMedico** | ✅ | Id, MedicoId, DiaSemana (0 = domingo … 6 = sábado), HoraInicio, HoraFin (`time(0)`) | FK a Medicos (Cascade). CHECK HoraFin > HoraInicio y DiaSemana entre 0 y 6. **Índice único** (MedicoId, DiaSemana, HoraInicio). Varios bloques por día |
| **Pacientes** | ✅ | Id, Nombre (máx. 80), Apellidos (máx. 100), FechaNacimiento (`date`), Telefono (máx. 20), Correo? (máx. 256), Activo | PK Id. CHECK Nombre, Apellidos y Teléfono no vacíos y FechaNacimiento ≥ 1900-01-01. Índice **no único** (Apellidos, Nombre) para ordenar y buscar. **Sin índice único a propósito**: se permiten homónimos. Baja lógica. La edad no se guarda |
| **Citas** | ✅ | Id, PacienteId, MedicoId, Inicio, Fin (`datetime2(0)`), Estado (texto: Programada, Cancelada, Atendida), FechaCreacion, CreadaPorId, RowVersion | FKs a Pacientes, Medicos y AspNetUsers (todas Restrict: nada se borra). CHECK Fin > Inicio y CHECK de Estado (solo los tres valores). **Índice único filtrado** `UX_Citas_MedicoId_Inicio_Programada` en (MedicoId, Inicio) donde Estado = 'Programada' (RN-01): una cancelada libera su horario. Índice no único (PacienteId, Inicio). `RowVersion` detecta ediciones simultáneas: al cancelar o reprogramar solo se guarda si la cita sigue como la vio la persona (T-31, 2B) |
| **Consultas** | ✅ | Id, CitaId, Notas (máx. 2000), FechaRegistro (`datetime2(0)`) | FK CitaId → Citas (Restrict: nada se borra). **Índice único** `UX_Consultas_CitaId` en CitaId (RN-02, T-33). CHECK Notas no vacías. Se crea en la Etapa 3 y **no se edita ni se borra** en la V1. Al registrarla, la cita pasa a `Atendida` |
| **Diagnosticos** | ✅ | Id, ConsultaId, Descripcion (máx. 200), **Activo** | FK ConsultaId → Consultas (Cascade: no existen sin su consulta; hoy nada borra consultas). CHECK Descripción no vacía. Índice por la FK (EF). **Sin índice único**: los repetidos entre activos de una consulta los rechaza el servicio. **Baja lógica con `Activo`** (T-51): retirar un diagnóstico lo deja en falso y se conserva; la migración `AgregaBajaDeDiagnosticos` dejó los que ya existían como activos |
| **TiposHabitacion** | ✅ | Id, Nombre (máx. 50), Activo | PK Id. **Índice único** `IX_TiposHabitacion_Nombre` (sin distinguir mayúsculas). CHECK Nombre no vacío. Baja lógica con `Activo`: no se da de baja un tipo que usan habitaciones activas. Los tres tipos de siempre (General, Individual, Cuidados intensivos) los crea la migración. T-49 |
| **Habitaciones** | ✅ | Id, Codigo (máx. 20), **TipoHabitacionId**, Activa | PK Id. **Índice único** `IX_Habitaciones_Codigo` (sin distinguir mayúsculas). CHECK Codigo no vacío. **FK TipoHabitacionId → TiposHabitacion (Restrict)**: el tipo ya no es un texto repetido en cada fila, sino una referencia al catálogo (normalización, T-49). Baja lógica con `Activa` (T-36). Etapa 4 |
| **Camas** | ✅ | Id, HabitacionId, Codigo (máx. 20), Activa | FK HabitacionId → Habitaciones (Restrict: nada se borra). **Índice único** `UX_Camas_HabitacionId_Codigo` (la "A" puede existir en habitaciones distintas). CHECK Codigo no vacío. **No guarda si está ocupada**: eso se calcula a partir de las hospitalizaciones (T-36); `Activa = false` es "fuera de servicio". Etapa 4 |
| **Hospitalizaciones** | ✅ | Id, PacienteId, CamaId, FechaIngreso, FechaEgreso? (nulo = activa) (`datetime2(0)`), RowVersion | FKs a Pacientes y Camas (Restrict: nada se borra). **Dos índices únicos filtrados** donde `FechaEgreso IS NULL`: `UX_Hospitalizaciones_CamaId_Activa` (una cama, una hospitalización activa; RN-03) y `UX_Hospitalizaciones_PacienteId_Activa` (un paciente, una cama a la vez). CHECK `FechaEgreso` nula o ≥ `FechaIngreso`. `RowVersion` para el egreso simultáneo (T-37). Etapa 4 |
| **Medicamentos** | ✅ | Id, Nombre (máx. 150), StockMinimo, Activo | **Índice único** `IX_Medicamentos_Nombre` (sin distinguir mayúsculas). CHECK Nombre no vacío y CHECK StockMinimo entre 0 y 1,000,000. No se borran: baja lógica con `Activo` (T-38). Se crea en la Etapa 5A |
| **Lotes** | ✅ | Id, MedicamentoId, NumeroLote (máx. 50), FechaCaducidad (`date`), CantidadInicial | FK MedicamentoId → Medicamentos (Restrict: nada se borra). **Índice único** `UX_Lotes_Medicamento_Numero` en (MedicamentoId, NumeroLote). CHECK NumeroLote no vacío y CHECK CantidadInicial entre 1 y 1,000,000. No se editan (T-39). Las existencias **no** se guardan: son la suma de sus movimientos (T-38) |
| **MovimientosInventario** | ✅ | Id (`bigint`), LoteId, Tipo (texto: Entrada, Salida, Ajuste), Cantidad (con signo), Fecha (`datetime2(0)`), UsuarioId, Observacion? (máx. 300) | FKs a Lotes y AspNetUsers (Restrict: son historial). CHECK de Tipo; **CHECK del signo** (entrada > 0, salida < 0, ajuste ≠ 0) `CK_Movimientos_Cantidad_Signo`; CHECK de máximo ±1,000,000; **CHECK de motivo** en los ajustes `CK_Movimientos_Ajuste_Con_Motivo`. Índice (LoteId, Fecha) que incluye Cantidad: acelera la suma de existencias y bloquea el rango en las transacciones serializables (T-40). Nunca se editan ni se borran |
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
- **El estado de la cita se guarda como texto** (`Programada`, `Cancelada`, `Atendida`), no como número: al leer la tabla se entiende sin tener que recordar qué significa el 2. Un CHECK impide cualquier otro valor.
- **Una cita cancelada no se borra**: queda en la tabla (historial y auditoría) pero deja libre su horario. Por eso el índice único de (MedicoId, Inicio) es *filtrado* y solo mira las citas `Programada`.
- **Todas las citas duran 30 minutos y empiezan en punto o y media**, así que cualquier empalme entre dos citas de un médico es, en la práctica, "dos citas que empiezan a la misma hora": justo lo que el índice único detecta. La regla general de empalme (inicio < fin de la otra y fin > inicio de la otra) la revisa el servicio.
- **Una cita, una consulta (1 a 1):** la llave foránea está del lado de `Consultas` (`CitaId`) y lleva un índice único; así la base de datos misma impide una segunda consulta para la cita (RN-02). `Citas` no guarda nada de la consulta, solo su estado `Atendida`.
- **Los diagnósticos son filas aparte (1 a muchos)** y no un texto con comas dentro de la consulta: se cuentan, se limitan (de 1 a 10 activos, cada uno de hasta 200 caracteres), se pueden editar y retirar uno por uno (T-51) y más adelante se podrían buscar o contar sin cortar cadenas.
- **Las notas y los diagnósticos son datos clínicos (ficticios):** solo los ve el médico de la cita y la auditoría **no los copia** (RNF-03); guarda quién, a qué paciente y cuándo.
- **La ocupación de una cama se calcula, no se guarda.** Una cama está ocupada si tiene una hospitalización sin fecha de egreso; así registrar el egreso libera la cama en la misma operación y nunca hay dos datos que discrepen (misma idea que el stock y la edad). El porcentaje de ocupación = ocupadas ÷ camas en servicio (T-36).
- **Una hospitalización cerrada se conserva:** el egreso solo llena `FechaEgreso`; la fila queda como historial. Por eso los índices únicos de arriba son *filtrados* y solo miran las activas.
- **El dashboard no tiene tablas propias** (Etapa 6, T-45): cada cifra se calcula al abrir la pantalla con consultas sobre `Citas` (agrupadas por estado, por el día de `Inicio`), `Camas` y `Hospitalizaciones` (ocupación) y los lotes y movimientos (existencias críticas). No hay migración. Guardar "indicadores" crearía otro número que mantener sincronizado.
- **Los tipos de habitación son una tabla, no un texto (normalización, T-49).** Antes `Habitaciones.Tipo` repetía "General" o "Individual" en cada fila y la lista permitida estaba fija en el código y en un CHECK; para agregar un tipo había que cambiar el programa. Ahora `TiposHabitacion` guarda cada tipo una sola vez y `Habitaciones` apunta a él con `TipoHabitacionId`: renombrar un tipo cambia todas sus habitaciones a la vez, y un tipo nuevo es una fila, no un cambio de código. La migración copia el tipo de cada habitación existente antes de quitar la columna vieja.
- **Los roles personalizados no dan permisos (T-49).** La matriz de permisos (RN-07) está escrita en el código para los seis roles del sistema; un rol nuevo se puede asignar, pero no abre ningún módulo hasta que se programen sus permisos (cambio de alcance: se consulta antes).
- **Descartar una notificación no la borra (T-49).** Se marca `Descartada` y deja de verse y de contarse; la fila queda para que la deduplicación (RN-06) siga sabiendo que ese aviso ya se envió.
- **Hora local** (`datetime2` sin zona): un solo hospital, sin husos horarios.
- **Nombres de tablas:** plural en español (`Citas`); `Auditoria` se conserva en singular por ser un sustantivo colectivo.
- **Longitudes explícitas** en todos los textos y campos opcionales marcados con `?` (RNF-04).

## Cómo se protege cada regla

| Regla | Servicio | Base de datos | Prueba |
|---|---|---|---|
| RN-01 Citas sin traslape y dentro de horario | CitaService: valida dentro de una transacción serializable (cuadrícula de 30 min, no pasado, dentro de un bloque del médico, sin empalme) y traduce el choque simultáneo en un mensaje | Índice único filtrado (MedicoId, Inicio) para las Programadas; CHECK Fin > Inicio; CHECK de Estado | ✅ 2A (incluye una prueba con 6 reservas simultáneas) |
| RN-02 Una consulta por cita | ConsultaService (rechaza si la cita ya está atendida o cancelada; traduce la carrera de dos registros simultáneos en un mensaje) | Índice único `UX_Consultas_CitaId`; `RowVersion` de la cita | ✅ Etapa 3 (incluye la base de datos rechazando un duplicado directo y 5 registros simultáneos de la misma cita) |
| RN-03 Una cama, una hospitalización activa | HospitalizacionService: el ingreso revisa y guarda en una transacción serializable (cama en servicio y libre, paciente activo y sin otra hospitalización) y traduce el choque simultáneo en un mensaje; el egreso usa la huella; ambos se auditan en la misma transacción (RNF-05) | Índices únicos filtrados `UX_Hospitalizaciones_CamaId_Activa` y `UX_Hospitalizaciones_PacienteId_Activa`; CHECK de egreso ≥ ingreso; `RowVersion` | ✅ Etapa 4 (incluye la base de datos rechazando un duplicado directo, 5 ingresos simultáneos a la misma cama, el mismo paciente en 5 camas, 5 egresos simultáneos, ingresar contra sacar la cama de servicio y la auditoría que falla) |
| RN-04 Stock por lote, nunca negativo | InventarioService: lee las unidades del lote y registra el movimiento en una transacción serializable; rechaza retirar más de lo que hay en el lote y traduce el choque simultáneo en un mensaje | CHECK del signo según la clase de movimiento y CHECK de motivo en ajustes (el stock en sí no se puede vigilar con un CHECK: depende de varias filas) | ✅ Etapa 5A (incluye varias salidas simultáneas) |
| RN-05 Lotes vencidos identificados y excluidos | `ReglasDeInventario` (vigente hasta el final de la fecha de caducidad), InventarioService (sin entradas ni salidas en un lote vencido; no se registra un lote vencido) y MedicamentoService (lo disponible excluye lo vencido; el lote sugerido nunca es vencido) | — | ✅ Etapa 5A |
| RN-06 Notificaciones sin duplicados | NotificacionService (revisa las sin leer y, si pierde una carrera, responde "ya existe"); AlertaInventarioService (revisa además las ya leídas del mismo día: clave con fecha) | Índice único filtrado | ✅ Etapa 0 (y la clave de los avisos de cita, en 2B); ✅ 5B (alertas de inventario, incluida la carrera provocada a propósito) |
| RN-07 Permisos por rol | Política global + `[Authorize(Roles)]` por acción | — | ✅ Anónimos (Etapa 0); ✅ Usuarios, Especialidades, Médicos, Pacientes, Citas y Consultas por rol; guardián por reflexión (1A, 1B, 1C, 2 y 3). Los demás módulos se suman al crearse |
| Las cifras del dashboard coinciden con la base de datos (OE7, R4) | DashboardService (cuenta las citas) y reutiliza `ObtenerOcupacionAsync` y las alertas de stock; `dashboard.js` solo dibuja los números que manda el servidor | — | ✅ Etapa 6 (datos conocidos, bordes del periodo y de las vencidas, y comparación con consultas directas a las tablas) |
| RN-08 Auditoría de acciones críticas | AuditService | — | ✅ Etapa 0 (servicio y login fallido); ✅ 1A (usuarios y bajas de especialidades); ✅ 1B (alta, cambio de especialidad y baja de médicos); ✅ 1C (alta, baja y reactivación de pacientes); ✅ 2A y 2B (crear, cancelar y reprogramar citas); ✅ 3 (registrar consulta, sin contenido clínico en el detalle) |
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
| Solo Recepción programa citas; Administrador y Médico solo consultan el calendario, y el Médico solo ve el suyo (RN-07) | `[Authorize(Roles)]` por acción; `CitasController` ignora el médico pedido si quien consulta es Médico | — | ✅ 2A |
| Solo pacientes activos y médicos disponibles (activo y con cuenta activa) reciben citas nuevas | CitaService | — | ✅ 2A |
| Cancelar y reprogramar (RF-11): solo citas Programadas que no han empezado; reprogramar sigue las reglas de programar y exige médico disponible; cancelar no | CitaService (misma validación de horario que programar; transacción; audita `CITA_CANCELADA` y `CITA_REPROGRAMADA` con el horario anterior) | `RowVersion` (huella de la cita) e índice único filtrado de RN-01 | ✅ 2B (incluye cancelar contra reprogramar y dos citas al mismo hueco, simultáneas) |
| Solo Recepción cancela y reprograma (RN-07) | `[Authorize(Roles = Recepcion)]` en cada acción | — | ✅ 2B |
| El médico recibe un aviso al programarle, cancelarle o moverle una cita (RF-13), sin datos clínicos, en la misma transacción que el cambio | CitaService + NotificacionService | Índice único filtrado de RN-06 | ✅ 2B |
| Cada persona ve y marca solo sus notificaciones (RF-30 mínimo) | NotificacionService (filtra por el usuario con sesión; una ajena "no existe") | — | ✅ 2B |
| No se da de baja a un médico ni a un paciente con citas programadas a futuro, ni se quita un bloque de horario con citas por venir dentro | MedicoService, PacienteService y HorarioMedicoService (cuentan las citas `Programada` con inicio desde ahora y explican qué hacer) | — | ✅ 2A |
| Registrar una consulta (RF-14, RF-15): notas obligatorias (hasta 2000, un salto de línea cuenta uno), de 1 a 10 diagnósticos de hasta 200 sin repetidos; solo una cita `Programada`, del día de la cita en adelante y de un médico con perfil activo | ConsultaService (limpia y valida; transacción única con consulta, diagnósticos, cita `Atendida` y auditoría) | CHECK de notas y diagnósticos no vacíos; longitudes de columna | ✅ 3 (incluye "todo o nada" si falla la auditoría y los límites exactos del día de la cita) |
| Editar, agregar y retirar los diagnósticos de una consulta ya registrada (T-51): de 1 a 10 activos, hasta 200 caracteres, sin repetidos entre activos; no se retira el último activo, no se edita un retirado y solo lo hace el médico dueño de la consulta con perfil activo | ConsultaService (transacción serializable junto con la auditoría; lo ajeno responde "no existe") | CHECK de descripción no vacía; columna `Activo` obligatoria | En verificación (T-51): pruebas de servicio, de navegador, de migración y de dos pestañas a la vez |
| Cada médico ve y abre solo sus consultas y registra solo las de sus citas (RF-16, RN-07, T-34); solo el rol Médico entra | ConsultaService filtra por el usuario con sesión dentro de la consulta SQL; `[Authorize(Roles = Medico)]` por acción; lo ajeno responde "no existe" (404) | — | ✅ 3 (un médico intruso no abre, envía, ve ni encuentra lo de otro; los otros cinco roles reciben acceso denegado; sin sesión va al login) |
| Cancelar contra registrar la consulta en el mismo instante: un solo ganador | CitaService.CancelarAsync y ConsultaService.RegistrarAsync (huella de la cita) | `RowVersion`; índice único `UX_Consultas_CitaId` | ✅ 3 |
| Dar de baja a un paciente con hospitalización activa | PacienteService (se bloquea y dice en qué cama está; tras el egreso sí se puede) | — | ✅ Etapa 4 |
| No se da de baja una habitación ni se saca una cama de servicio con un paciente hospitalizado; ingresar contra sacar la cama de servicio tiene un solo ganador (T-36, T-37) | HabitacionService (transacción serializable; explica cuántos pacientes y que primero se egresa) | — | ✅ Etapa 4 |
| Solo el Administrador administra habitaciones y camas; Administrador y Enfermería ingresan, egresan y ven el tablero (RN-07) | `[Authorize(Roles)]` por acción (`HabitacionesController`, `HospitalizacionController`) | — | ✅ Etapa 4 (roles, anónimos, POST directos, token antifalsificación y guardián por reflexión) |
| Habitación: código único sin distinguir mayúsculas; cama: código único dentro de su habitación; tipo elegido del catálogo y activo (RF-17, T-49) | HabitacionService (limpia espacios y revisa largo, vacío, tipo existente y activo, y duplicados; traduce el choque simultáneo) | Índices únicos, CHECK de código y FK al tipo | ✅ Etapa 4 y T-49 |
| Tipos de habitación: nombre único (sin distinguir mayúsculas); no se da de baja un tipo en uso por habitaciones activas; altas y bajas auditadas (T-49) | TipoHabitacionService (transacción con la auditoría: todo o nada) | Índice único en Nombre; CHECK de nombre; FK Restrict desde Habitaciones | ✅ T-49 (incluye la auditoría que falla y la base de datos rechazando un duplicado directo) |
| La migración de tipos conserva las habitaciones existentes y se puede deshacer (T-49) | Migraciones `NormalizaTiposDeHabitacion` y `AgregaDescarteDeNotificaciones` (escritas a mano para copiar los datos) | — | ✅ T-49 (crea una base con el esquema anterior, migra hacia adelante, hacia atrás y otra vez adelante, y comprueba que el modelo coincide con la instantánea) |
| Roles: nombre único sin acentos ni mayúsculas; los 6 del sistema no se renombran ni eliminan; un rol con usuarios no se elimina; máximo 20 personalizados; todo auditado (T-49) | RolService (transacción con la auditoría) | Índice único de Identity en el nombre normalizado | ✅ T-49 |
| Cada persona descarta solo sus notificaciones; el aviso descartado no reaparece mientras siga sin leerse (RN-06, T-49) | NotificacionService | Índice único filtrado de RN-06 | ✅ T-49 |
