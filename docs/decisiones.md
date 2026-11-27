# Registro de decisiones

Última actualización: 12 de noviembre de 2026 (Etapas 1, 2 y 3 terminadas; la Etapa 4, hospitalización, está lista y en verificación).
Fuente de requisitos: *MediCore – Documento de análisis*. Este registro anota **cómo** se decidió lo que el documento deja abierto.
Cualquier decisión puede revertirse; se documenta aquí para no volver a discutirla.

## 1. Contexto y calendario

- Proyecto del 15 de octubre al 27 de noviembre de 2026. El desarrollo empezó el 6 de noviembre (semana 4 de 6).
- Equipo de desarrollo: 1 persona + asistente de IA. El plan original suponía tres personas en paralelo.
- Disponibilidad variable (de 2 a 10 horas por día). Las etapas se miden por **criterio de terminado**, no por días fijos.
- El módulo de Pagos queda fuera (el documento solo lo permite si se termina antes de la semana 5).

## 2. Decisiones técnicas

| ID | Decisión | Motivo | Alternativa descartada |
|---|---|---|---|
| T-01 | .NET 10 (LTS), versión fijada en `global.json` | .NET 8 termina su soporte en noviembre de 2026 | .NET 8 |
| T-02 | Un solo proyecto MVC con capas por carpetas | Simple y suficiente para el plazo y el tamaño | Varios proyectos (Clean Architecture); API + SPA |
| T-03 | Sin patrón Repository | `DbContext` ya es repositorio y unidad de trabajo | Repository + Unit of Work |
| T-04 | EF Core *code-first* con migraciones | El modelo en C# es la fuente de verdad | Base de datos primero |
| T-05 | La aplicación migra y siembra al arrancar (salvo en el entorno `Testing`) | Cualquiera puede levantar el proyecto con un solo comando | Aplicar migraciones a mano |
| T-06 | Autorización cerrada por defecto (política de respaldo) | Si se olvida proteger una pantalla, queda protegida | `[Authorize]` en cada controlador |
| T-07 | Sin registro público; solo el administrador crea usuarios (RF-03) | Es lo que pide el documento | Registro abierto |
| T-08 | Contraseña mínima de 8 con mayúscula, minúscula y número; bloqueo 5 minutos tras 5 fallos | Buenas prácticas básicas | Política por defecto de Identity (6) |
| T-09 | Contraseña del administrador inicial en *User Secrets* | Nunca en el repositorio | `appsettings.json` |
| T-10 | Bootstrap (y después Chart.js) locales en `wwwroot/lib` | RNF-10: la demo funciona sin internet | CDN |
| T-11 | Pruebas contra SQL Server real, con base temporal por clase de pruebas | InMemory no respeta índices únicos ni transacciones | Proveedor InMemory / SQLite |
| T-12 | `TimeProvider` en los servicios | Probar reglas que dependen de la hora | `DateTime.Now` |
| T-13 | Fechas en hora local; interfaz en español de México (`es-MX`) | Un solo hospital | `DateTimeOffset` / UTC |
| T-14 | Alertas de caducidad con un servicio en segundo plano (`BackgroundService`) | La caducidad depende del tiempo y nadie "dispara" el evento | Calcular solo al abrir una pantalla |
| T-15 | Solución en formato `.slnx` | Formato por defecto del SDK de .NET 10 | `.sln` clásico |
| T-16 | Paquetes `Microsoft.*` con versión flotante `10.0.*` | Toman el último parche de seguridad de .NET 10 | Versión fija (puede traer avisos de vulnerabilidades) |
| T-17 | `System.Security.Cryptography.Pkcs` 10.0.13 como referencia directa | Un paquete indirecto trae la 9.0.11, con dos vulnerabilidades de denegación de servicio (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7) corregidas en la 10.0.13. Se detectó en la primera compilación (avisos NU1902/NU1903) | Ignorar los avisos |
| T-18 | Los servicios devuelven un `Resultado` (`Ok` / `Falla("mensaje")`) cuando una regla de negocio no se cumple | El mensaje llega tal cual a la pantalla y no se usan excepciones para situaciones normales (correo repetido, nombre vacío). Las excepciones quedan para errores inesperados | Lanzar excepciones de negocio y atraparlas en el controlador |
| T-19 | Listados paginados de 10 en 10 con `Paginado<T>` y `PaginarAsync` | RNF-06; una sola implementación para todos los módulos. Una página fuera de rango se ajusta a la primera o la última | Paginar a mano en cada módulo |
| T-20 | Mensajes de Identity en español (`EspanolIdentityErrorDescriber`) | Toda la interfaz está en español; se conserva el código original de cada error | Dejar los mensajes en inglés |
| T-21 | La sesión se revalida en **cada petición** (`SecurityStampValidatorOptions.ValidationInterval = 0`) | Desactivar a un usuario, o cambiarle el rol, surte efecto de inmediato. Por defecto tardaría hasta 30 minutos. Costo: una consulta extra por petición, aceptable para este tamaño | Dejar el intervalo por defecto |
| T-22 | `SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true` | Sin esto MVC vuelve obligatorio, con mensaje en inglés, cualquier texto no nulo. Cada ViewModel declara con `[Required]` lo que es obligatorio y su mensaje en español | Dejar el comportamiento por defecto |
| T-23 | Autorización por **acción** (`[Authorize(Roles = ...)]`) cuando un controlador mezcla niveles de permiso; a nivel de clase si todo es del mismo rol. Una prueba por reflexión exige que toda acción declare sus roles | Varios `[Authorize]` se suman (se exigen todos), así que un atributo de administrador en la clase no se puede "ampliar" en una acción de consulta. La prueba evita olvidos | Revisar a mano cada controlador nuevo |
| T-24 | El perfil de **médico** se crea después de su usuario (rol Médico) y solo guarda `UsuarioId` y `Activo` (sus especialidades van aparte, ver T-27); el nombre y el correo se leen del usuario | Una sola fuente de verdad: si el nombre se guardara también en `Medicos`, habría que mantener dos copias sincronizadas. Un usuario no puede tener dos perfiles (índice único) | Copiar nombre y correo en la tabla de médicos; crear usuario y médico en un solo formulario |
| T-25 | Horario semanal como **bloques** (`DiaSemana`, `HoraInicio`, `HoraFin`) en medias horas, varios por día, sin empalmes; dos bloques seguidos (12:00 y 12:00) sí se permiten | Coincide con las citas de 30 minutos y con RF-07. Se protege en tres capas: servicio (empalme y medias horas), CHECK de la base (`HoraFin > HoraInicio`, día de 0 a 6) e índice único (médico, día, inicio). El último fin posible es 23:30 | Generar "huecos" de citas por adelantado; permitir cualquier minuto |
| T-26 | Cuando una regla protege el dato de **otro módulo** (no cambiar el rol de un usuario con perfil de médico; no desactivar una especialidad con médicos activos), el servicio dueño de ese dato consulta `db.Medicos` directamente | Evita que los servicios se llamen entre sí (dependencias circulares) y mantiene cada regla junto al dato que protege, con su prueba | Que `UsuarioService` y `EspecialidadService` dependan de `MedicoService` |
| T-27 | Un médico puede tener **varias especialidades** (mínimo una), sin una "principal"; se guardan en la tabla intermedia `MedicoEspecialidades` | Pedido de Pedro el 9 de noviembre. **Amplía RF-05**, que habla de "su especialidad" en singular. Una tabla intermedia es la forma estándar de una relación muchos-a-muchos; su clave (médico, especialidad) impide repetir una especialidad. Sin "principal" es lo más simple: el médico aparece bajo cada una de sus especialidades | Una columna `Medicos.EspecialidadId` más una lista de "adicionales" (dos fuentes de verdad); marcar una especialidad principal |
| T-28 | Diseño de la interfaz: **menú lateral con iconos**, tipografía **Atkinson Hyperlegible Next**, **Bootstrap Icons**, paleta petróleo y un login centrado con su propio diseño (`_LayoutLogin`). Todo local en `wwwroot/lib` | Pedido de Pedro el 9 de noviembre: más cómodo a la vista, con iconos, letras más fuertes, login centrado y sin la barra superior. El menú lateral escala mejor que una barra superior al sumar módulos (pacientes, agenda, hospitalización, farmacia, dashboard) y en celular se vuelve un cajón que se abre con un botón. Atkinson Hyperlegible Next fue diseñada para distinguir bien cada letra y número (el cero lleva una barra para no confundirlo con la O), útil en nombres, dosis y lotes; se usa en peso 450 para el texto y 700-800 para títulos y botones. Los estilos propios están en `site.css` como variables CSS que sobrescriben las de Bootstrap: la identidad se cambia en un solo lugar. Los iconos y la fuente son archivos locales por RNF-10 y una prueba lo verifica. No cambia permisos ni reglas de negocio, solo la presentación | Mantener la barra superior; Font Awesome, Google Fonts o un CDN (no funcionan sin internet); una tipografía sin rasgos de legibilidad |
| T-29 | **Programar una cita** revisa todo y guarda en **una sola transacción serializable**, respaldada por un **índice único filtrado** (`MedicoId`, `Inicio`) donde `Estado = 'Programada'`. Si dos personas reservan la misma hora a la vez, una gana y la otra recibe el mensaje normal de "horario ocupado" | RN-01. Revisar "¿está libre?" y después guardar deja un hueco de tiempo entre las dos cosas en el que otra persona puede guardar primero. La transacción serializable hace que SQL Server ponga a una a esperar (o la elija como "víctima" de un bloqueo mutuo, error 1205); el índice único es la última defensa (errores 2601 y 2627). El servicio traduce esos tres errores en el mismo mensaje que el empalme normal, y cualquier otro error sí sale como error. Una prueba lanza 6 reservas simultáneas de la misma hora y exige exactamente una cita y una auditoría. Como todas las citas duran lo mismo y empiezan en punto o y media, el índice sobre el inicio cubre todos los empalmes que el servicio puede crear | Solo el índice único (el error de la base no es amigable ni cubre citas fuera de la cuadrícula); un candado en memoria de la aplicación (no sirve con más de un servidor y se olvida al reiniciar); `RowVersion` en una fila "médico-día" |
| T-30 | El **estado de la cita** se guarda como **texto** (`Programada`, `Cancelada`, `Atendida`) con un CHECK que solo admite esos tres valores; las canceladas **no se borran** | Al leer la tabla `Citas` se entiende sin saber que "2" significa cancelada, y el CHECK impide valores inventados. Conservar la cita cancelada mantiene el historial y la auditoría; el índice filtrado de T-29 hace que no ocupe horario | Guardar el número del `enum`; borrar las canceladas |
| T-31 | **Cancelar y reprogramar** usan una "huella" de la cita (`RowVersion`, concurrencia optimista) además de la transacción. La pantalla lleva la huella de la cita tal como se vio; al guardar, el `UPDATE` solo se aplica si la fila sigue igual. Reprogramar, además, revisa el nuevo horario en una transacción serializable como T-29 | Una persona puede tener abierta la confirmación de cancelar mientras otra ya movió o canceló esa cita: sin la huella, la segunda operación pisaría a la primera sin avisar. Con ella gana la primera y la otra recibe "la cita cambió mientras la revisabas". Las carreras entre dos operaciones (cancelar contra reprogramar, o dos citas al mismo hueco) se traducen en mensajes normales, nunca en una pantalla de error; pruebas con operaciones simultáneas exigen exactamente un ganador y un solo aviso y una sola auditoría. La huella viaja como texto en base 64 y el servidor exige que mida exactamente 8 bytes (lo que mide un `rowversion`): cualquier otra cosa se rechaza antes de tocar la base de datos | Solo la transacción (no detecta que la persona revisó una versión vieja); un candado en memoria; "la última escritura gana" |
| T-32 | La **bandeja de notificaciones** filtra **siempre por el usuario con sesión** en el servicio (no por lo que diga la dirección). El contador del menú es un *ViewComponent* | Evita que alguien lea o marque las notificaciones de otra persona conociendo su número (IDOR): ver y marcar buscan por Id **y** destinatario, y una ajena responde "no existe" igual que una inexistente. El menú está en el layout, que no tiene controlador propio; un *ViewComponent* le pone el contador sin que cada pantalla tenga que calcularlo (una consulta `COUNT` por página) | Que cada controlador pase el contador a su vista; consultar por Id sin revisar al destinatario |
| T-33 | **Registrar una consulta** guarda la consulta, sus diagnósticos, el cambio de la cita a `Atendida` y la auditoría en **una sola transacción**, y "una cita, una consulta" (RN-02) se protege en **tres capas**: el servicio (rechaza si la cita ya está atendida o cancelada), un **índice único** sobre `Consultas.CitaId` (`UX_Consultas_CitaId`) y la **huella** (`RowVersion`) de la cita al cambiarla a `Atendida` | RN-02 y RNF-05. Dos pestañas o dos intentos simultáneos de la misma cita no pueden crear dos consultas: el índice rechaza a la segunda aunque el servicio no lo haya notado, y la huella hace que "Recepción cancela" y "el médico registra" en el mismo instante tengan un solo ganador (la cita nunca queda atendida y cancelada a la vez, ni cancelada con consulta). Los tres errores de carrera de SQL Server (1205, 2601, 2627) y la fila cambiada se traducen en un mensaje normal, nunca en una pantalla de error. Pruebas con 5 intentos simultáneos y con cancelar contra registrar exigen exactamente un ganador y un solo registro de auditoría. Si falla cualquier paso (por ejemplo, la auditoría), no queda nada a medias: lo comprueba una prueba | Revisar "¿ya tiene consulta?" y guardar sin índice (deja un hueco entre las dos cosas); un candado en memoria (no sirve con más de un servidor) |
| T-34 | **RF-16**: el servicio de consultas recibe el **usuario con sesión** y filtra por él **dentro de la consulta a la base de datos** (`Cita.Medico.UsuarioId`); el controlador nunca recibe "de qué médico" | La restricción vive junto al dato y no depende de que cada pantalla se acuerde de aplicarla. Pedir la cita o la consulta de otro médico responde "no existe" (404), igual que una inexistente, para no revelar que existe (IDOR, como T-32). Un usuario sin perfil de médico no es dueño de nada. Una prueba recorre el caso completo: el intruso no puede abrir el formulario, enviarlo, ver la consulta ni encontrarla en su lista | Traer la consulta y comparar el médico después (la lectura ya ocurrió); confiar en un `medicoId` que viaje en la dirección |
| T-35 | La comprobación "esta operación perdió una carrera" (errores 1205, 2601 y 2627 de SQL Server) vive en **un solo lugar**, `Concurrencia.EsConflicto` (con `EsConflictoOFilaCambiada`, que además reconoce `DbUpdateConcurrencyException`) | La necesitan `CitaService` y `ConsultaService`; copiarla dos veces permitiría que una se corrija y la otra no. Al moverla, `CitaService` quedó con el mismo comportamiento (sus pruebas no cambiaron) | Una copia privada en cada servicio |
| T-36 | **Hospitalización (Etapa 4), cuatro decisiones de Pedro (12 de noviembre):** (1) la ocupación de una cama **se calcula**: está ocupada si tiene una hospitalización sin fecha de egreso; lo único que se guarda en la cama es `Activa` (`false` = "fuera de servicio"). (2) Los tipos de habitación son una **lista fija**: General, Individual y Cuidados intensivos (un `enum` guardado como texto, con CHECK). (3) **Dar de baja a un paciente hospitalizado se bloquea** con un mensaje que dice en qué cama está. (4) El **porcentaje de ocupación** = camas ocupadas ÷ camas **en servicio** (cama activa **y** habitación activa), con un decimal; sin camas en servicio es 0 % | (1) Un solo dato (la hospitalización) decide si una cama está ocupada, así que el tablero, el porcentaje y el dashboard nunca pueden discrepar, y registrar el egreso libera la cama en la misma operación sin un segundo dato que sincronizar. (2) El documento no define tipos; una lista corta evita "General", "general" y "Gral." como tres tipos distintos y se amplía en un solo lugar (`TipoHabitacion`). (3) Es la misma regla que las citas futuras: una baja no debe dejar datos "huérfanos" (un paciente de baja con una cama ocupada); resuelve el pendiente 5 de la sección 6. (4) Una cama fuera de servicio no se puede usar, así que contarla como disponible haría ver una ocupación menor a la real. El cálculo vive en un solo lugar (`OcupacionDeCamas.Desde`) y lo usarán el tablero y el dashboard (RF-32) | (1) Guardar `Ocupada` en la cama (dos datos que se pueden desincronizar); (2) tipos libres escritos a mano o un catálogo administrable; (3) permitir la baja y mostrar al paciente en la cama; (4) dividir entre todas las camas |
| T-37 | **Ingresar** guarda en **una transacción serializable** respaldada por **dos índices únicos filtrados** (`UX_Hospitalizaciones_CamaId_Activa` y `UX_Hospitalizaciones_PacienteId_Activa`, ambos donde `FechaEgreso IS NULL`) y un CHECK (`FechaEgreso >= FechaIngreso`). **Egresar** usa la **huella** (`RowVersion`) de la hospitalización. Poner una cama fuera de servicio o dar de baja una habitación también son transacciones serializables | RN-03 y RNF-05: la misma idea que T-29 y T-31. Dos personas que ocupan **la misma cama** a la vez, o a **un mismo paciente en dos camas**, no pueden crear dos hospitalizaciones activas: una gana y la otra recibe un mensaje normal ("la cama se ocupó o cambió mientras registrabas el ingreso"), nunca una pantalla de error. Registrar el egreso dos veces a la vez deja un solo egreso y una sola auditoría. Ingresar contra "sacar la cama de servicio" tiene un solo ganador, así que una cama fuera de servicio nunca queda con un paciente dentro. Las fechas se guardan sin fracciones de segundo (`datetime2(0)`), por eso el servicio también las redondea hacia abajo: un egreso inmediato nunca queda "antes" del ingreso por un redondeo. Ingreso y egreso se guardan junto con su auditoría o no se guarda nada (una prueba lo comprueba). Pruebas con 5 intentos simultáneos exigen exactamente un ganador | Revisar y guardar sin índice (deja un hueco entre las dos cosas); un candado en memoria (no sirve con más de un servidor); guardar `Ocupada` en la cama |

