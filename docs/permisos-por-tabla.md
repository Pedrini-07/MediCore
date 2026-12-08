# Permisos por tabla: quién puede crear, consultar, actualizar y eliminar

Última revisión: 8 de diciembre de 2026 (T-51: el Médico edita, agrega y retira los diagnósticos de sus consultas; antes, el 5 de diciembre, T-49: tipos de habitación, roles y descarte de notificaciones). Sale de la matriz de permisos (RN-07, `decisiones.md` sección 3) **y se comprobó contra el código**: el `[Authorize(Roles = ...)]` de cada acción de los controladores y lo que hace cada servicio con cada tabla.

## Cómo leer este documento

| Letra | Significa |
|---|---|
| **C** | Crear (registrar) una fila nueva |
| **R** | Consultar (leer) |
| **U** | Actualizar. **Incluye dar de baja y reactivar**, porque eso solo cambia un campo (`Activo` o `Activa`) |
| **D** | Eliminar de verdad (la fila desaparece de la base) |
| **—** | Sin acceso |
| **Sistema** | Lo hace la propia aplicación, sin que nadie lo pida desde una pantalla |

**Casi nada se borra.** En un sistema de salud conviene conservar el historial, así que "eliminar" casi siempre es **dar de baja** (la fila se queda, marcada como inactiva) o **cancelar** (la cita cambia de estado). Solo tres tablas borran filas de verdad: `HorariosMedico`, `MedicoEspecialidades` y `AspNetRoles` (únicamente los roles personalizados, y solo si nadie los tiene). Por eso la letra **D** casi no aparece en la matriz.

En las filas donde dice **baja** en lugar de **D**, la persona sí "elimina" desde la pantalla, pero lo que hace es marcar la fila como inactiva o descartada: desaparece de las listas y de las opciones, y se conserva para el historial.

## Resumen en una tabla

| Tabla | Administrador | Recepción | Médico | Enfermería | Farmacia | Dirección | Sistema |
|---|---|---|---|---|---|---|---|
| **AspNetUsers** (usuarios) | CRU | — | — | — | — | — | U (intentos de acceso) |
| **AspNetUserRoles** (rol de cada usuario) | CRU | — | — | — | — | — | C (administrador inicial) |
| **AspNetRoles** (los roles) | CRUD (solo roles personalizados) | — | — | — | — | — | C (los 6 roles del sistema, al arrancar) |
| **Especialidades** | CRU | R | R | — | — | — | — |
| **Medicos** | CRU | R | R | — | — | — | — |
| **MedicoEspecialidades** | CD | R | R | — | — | — | — |
| **HorariosMedico** | CRD | R | R | — | — | — | — |
| **Pacientes** | R | CRU | R | R | — | — | — |
| **Citas** | R | CRU | R (propias) | — | — | — | U (a "Atendida" al registrar la consulta) |
| **Consultas** | — | — | CR (propias) | — | — | — | — |
| **Diagnosticos** | — | — | CRU y baja (propias) | — | — | — | — |
| **TiposHabitacion** (catálogo) | CRU | — | — | — | — | — | C (los 3 tipos iniciales, en la migración) |
| **Habitaciones** | CRU | — | — | R | — | R (solo cifras) | — |
| **Camas** | CRU | — | — | R | — | R (solo cifras) | — |
| **Hospitalizaciones** | CRU | — | — | CRU | — | R (solo cifras) | — |
| **Medicamentos** | R | — | — | — | CRU | R (solo cifras) | — |
| **Lotes** | R | — | — | — | CR | R (solo cifras) | — |
| **MovimientosInventario** | R | — | — | — | CR | R (solo cifras) | — |
| **Notificaciones** | RU y baja (las suyas) | RU y baja (las suyas) | RU y baja (las suyas) | RU y baja (las suyas) | RU y baja (las suyas) | RU y baja (las suyas) | C |
| **Auditoria** | — (sin pantalla todavía) | — | — | — | — | — | C |

"Solo cifras" quiere decir que Dirección **no abre** esas tablas: ve totales en el Dashboard (citas por estado, ocupación de camas, existencias críticas).

## Detalle, tabla por tabla

### Seguridad y acceso