## 3. Matriz de permisos (RN-07)

C = gestionar · L = solo lectura · — = sin acceso

| Función | Administrador | Recepción | Médico | Enfermería | Farmacia | Dirección |
|---|---|---|---|---|---|---|
| Usuarios y roles | C | — | — | — | — | — |
| Médicos, especialidades, horarios | C | L | L | — | — | — |
| Pacientes | L | C | L | L | — | — |
| Citas | L | C | L (propias) | — | — | — |
| Consultas y diagnósticos | — | — | C (propias) | — | — | — |
| Habitaciones y camas | C | — | — | L | — | L (ocupación) |
| Ingresos y egresos | C | — | — | C | — | — |
| Medicamentos, lotes, movimientos | L | — | — | — | C | — |
| Alertas de inventario | L | — | — | — | L | — |
| Dashboard y reportes | L | — | — | — | — | L |
| Auditoría | L | — | — | — | — | — |

Decisiones propias (el documento no las define): el Administrador consulta Pacientes y Citas (CU-07 lo exige) y el Dashboard
(no contiene datos clínicos). Revertirlas es cambiar una línea de roles por módulo.

## 4. Reglas implícitas y valores por defecto aprobados

- Citas de **30 minutos** (configurable); se guardan Inicio y Fin. Varios bloques horarios por día; sin vacaciones ni festivos en V1.
- Agenda (RF-08, RF-09, RF-11, RF-12, RF-13; decidido el 11 de noviembre; la 2A implementó programar y el calendario, la 2B cancelar, reprogramar y notificaciones):
  - Estados de una cita: **Programada**, **Cancelada** y **Atendida** (los tres que menciona el dashboard, RF-31). No hay "no asistió" ni otros.
  - Solo **Recepción** programa, cancela y reprograma; Administrador y Médico solo ven (el médico, únicamente sus citas).
  - No se programan citas **en el pasado**. La hora debe caer en la cuadrícula de 30 minutos (en punto o y media) y la cita entera debe
    quedar dentro de **un** bloque del horario semanal del médico (RN-01).
  - Solo se agenda con pacientes **activos** y médicos **disponibles** (`Medico.Activo` y `Usuario.Activo`).
  - Dos citas del mismo médico se empalman si una empieza antes de que la otra termine; que una termine justo cuando empieza la otra no es empalme.
    Una cita **cancelada** libera su horario.
  - **Baja con citas futuras: se bloquea.** No se puede dar de baja a un médico, dar de baja a un paciente ni eliminar un bloque de horario
    si hay citas **programadas a futuro** que dependen de ello; el mensaje dice cuántas son y que primero se cancelan o reprograman.
    "Futura" = estado Programada con inicio de este momento en adelante. En el bloque de horario solo cuentan las citas que caen dentro del bloque.
    Desactivar la **cuenta de usuario** de un médico no se bloquea (es reversible y el perfil sigue activo; ver "Cuenta desactivada").
  - **Cancelar** (RF-11, 2B): la cita pasa a `Cancelada` (no se borra), su horario queda libre, se audita (`CITA_CANCELADA`, con paciente, médico y hora) y se
    avisa al médico. Antes de cancelar hay una pantalla de confirmación con los datos de la cita. No se pide motivo (el documento no lo pide).
  - **Reprogramar** (RF-11, 2B): se mueve la **misma cita** a otro día y hora **con el mismo médico** (si hay que cambiar de médico se cancela y se programa otra). Sigue las
    reglas de programar (cuadrícula de 30 minutos, no pasado, dentro de un bloque del horario, sin empalme, médico disponible); el horario anterior queda libre,
    se audita (`CITA_REPROGRAMADA`, con el horario anterior y el nuevo) y se avisa al médico. Elegir el mismo horario en el que ya está se rechaza.
  - **Qué citas se pueden cancelar o reprogramar** (valor por defecto propuesto el 12 de noviembre, a confirmar): solo las `Programada` que **todavía no empiezan** (inicio de este momento en
    adelante, la misma idea de "futura" que usan las bajas). Una cancelada, una atendida o una que ya empezó se rechaza con el motivo, y el calendario ni siquiera ofrece los botones.
    **Cancelar no exige que el médico esté disponible** (si no, una baja bloqueada por citas futuras no tendría salida); **reprogramar sí**, porque equivale a darle una cita nueva.
  - Si dos personas tocan la misma cita a la vez (una cancela mientras otra reprograma, o dos recepcionistas la mueven), gana la primera y la otra recibe "la cita cambió mientras la revisabas" (T-31).
  - Notificaciones (RF-13, 2B): se avisa al **médico** de la cita cuando se **programa, cancela o reprograma** (`CITA_PROGRAMADA`, `CITA_CANCELADA`, `CITA_REPROGRAMADA`). El aviso se crea en la
    **misma transacción** que el cambio (si el cambio falla, no queda aviso) y solo dice quién y cuándo, sin datos clínicos (RNF-03). Se leen en una **bandeja mínima** (RF-30 reducido): lista de las
    propias, filtro "sin leer", marcar una o todas como leídas y un contador junto a "Notificaciones" en el menú. Cada persona ve y toca **solo las suyas**: el servicio siempre filtra por el
    usuario con sesión, y pedir la de otra persona responde "no existe" (T-32). Los seis roles tienen bandeja. Cada cambio de horario de una cita es un aviso distinto (la clave de RN-06 incluye el nuevo horario), para que el médico no se quede con un aviso viejo sin leer que ya no es cierto.
  - Programar se hace en **dos pasos**: en el calendario se elige médico, día y una hora libre; después se busca y elige al paciente (solo se ofrecen activos).
    Se audita la creación (`CITA_CREADA`, con paciente, médico y hora). Ver T-29 y T-30.
- Reprogramar **modifica la misma cita** y registra en auditoría el horario anterior (detalle completo en "Agenda", arriba).
- Consultas (RF-14, RF-15, RF-16, CU-06, RN-02; decidido el 12 de noviembre, escrito en la Etapa 3):
  - Solo el **Médico** registra y ve consultas, y únicamente las de **sus propias citas**. Administrador, Recepción, Enfermería, Farmacia y Dirección no entran. El documento dice
    "personal médico autorizado" (RF-16): en la V1 eso es el médico de la cita; abrirlo a otro rol es cambiar una línea de roles (y el filtro por médico del servicio).
  - **Cuándo se puede**: desde el **día de la cita** (decisión de Pedro): el mismo día aunque la hora todavía no llegue o ya haya pasado, o días después; **no antes**. Así se pueden cerrar citas que se atendieron
    y se capturaron tarde. Solo sobre una cita `Programada` (una cancelada no tiene consulta; una atendida ya la tiene). El perfil del médico debe estar activo.
  - **Una cita, una consulta** (RN-02): ver T-33. Al registrarla la cita pasa a **Atendida** (aprobado antes) y desaparece el botón de registrar.
  - **Contenido**: notas obligatorias de hasta **2000 caracteres** con saltos de línea (un salto cuenta como un carácter, para que coincida con lo que ve el navegador) y de **1 a 10 diagnósticos de prueba** (RF-15, decisión de Pedro: se
    incluyen ahora aunque el documento los marca como prioridad media), cada uno de hasta **200 caracteres**, en texto libre (sin catálogo de códigos en la V1). Las cajas vacías se ignoran, los espacios sobrantes se
    limpian y no se aceptan diagnósticos repetidos (sin distinguir mayúsculas ni espacios). Los topes de 2000, 200 y 10 los propuso el equipo de desarrollo porque el documento no los fija; se cambian en `ConsultaConfiguration` y `DiagnosticoConfiguration`.
  - **No se edita ni se borra** una consulta registrada en la V1 (decisión de Pedro: "solo registrar"). La pantalla lo advierte antes de guardar. No se notifica a nadie (el médico mismo la registra).
  - **Auditoría** (`CONSULTA_REGISTRADA`): quién, paciente, médico, fecha y hora de la cita y cuántos diagnósticos; **nunca** las notas ni el texto de los diagnósticos (RNF-03).
  - **Pantallas**: el formulario se abre desde la **agenda** del médico ("Registrar consulta" en citas Programadas desde el día de la cita; "Ver consulta" en las Atendidas), y hay una lista **Mis consultas** (de la cita más reciente a la más antigua,
    10 por página, búsqueda por nombre del paciente) y la pantalla de la consulta. La edad del paciente que se muestra es la que tenía el día de la cita. Recepción y Administrador ven la agenda sin esos enlaces.
  - Si abrir el formulario o enviarlo falla porque la cita ya no se puede atender (otra pestaña la atendió, Recepción la canceló, o es de un día futuro), se regresa a la agenda con el motivo. Un doble clic en "Registrar consulta" no duplica nada
    (el botón se deshabilita al enviar y, aunque se burlara, el segundo envío se rechaza).