- **AspNetUsers** (usuarios del sistema). Solo el **Administrador** puede registrar, consultar y actualizar usuarios (nombre, correo, rol, contraseña inicial, dar de baja y reactivar). Nadie los elimina: se dan de baja, y la sesión de esa persona se cierra de inmediato. El **Sistema** actualiza los intentos fallidos de acceso: después de 5 contraseñas incorrectas la cuenta se bloquea 5 minutos.
- **AspNetUserRoles** (qué rol tiene cada usuario). Cada usuario tiene un solo rol. El **Administrador** lo asigna al crear al usuario y puede cambiarlo al editarlo. El **Sistema** lo crea para el administrador inicial.
- **AspNetRoles** (los roles). El **Sistema** crea los seis roles del sistema al arrancar. El **Administrador** administra los roles desde el formulario de usuarios, con el botón «Administrar roles» (pantalla `/Roles`): puede **agregar** roles personalizados, **consultarlos**, **renombrarlos** y **eliminarlos** (aquí sí se borra la fila). Los **seis roles del sistema se ven, pero no se renombran ni se eliminan**: los permisos de cada uno están escritos en el código por su nombre (RN-07). Un rol personalizado no se puede eliminar mientras algún usuario lo tenga. Los nombres no se repiten sin importar acentos ni mayúsculas, y hay un máximo de 20 roles personalizados. Cada alta, cambio de nombre y eliminación queda en la auditoría.
  - **Límite que conviene conocer:** un rol personalizado se puede asignar a un usuario, pero **no abre ningún módulo**, porque la matriz de permisos (RN-07) existe solo para los seis roles del sistema. Quien lo tenga entra, ve un aviso en la pantalla de inicio y no accede a nada más. Para que un rol nuevo tenga permisos, hay que programarlos (esto es un cambio de alcance y se consulta antes).
- **Notificaciones** (avisos de cada persona). **Cada usuario**, sea cual sea su rol, puede **consultar**, **marcar como leídos** y **descartar** (baja lógica) **solo sus propios** avisos. Lo que **no** existe es crear un aviso a mano: los crea únicamente el **Sistema**, cuando Recepción programa, cancela o reprograma una cita (el aviso es para el médico) y cuando el proceso de alertas detecta stock bajo o lotes por caducar (el aviso es para Farmacia y Administración). Descartar no borra la fila: la marca como descartada (`Descartada`) y deja de verse y de contarse. Así el proceso de alertas sigue recordando que ya avisó y no vuelve a mandar el mismo aviso mientras siga sin leerse (RN-06).
- **Auditoria** (registro de acciones críticas). El **Sistema** escribe una fila cada vez que alguien hace algo importante (inicios de sesión fallidos, altas, bajas, citas, ingresos, movimientos de inventario, etc.). **Nadie la edita ni la borra.** Hoy tampoco existe una pantalla para consultarla: se revisa directamente en SQL Server. La pantalla de auditoría (CU-12) está pendiente y, cuando se construya, será solo para el Administrador.

### Personal médico

- **Especialidades.** El **Administrador** puede registrar, consultar y actualizar (incluye dar de baja). **Recepción** y **Médico** solo consultan. Nadie la elimina.
- **Medicos.** Igual que Especialidades: el **Administrador** registra, consulta y actualiza (alta, baja y reactivación); **Recepción** y **Médico** solo consultan. Para registrar a un médico, primero debe existir su usuario con rol Médico.
- **MedicoEspecialidades** (qué especialidades tiene cada médico). El **Administrador** agrega especialidades a un médico y también las **quita de verdad** (se borra la fila) al editarlo. **Recepción** y **Médico** solo las ven en las listas. Es una de las dos tablas donde sí se elimina.
- **HorariosMedico** (bloques de atención). El **Administrador** agrega bloques y los **elimina de verdad**; no se editan: si hay un error, se elimina el bloque y se agrega otro. **Recepción** y **Médico** solo consultan. Es la otra tabla donde sí se elimina.

### Pacientes y agenda

- **Pacientes.** **Recepción** es la única que registra, consulta y actualiza (incluye dar de baja y reactivar). **Administrador**, **Médico** y **Enfermería** solo consultan. Farmacia y Dirección no tienen acceso. Nadie los elimina: se dan de baja.
- **Citas.** **Recepción** programa (C), consulta (R), cancela y reprograma (U). **Administrador** solo consulta. El **Médico** solo consulta **sus propias citas**; no las modifica directamente, pero al registrar una consulta el **Sistema** cambia esa cita a "Atendida". Nadie las elimina: una cita cancelada se queda registrada.
- **Consultas.** Solo el **Médico** registra y consulta, y únicamente las de **sus propias citas**. Nadie las edita ni las elimina. Ni siquiera el Administrador las ve: según la matriz de permisos, solo el médico las consulta.
- **Diagnosticos.** Se registran junto con la consulta y solo el **Médico** de esa consulta los ve y los cambia (los de sus propias citas). Desde la pantalla de la consulta puede **editar** el texto de un diagnóstico, **agregar** otro y **retirarlo** (T-51). Retirar es una **baja lógica**: la fila se conserva con `Activo` en falso y se muestra aparte como «retirado». Reglas: de 1 a 10 diagnósticos activos (no se retira el último), sin repetidos entre activos, y un retirado ya no se edita. Nadie elimina la fila. Al editar se sobrescribe el texto anterior (la auditoría guarda quién y cuándo, no el contenido).

### Hospitalización