- Hospitalización (RF-17 a RF-21, CU-07, CU-08, RN-03; decidido el 12 de noviembre, escrito en la Etapa 4; ver T-36 y T-37):
  - **Quién**: el **Administrador** administra habitaciones y camas (RF-17); el **Administrador y la Enfermería** ven el tablero de camas, ingresan y dan de alta (matriz de la sección 3). Recepción, Médico, Farmacia y Dirección no entran. La **Dirección** verá la ocupación en el dashboard (Etapa 6), que usará el mismo cálculo.
  - **Habitaciones y camas**: la habitación tiene un código único (máx. 20, sin distinguir mayúsculas) y un tipo de la lista fija; la cama tiene un código único **dentro** de su habitación y se ve como `{habitación}-{cama}` (por ejemplo `101-A`). Se dan de baja con `Activa = false` (no se borran): una habitación de baja deja **todas** sus camas fuera de servicio sin tocar la marca de cada cama, así que al reactivarla vuelven como estaban.
    Se puede agregar camas a una habitación aunque esté de baja y cambiar el código de una habitación o de una cama (el nombre de la cama sigue al de la habitación).
  - **No se puede** dar de baja una habitación ni sacar una cama de servicio mientras haya un paciente hospitalizado ahí; el mensaje dice cuántos y que primero se registra su egreso. Un paciente de baja tampoco se puede ingresar.
  - **Ingresar** (RF-18, RF-19, RN-03): se elige una cama **libre** en el tablero y después al paciente (solo se ofrecen activos, con búsqueda). Se rechaza si la cama está ocupada o fuera de servicio, o si el paciente **ya está hospitalizado en otra cama** (un paciente no puede tener dos hospitalizaciones activas a la vez). La fecha y hora del ingreso son las **del momento** en que se registra; no se piden motivo, médico ni datos clínicos (el documento no los pide).
  - **Egresar** (RF-20, CU-08): una pantalla de confirmación muestra paciente, cama e ingreso; al confirmar se guarda la fecha y hora de **ese momento** y la cama queda libre. Un egreso ya registrado se rechaza con el aviso correspondiente. La hospitalización cerrada **se conserva** (no se borra).
  - **Tablero** (RF-21): todas las camas agrupadas por habitación, con su estado (Libre, Ocupada o Fuera de servicio), el paciente y la fecha de ingreso, y el **porcentaje de ocupación** (T-36). Solo salen habitaciones que ya tienen camas. No hay paginación (es una vista general, como un dashboard). En celular cada cama se dibuja como una tarjeta para que su botón siempre esté a la vista.
  - **Se audita** (RF-34): ingreso (`INGRESO_REGISTRADO`) y egreso (`EGRESO_REGISTRADO`) con paciente y cama; baja y reactivación de habitaciones (`HABITACION_DESACTIVADA`, `HABITACION_ACTIVADA`); cama fuera de servicio y en servicio (`CAMA_FUERA_DE_SERVICIO`, `CAMA_EN_SERVICIO`). **Crear** habitaciones o camas y cambiar sus códigos **no** se audita (no son acciones críticas del documento), igual que editar un paciente.
  - Las hospitalizaciones **anteriores** (ya con egreso) quedan guardadas pero la V1 no tiene una pantalla de historial; si sobra tiempo se agrega.
- El médico solo ve sus propias consultas (ver "Consultas", arriba, y T-34).
- No se permiten salidas de inventario desde lotes vencidos.
- Alerta de stock mínimo: stock disponible ≤ mínimo (el disponible excluye lotes vencidos).
- Alerta de caducidad: **30 días** de aviso (configurable).
- Notificación duplicada = misma clave para el mismo usuario mientras exista una sin leer.
- Se audita: usuarios y roles, bajas, citas (crear, cancelar, reprogramar), consultas, ingresos y egresos,
  movimientos de inventario e intentos fallidos de login.
- Usuarios (RF-03): el administrador define la contraseña inicial y se la entrega a la persona; en la V1 no hay cambio ni
  restablecimiento de contraseña (si sobra tiempo: "Cambiar mi contraseña"). El correo es el nombre de usuario y no se puede cambiar.
- Cada usuario tiene **un solo rol**. Se puede cambiar el rol de otra persona, pero **nadie puede cambiar su propio rol ni
  desactivar su propia cuenta**: así siempre queda al menos un administrador activo. Tampoco se puede cambiar el rol de un
  usuario vinculado a un médico (si ya no debe atender, se desactiva su cuenta o se da de baja su perfil).
- Desactivar a un usuario le cierra la sesión que tuviera abierta (T-21) y le impide volver a entrar; reactivarlo no borra nada.
- Especialidades (RF-06): el nombre es único sin distinguir mayúsculas y se limpian los espacios sobrantes; se dan de baja con
  `Activa = false` (no se borran). No se puede desactivar una especialidad que tenga médicos activos (primero se le quita a esos
  médicos desde *Editar* o se dan de baja).