- **TiposHabitacion** (catálogo de tipos: General, Individual, Cuidados intensivos y los que se agreguen). Antes el tipo era un texto repetido en cada habitación; ahora es una tabla propia y `Habitaciones` apunta a ella (normalización). El **Administrador** agrega, consulta, renombra y da de baja tipos desde el botón «Administrar tipos» del formulario de habitaciones (pantalla `/TiposHabitacion`). **No se puede dar de baja un tipo que usan habitaciones activas**, y una habitación nueva solo puede elegir tipos activos. Nadie los elimina de verdad.
- **Habitaciones.** El **Administrador** registra, consulta y actualiza (incluye dar de baja). **Enfermería** solo ve su estado en el tablero de camas. **Dirección** ve únicamente la ocupación en cifras. Nadie las elimina.
- **Camas.** Igual que Habitaciones: el **Administrador** las agrega, edita y las saca o regresa a servicio; **Enfermería** las ve en el tablero; **Dirección** ve cifras. Nadie las elimina. Si una cama está ocupada o no, no se guarda: se calcula a partir de las hospitalizaciones.
- **Hospitalizaciones.** **Enfermería** y **Administrador** pueden registrar el ingreso (C), consultar (R) y registrar el egreso (U, que pone la fecha de salida). **Dirección** solo ve el porcentaje de ocupación. Nadie las elimina.

### Farmacia

- **Medicamentos.** **Farmacia** registra, consulta y actualiza (incluye dar de baja, que solo se permite si ya no quedan unidades). **Administrador** solo consulta. **Dirección** ve en el Dashboard cuántos medicamentos están en nivel crítico. Nadie los elimina.
- **Lotes.** **Farmacia** registra y consulta; **Administrador** solo consulta. **No se editan ni se borran**: un lote mal capturado se descarta con un ajuste negativo y se registra el correcto.
- **MovimientosInventario** (entradas, salidas y ajustes). **Farmacia** los registra y consulta; **Administrador** solo consulta. Son historial: **nadie los edita ni los borra**. Las existencias se calculan sumando estos movimientos.

## Por qué hay tablas sin las cuatro letras

Todas las tablas tienen consulta (R) y alguna forma de alta, cambio y baja; las que no ofrecen **las cuatro** desde una pantalla lo hacen a propósito, por una regla del documento de análisis:

| Tabla | Lo que no se ofrece | Por qué |
|---|---|---|
| Notificaciones | **Crear** a mano | Son el resultado de eventos del sistema (citas, stock, caducidad). Si alguien pudiera crearlas, podría fabricar alertas falsas, y las claves que evitan duplicados (RN-06) las controla el sistema. Lo demás sí se puede: consultar, marcar leída y descartar. |
| Auditoria | **Todo menos consultar** | Es la bitácora de lo que pasó (RF-34, RNF-05). Si alguien pudiera editarla o borrarla, dejaría de servir como evidencia. Solo la escribe el sistema. |
| MovimientosInventario y Lotes | **Editar y borrar** | Son historial: las existencias se calculan sumando movimientos. Un error se corrige con un ajuste, no reescribiendo el pasado. |
| Consultas (y sus notas) | **Editar y borrar** | Son parte del expediente clínico: lo escrito en una consulta no se reescribe. |
| Diagnosticos | **Borrar** | Se pueden editar y retirar (T-51), pero un diagnóstico retirado se conserva con `Activo` en falso: la fila nunca desaparece. |
| Citas | **Borrar** | Una cita cancelada se conserva con su estado "Cancelada". |
| Hospitalizaciones | **Borrar** | Se conserva el historial de ingresos y egresos. |

## Cómo se hace cumplir

- **En el servidor, no en el menú.** Cada acción de cada controlador declara qué roles la pueden usar con `[Authorize(Roles = ...)]`. Que un botón no aparezca en pantalla es comodidad, no seguridad: aunque alguien escriba la dirección a mano, el servidor lo rechaza.
- **Una prueba lo vigila.** `ControladoresTests` revisa por reflexión que **toda** acción declare sus roles; si alguien agrega una pantalla y olvida protegerla, la prueba falla.
- **"Propias" se filtra en la base de datos.** Cuando un Médico consulta citas o consultas, el servicio filtra por su usuario dentro de la propia consulta SQL (T-34): el controlador nunca recibe "de qué médico".
- **Sin sesión no se entra a nada**, salvo a la pantalla de inicio de sesión (T-06).

## Tablas que existen pero no se usan

Identity (la biblioteca de usuarios) crea otras cuatro tablas que MediCore **no usa** y quedan vacías: `AspNetUserClaims`, `AspNetRoleClaims`, `AspNetUserLogins` y `AspNetUserTokens`. Además existe `__EFMigrationsHistory`, que EF Core usa internamente para saber qué migraciones ya se aplicaron. Nadie desde la aplicación las toca.

En total son **17 tablas propias** de MediCore (las 16 anteriores más `TiposHabitacion`), **3 de Identity que sí se usan** (`AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`) y las 5 anteriores sin uso directo.

## Qué cambiaría si el alcance cambia

- Si se construye la pantalla de auditoría (CU-12), `Auditoria` pasa a **R** para el Administrador.
- Si se construyen los reportes (RF-33), Dirección y Administrador leerían más tablas; este documento se actualiza entonces.
- Si el profesor pide otra regla (por ejemplo, que Enfermería no vea pacientes), se cambia en `GruposDeRoles` (una línea) y se actualiza esta tabla; las pruebas de acceso por rol avisan si algo queda inconsistente.