- Médicos (RF-05): primero se crea el usuario con rol Médico (*Usuarios*) y después se registra su perfil (*Médicos*) con una o más
  especialidades **activas** (T-27). Un usuario tiene como máximo un perfil y el vínculo no se cambia. Desde *Editar* se agregan o
  quitan especialidades (el conjunto completo se guarda a la vez) y siempre debe quedar al menos una; las que se **agregan** deben
  estar activas.
  Se da de baja con `Activo = false` (no se borra): **su usuario no vuelve a ofrecerse en *Registrar médico***, porque su perfil sigue
  existiendo; se busca con "Incluir dados de baja" y se edita o reactiva. La lista avisa cuántos dados de baja oculta.
  **No se puede reactivar** mientras alguna de sus especialidades esté desactivada (se reactiva la especialidad o se quita del médico).
- Disponible para agendar = `Medico.Activo` **y** `Usuario.Activo` (se aplica desde la Etapa 2A). Si la cuenta del médico se
  desactiva, su perfil sigue activo pero la lista lo marca con "Cuenta desactivada".
- Horarios (RF-07): solo el administrador los define. Los bloques empiezan y terminan en punto o y media; un día puede tener varios
  bloques sin empalmarse. Recepción y Médico los consultan. Los cambios de horario **no** se auditan (no son acciones críticas del documento).
- Se audita: usuarios (alta, cambio de rol, activación y desactivación), baja o reactivación de especialidades, y médicos
  (alta, cambio de especialidades —qué se agregó y qué se quitó—, baja y reactivación).
- Pacientes (RF-04): nombre (máx. 80), apellidos (máx. 100), fecha de nacimiento y teléfono obligatorios; correo opcional. Solo
  **Recepción** registra, edita y da de baja; Administrador, Médico y Enfermería consultan (matriz de la sección 3).
  - **Homónimos permitidos** (decisión de Pedro, 9 de noviembre): dos pacientes pueden tener el mismo nombre, apellidos y fecha de
    nacimiento. El documento no pide impedirlo y rechazar a un homónimo real sería peor que permitirlo; la lista muestra teléfono y
    correo para distinguirlos. Solo el `Id` identifica a un paciente.
  - Fecha de nacimiento: no puede ser futura (hoy vale) ni anterior al 1 de enero de 1900. La **edad se calcula** con la fecha de hoy y no se guarda.
  - Teléfono: números, espacios, guiones, paréntesis y un `+` solo al inicio, con entre 7 y 15 dígitos. Correo opcional con formato
    válido; vacío se guarda como nulo.
  - Baja lógica con `Activo = false`, igual que médicos: la lista oculta a los dados de baja por omisión y **avisa cuántos oculta**
    (con la búsqueda aplicada); se buscan con "Incluir dados de baja" y se pueden editar y reactivar. Dar de baja a un paciente con
    citas programadas a futuro **se bloquea** desde la 2A, y con una hospitalización activa **también** desde la Etapa 4 (T-36).
  - Búsqueda por parte del nombre completo (nombre y apellidos juntos, como se dice en voz alta), teléfono o correo; 10 por página.
  - Se audita el alta, la baja y la reactivación; **editar datos no se audita** (no es una acción crítica del documento).
  - Los rangos y formatos de arriba (largos, 1900, 7 a 15 dígitos) los propuso el equipo de desarrollo porque el documento no los fija;
    se cambian en un solo lugar (`PacienteConfiguration` y `PacienteService`).
- Médico ↔ usuario: vínculo obligatorio y único (ver Médicos, arriba).
- Reportes (RF-33): en pantalla con filtros y exportación CSV, a la espera de la estructura del profesor.
- Calendario (RF-12): una tabla por médico y día, con una fila por cada media hora del horario del médico, ordenadas por hora. Administrador y
  Recepción eligen al médico; el Médico ve siempre el suyo (el servidor ignora el médico que pida la dirección). Las horas que ya pasaron
  se atenúan y no se pueden programar. Las canceladas no se muestran (su hora queda libre). Una cita que ya no cae en el horario actual
  del médico (porque este cambió) sigue a la vista con la etiqueta "Fuera del horario actual".

## 5. Alcance priorizado

**Núcleo (se entrega sí o sí):** acceso y roles, usuarios básicos, especialidades, médicos y horarios, pacientes,
agenda (programar, cancelar, reprogramar, conflictos, calendario), consulta básica, hospitalización,
farmacia con lotes y movimientos, alertas de inventario, dashboard (RF-31, RF-32), datos de demostración y respaldo.

**Si sobra tiempo (en este orden):** RF-29 sin duplicados completo (puede subir al núcleo, ver abajo), RF-10 horarios alternativos
(se decidió el 11 de noviembre dejarlo después del núcleo, aunque CU-04 lo menciona), bandeja de notificaciones
completa (RF-30; la mínima ya está desde la Etapa 2B: lista, filtro "sin leer", marcar como leída y contador), reportes (RF-33), pantalla de auditoría (CU-12).
RF-15 (diagnósticos) estaba aquí y **pasó al núcleo el 12 de noviembre** por decisión de Pedro: se hizo junto con las consultas en la Etapa 3.

## 6. Pendientes por confirmar

1. **OE6 contra RF-29.** El objetivo OE6 exige alertas "sin duplicados", pero RF-29 es de prioridad media. Si el profesor evalúa OE6 al pie de la letra, RF-29 sube al núcleo (≈ 1 día más).
2. Estructura de reportes que pedirá el profesor (RF-33).
3. Si hay un diagrama entidad-relación oficial, compararlo con `modelo-datos.md`.
4. Avisar al resto del equipo del orden de trabajo y de qué quedó "si sobra tiempo".
5. ~~Citas futuras al eliminar un bloque de horario o dar de baja a un médico o paciente.~~ **Resuelto el 11 de noviembre: se bloquea**
   (sección 4, "Agenda"). **Resuelto el 12 de noviembre para la hospitalización activa:** también se bloquea (T-36).
6. Sección 1.1 del análisis (validación del problema), responsable de cada riesgo y estructura de reporte: siguen en blanco en el documento.
7. **Citas que pasaron sin atenderse (a decidir en la Etapa 6).** El documento solo define tres estados (Programada, Atendida, Cancelada). Una cita Programada cuya hora ya pasó y nunca se atendió sigue como "Programada" (ya no se puede cancelar ni reprogramar). **Resuelto en parte el 12 de noviembre (Etapa 3):** si en realidad sí se atendió, el médico puede cerrarla después con una consulta tardía (se registra desde el día de la cita, sin límite hacia atrás). Queda por decidir cómo la cuenta el dashboard (RF-31) mientras siga como "Programada" (por ejemplo, mostrarla aparte como "pendientes vencidas"); no se agregó un estado "no asistió" para no cambiar el alcance.
8. ~~Confirmar los valores por defecto de la 2B~~ (solo se cancela o reprograma una cita que todavía no empieza; reprogramar conserva al mismo médico; no se pide motivo de cancelación; programar también avisa al médico). **Dados por buenos el 12 de noviembre**, cuando Pedro verificó la 2B completa; se revierten en una línea si el profesor pide otra cosa (sección 4, "Agenda").

## 7. Deuda técnica conocida

- Quitar la referencia directa a `System.Security.Cryptography.Pkcs` (T-17) cuando el paquete que la trae indirectamente ya pida una versión corregida. Se revisa con `dotnet list package --vulnerable --include-transitive`.
- Sin función para cambiar o restablecer contraseñas en la V1 (ver sección 4). Si se agrega, debe actualizar el *security stamp*.
- Las pantallas validan solo en el servidor (no se incluyó la biblioteca de validación en el navegador, para no sumar dependencias locales).
  Si sobra tiempo se puede agregar `jquery-validation`.
- Dos administradores que creen el mismo correo, o que se desactiven mutuamente, en el mismo instante: la base de datos lo
  impide con el índice único, pero lanzaría un error en lugar de un mensaje claro. Probabilidad despreciable para el prototipo.
- Dos procesos creando la misma notificación en el mismo instante: el índice único lo impide pero lanzaría un error de base de datos. Se trata en la etapa de alertas.
- Dos administradores que agreguen en el mismo instante bloques de horario que se empalman pero no empiezan a la misma hora: la
  revisión del servicio no es atómica y el índice único solo cubre el mismo inicio. Probabilidad despreciable; si hiciera falta, se
  cierra con una transacción serializable como la de las citas (T-29), que los horarios todavía no usan.
- Las tablas de listado se desplazan horizontalmente dentro de su contenedor cuando la pantalla es angosta (menos de unos 1400 px, y en celular); no se convierten en tarjetas. Es una interfaz pensada para escritorio; si la demo se hiciera en celular, se reestructura. Las dos excepciones son el tablero de camas y la lista de pacientes al ingresar a alguien (Etapa 4), que en celular sí se apilan como tarjetas porque son las pantallas de uso diario de la Enfermería.
- Dar de baja a un paciente y registrar su ingreso en el mismo instante podrían cruzarse: el ingreso revisa que el paciente esté activo dentro de su transacción serializable, pero la baja revisa la hospitalización sin bloquearla (`PacienteService.CambiarEstadoAsync` no es serializable). Probabilidad despreciable para el prototipo; si hiciera falta, se cierra con una transacción serializable como la de las habitaciones.
- El tablero de camas no tiene paginación (se pensó como vista general) y la V1 no muestra el historial de hospitalizaciones anteriores. Con cientos de camas habría que paginar o filtrar por habitación.
- Crear habitaciones y camas, y cambiar sus códigos, no se audita (solo bajas, reactivaciones, camas fuera o en servicio, ingresos y egresos).
- Una baja (de médico, de paciente o de bloque) y una cita nueva que ocurran en el mismo instante podrían cruzarse: programar revisa dentro de su transacción serializable, pero la baja revisa las citas sin bloquearlas. Probabilidad despreciable para el prototipo.
- Una consulta registrada no se puede corregir (sin edición en la V1). Un error de captura se resuelve fuera del sistema. Si se agrega la edición, debe auditar el cambio y conservar la versión anterior, además de revisar la huella (T-31) por si dos personas la editan a la vez.
- Los diagnósticos son texto libre: no hay catálogo (CIE-10) ni búsqueda por diagnóstico. "Agregar otro diagnóstico" y el contador de caracteres usan `wwwroot/js/consulta.js`; sin JavaScript el formulario sigue funcionando con tres cajas.
- Endurecimiento previo a la demo: cabeceras de seguridad HTTP, revisión de mensajes de error y de dependencias.
- Auditar también los inicios de sesión exitosos y los cierres de sesión no está definido en el documento; hoy solo se registran los fallidos.
