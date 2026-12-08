# Cumplimiento del documento de análisis

Repaso final de la V1 contra *MediCore – Documento de análisis*: cada requisito, caso de uso, regla de negocio y objetivo, con dónde está construido y qué prueba lo cuida. Última revisión: 30 de noviembre de 2026; actualizada el 8 de diciembre (T-51: diagnósticos editables y retirables) y el 5 de diciembre (T-49: tipos de habitación, roles y notificaciones).

**Estados:** ✅ cumplido · 🟡 cumplido con una salvedad (se explica) · ⏳ pendiente · ➖ fuera de alcance (opcional del documento).

## Resumen

| Grupo | Cumplidos | Pendientes |
|---|---|---|
| Requisitos funcionales (35) | **32** | RF-10 (horarios alternativos) y RF-33 (reportes); RF-35 (pagos) es opcional y no se construyó |
| Prioridad **alta** (A) | **todos** | ninguno |
| Requisitos no funcionales (11) | 9 ✅ y 2 🟡 | RNF-07 no está medido todavía; RNF-06 con una salvedad |
| Casos de uso (12) | 10 ✅ y 1 🟡 | CU-12 (consultar auditoría) no tiene pantalla |
| Reglas de negocio (8) | **todas** | — |
| Objetivos específicos (7) | **todos** | — |

Las pruebas automáticas son **740 métodos** (`[Fact]` y `[Theory]`) en 53 archivos, contra SQL Server real, incluidas pruebas de operaciones simultáneas (RNF-05).

Lo que queda **no es código**, es del documento: la sección 1.1 (validación del problema), el responsable de cada riesgo y la estructura de reportes que debe dar el profesor (sección 11 del documento; pendiente 6 de `decisiones.md`).

## Requisitos funcionales

| ID | Pri. | Estado | Dónde está | Qué lo cuida |
|---|---|---|---|---|
| RF-01 Iniciar y cerrar sesión | A | ✅ | `AccountController` | `LoginTests` (5): acceso, contraseña incorrecta, usuario inactivo, correo inexistente, bloqueo |
| RF-02 Rol por usuario y restricción por rol | A | ✅ | `Roles`, `GruposDeRoles`, `[Authorize(Roles)]` por acción; roles personalizados con `RolesController` y `RolService` (T-49: no dan permisos) | `ControladoresTests` (ninguna acción sin roles), `AccesoPorRolTests`, `AutorizacionAnonimaTests`, `SesionesTests`, `RolServiceTests` y `FlujosDeTiposRolesYDescarteTests` (T-49) |
| RF-03 Crear, activar y desactivar usuarios | M | ✅ | `UsuariosController`, `UsuarioService` | `UsuarioServiceTests` (16), `FlujosDeAdministracionTests` |
| RF-04 Pacientes: alta, consulta, edición y baja | A | ✅ | `PacientesController`, `PacienteService` | `PacienteServiceTests` (22), `FlujosDePacientesTests` (12) |
| RF-05 Médicos con especialidad y usuario | A | ✅ | `MedicosController`, `MedicoService` | `MedicoServiceTests` (20), `FlujosDeMedicosTests` (15) |
| RF-06 Catálogo de especialidades | A | ✅ | `EspecialidadesController` | `EspecialidadServiceTests` (16) |
| RF-07 Horarios semanales por médico | A | ✅ | `HorarioMedicoService` | `HorarioMedicoServiceTests`, `FlujosDeMedicosTests` |
| RF-08 Programar cita | A | ✅ | `CitasController`, `CitaService` | `CitaServiceTests` (39), `FlujosDeCitasTests` (16) |
| RF-09 Rechazar empalmes y fuera de horario | A | ✅ | `CitaService`, índice único filtrado (T-29) | `CitaServiceTests`; 6 reservas simultáneas de la misma hora dejan una sola cita |
| **RF-10 Sugerir horarios alternativos** | M | ⏳ | — | Se decidió el 11 de nov. dejarlo después del núcleo. Ver "Pendientes" |
| RF-11 Cancelar y reprogramar liberando el horario | A | ✅ | `CitaService` (huella `RowVersion`, T-31) | `CancelarYReprogramarCitasTests` (32), `FlujosDeCancelarYReprogramarTests` (14) |
| RF-12 Calendario por médico y día | A | ✅ | `CitasController`, `Agenda` | `FlujosDeCitasTests`, `CitaServiceTests` |
| RF-13 Notificar cambios de una cita | M | ✅ | `NotificacionService` (aviso al médico en la misma transacción) | `CancelarYReprogramarCitasTests`, `NotificacionServiceTests` |
| RF-14 Consulta ligada a una cita (máximo una) | A | ✅ | `ConsultaService`, índice único `UX_Consultas_CitaId` | `ConsultaServiceTests` (38); 5 intentos simultáneos dejan una sola consulta |
| RF-15 Diagnósticos de prueba | M | ✅ | `ConsultaService` (1 a 10 activos por consulta; el médico los edita, agrega y retira desde la consulta, T-51) | `ConsultaServiceTests`, `FlujosDeConsultasTests`, `DiagnosticosDeConsultaTests`, `FlujosDeDiagnosticosTests`, `MigracionBajaDeDiagnosticosTests` |
| RF-16 Notas y diagnósticos solo para personal médico autorizado | A | ✅ | El servicio filtra por el médico de la sesión (T-34) | `FlujosDeConsultasTests`: otro médico no puede abrir, enviar ni ver la consulta; `AccesoPorRolTests`: los demás roles no entran |
| RF-17 Habitaciones y camas | A | ✅ | `HabitacionesController`, `HabitacionService`; catálogo de tipos normalizado con `TiposHabitacionController` y `TipoHabitacionService` (T-49) | `HabitacionServiceTests`, `TipoHabitacionServiceTests`, `MigracionTiposDeHabitacionTests` (la migración conserva los datos) |
| RF-18 Ingreso en una cama libre | A | ✅ | `HospitalizacionService` | `HospitalizacionServiceTests` (29), `FlujosDeHospitalizacionTests` (18) |
| RF-19 Impedir cama con hospitalización activa | A | ✅ | Servicio + índices únicos filtrados (T-37) | 5 ingresos simultáneos a la misma cama: uno gana |
| RF-20 Egreso, liberar cama y recalcular ocupación | A | ✅ | `HospitalizacionService` (huella) | `HospitalizacionServiceTests` |
| RF-21 Camas libres, ocupadas y % de ocupación | A | ✅ | Tablero de camas, `OcupacionDeCamas` | `HospitalizacionServiceTests`, `FlujosDeHospitalizacionTests` |
| RF-22 Catálogo de medicamentos con stock mínimo | A | ✅ | `MedicamentosController`, `MedicamentoService` | `MedicamentoServiceTests` (32) |
| RF-23 Lotes con número, caducidad y cantidad | A | ✅ | `LotesController`, `InventarioService` | `InventarioServiceTests` (38) |
| RF-24 Movimientos: entrada, salida y ajuste por lote | A | ✅ | `InventarioService`, CHECK de signo por tipo | `InventarioServiceTests`, `FlujosDeInventarioTests` (19) |
| RF-25 Existencias calculadas desde lotes y movimientos | A | ✅ | `LecturaDeExistencias` (nada guardado, T-38) | `ReglasDeInventarioTests` (16), `InventarioServiceTests` |
| RF-26 No permitir salidas mayores a lo disponible | A | ✅ | Servicio con transacción serializable (T-40) | "Varias salidas pequeñas a la vez nunca retiran más de lo que hay" |
| RF-27 Alertar stock mínimo y caducidad próxima | A | ✅ | `AlertaInventarioService`, pantalla `/Alertas`; aviso al instante con `AvisadorDeInventario` (T-50) | `AlertaInventarioServiceTests` (24), `FlujosDeAlertasTests`, `AvisadorDeInventarioTests`, `FlujosDeAvisosInmediatosTests` |
| RF-28 Excluir lotes vencidos del surtido | A | ✅ | `ReglasDeInventario.ElegirLoteParaSurtir` | `ReglasDeInventarioTests`, "El detalle sugiere solo el lote vigente que caduca primero" |
| RF-29 Notificaciones sin duplicados innecesarios | M | ✅ | Clave por evento (RN-06); alertas con la fecha en la clave (T-44) | `NotificacionServiceTests`, `AlertaInventarioServiceTests`: "Revisar dos veces el mismo día no repite ningún aviso" |
| RF-30 Ver y marcar notificaciones como leídas | M | ✅ | `NotificacionesController` (lista, solo sin leer, marcar una o todas, descartar, contador) | `NotificacionesBandejaTests`: cada persona ve solo las suyas y puede descartarlas (T-49) |
| RF-31 Dashboard de citas por estado | A | ✅ | `DashboardService`, `/Dashboard` | `DashboardServiceTests`, `PeriodosDeCitasTests`, `FlujosDelDashboardTests` |
| RF-32 Ocupación de camas y existencias críticas con gráficas | A | ✅ | Chart.js local (T-45) | `DatosDeGraficaTests`, `FlujosDelDashboardTests` |
| **RF-33 Reportes administrativos con datos reales** | M | ⏳ | — | A la espera de la estructura del profesor (el documento le da prioridad). Ver "Pendientes" |
| RF-34 Auditoría de acciones críticas | M | ✅ | `AuditService`: 38 acciones (sesión, usuarios, roles, médicos, pacientes, citas, consultas y diagnósticos, habitaciones, camas, tipos de habitación, ingresos, inventario, especialidades); campos usuario, acción, entidad, fecha y detalle | `AuditServiceTests`, y cada flujo comprueba su registro. La consulta clínica **no** guarda notas ni diagnósticos en la auditoría (RNF-03) |
| RF-35 (Opcional) Cobros ficticios | B | ➖ | — | Módulo de pagos fuera del alcance (documento, sección 3.2) |

## Requisitos no funcionales

| ID | Estado | Cómo se cumple |
|---|---|---|
| RNF-01 Contraseñas con hash seguro | ✅ | ASP.NET Core Identity. `SembradoIdentityTests`: la contraseña nunca se guarda en texto plano; política de 8 caracteres con mayúscula, minúscula y número |
| RNF-02 Autorización en el servidor, por función | ✅ | Política de respaldo cerrada (T-06), roles por acción con prueba por reflexión (T-23), los servicios vuelven a filtrar por usuario (T-32, T-34). Las 45 acciones `[HttpPost]` llevan `[ValidateAntiForgeryToken]`. Además, cuatro cabeceras de seguridad HTTP en toda respuesta (T-47, `CabecerasDeSeguridadTests`); **sin** política de contenido (CSP), anotada como deuda |
| RNF-03 Solo datos ficticios; sin datos clínicos innecesarios en reportes y avisos | ✅ | Los avisos y la auditoría dicen quién y cuándo, nunca notas ni diagnósticos (`ConsultaServiceTests` lo comprueba). Los datos de demostración son inventados |
| RNF-04 Claves primarias, foráneas y restricciones | ✅ | 17 claves foráneas propias (más las de Identity), 12 índices únicos y 22 `CHECK` en la base; `modelo-datos.md` explica cada tabla y qué regla protege qué |
| RNF-05 Transacciones en ingreso, egreso y salida de inventario | ✅ | Transacciones en 10 servicios (incluidos `HospitalizacionService` e `InventarioService`); pruebas con operaciones simultáneas exigen un solo ganador y que no quede nada a medias |
| RNF-06 Interfaz adaptable a móvil y computadora | 🟡 | Bootstrap; el menú se vuelve cajón en celular, el tablero de camas se dibuja como tarjetas y el dashboard se revisó a 390 px de ancho. **Salvedad:** las tablas de listado se desplazan de lado en pantallas angostas (deuda técnica, `decisiones.md` §7) |
| RNF-07 Pantallas en menos de 3 segundos con los datos de demostración | 🟡 | **No está medido.** Las consultas son pequeñas e indexadas (el dashboard hace unas cinco), pero no hay medición. Está en la lista de verificación de `guia-de-demostracion.md` (F12 > Red) |
| RNF-08 Reglas de negocio en servicios y convenciones | ✅ | Controladores delgados, `docs/convenciones.md`, `.editorconfig` |
| RNF-09 Pruebas automatizadas con xUnit en reglas críticas | ✅ | 740 métodos de prueba contra SQL Server real (T-11) |
| RNF-10 Funciona sin internet y existe respaldo de la base de demostración | ✅ | Bootstrap, iconos, tipografía y Chart.js son archivos locales (`RecursosLocalesTests` lo comprueba). Respaldo y restauración: `scripts/respaldar-bd.sql`, `scripts/restaurar-bd.sql` y `guia-de-demostracion.md` (T-46). **Salvedad:** los scripts no se pudieron ejecutar contra un SQL Server al escribirlos; hay que hacer el ensayo de la guía una vez |
| RNF-11 Trazabilidad | ✅ | Ver RF-34. Se escribe y se conserva; para **consultarla** desde la aplicación falta CU-12 |

## Casos de uso

| ID | Estado | Dónde |
|---|---|---|
| CU-01 Iniciar sesión | ✅ | `/Account/Login` |
| CU-02 Registrar paciente | ✅ | `/Pacientes` (Recepción) |
| CU-03 Administrar médicos y horarios | ✅ | `/Medicos`, horarios por médico (Administrador) |
| CU-04 Programar cita, "sugiere alternativas si hay conflicto" | 🟡 | Programa y rechaza conflictos con el motivo; **no sugiere alternativas** (RF-10) |
| CU-05 Cancelar o reprogramar cita | ✅ | Agenda (Recepción), con aviso al médico |
| CU-06 Registrar consulta y diagnóstico | ✅ | Agenda del médico y `/Consultas`; los diagnósticos se editan, agregan y retiran desde la consulta (T-51) |
| CU-07 Registrar ingreso hospitalario | ✅ | Tablero de camas (Enfermería, Administrador) |
| CU-08 Registrar egreso | ✅ | Tablero de camas |
| CU-09 Registrar lote y movimientos | ✅ | `/Medicamentos` (Farmacia) |
| CU-10 Consultar alertas de inventario | ✅ | `/Alertas` (Farmacia, Administrador) |
| CU-11 Consultar dashboard | ✅ | `/Dashboard` (Dirección, Administrador) |
| **CU-12 Consultar auditoría** | ⏳ | Los registros se escriben (RF-34) pero **no hay pantalla** para el Administrador |

## Reglas de negocio

| ID | Estado | Protección |
|---|---|---|
| RN-01 Sin empalmes y dentro del horario | ✅ | Servicio + transacción serializable + índice único filtrado |
| RN-02 Una cita, una consulta | ✅ | Servicio + índice único + huella |
| RN-03 Una cama, una hospitalización activa | ✅ | Servicio + dos índices únicos filtrados + `CHECK` de fechas |
| RN-04 No retirar más de lo disponible; stock por lote | ✅ | Servicio con transacción serializable + `CHECK` de signo + prueba de salidas simultáneas |
| RN-05 Lotes vencidos identificados y excluidos del surtido | ✅ | `ReglasDeInventario` (función pura con pruebas de borde) |
| RN-06 Avisos sin duplicados innecesarios | ✅ | Clave única por evento (con la fecha en las alertas) y manejo del choque simultáneo |
| RN-07 Permisos por rol en cada función | ✅ | Ver RNF-02 |
| RN-08 Acciones críticas registradas con trazabilidad | ✅ | Ver RF-34 |

## Objetivos específicos y su indicador

| OE | Indicador del documento | Estado | Evidencia |
|---|---|---|---|
| OE1 | CRUD de pacientes, médicos, especialidades y horarios, con datos validados | ✅ | Alta, edición y baja lógica (nada con historial se borra) con validación en el servidor y en la base |
| OE2 | Se rechaza el 100 % de citas empalmadas o fuera de horario | ✅ | `CitaServiceTests` y reservas simultáneas |
| OE3 | Solo los roles autorizados ven la información clínica | ✅ | `AccesoPorRolTests` y `FlujosDeConsultasTests`, verificados por rol |
| OE4 | Ninguna cama con dos hospitalizaciones activas; el egreso libera la cama en la misma transacción | ✅ | Índices únicos filtrados y pruebas simultáneas |
| OE5 | Stock por lote; no retirar más de lo disponible; vencidos fuera del surtido | ✅ | `InventarioServiceTests`, `ReglasDeInventarioTests` |
| OE6 | Alerta al llegar al mínimo y por lotes próximos a caducar, sin duplicados | ✅ | `AlertaInventarioServiceTests`, `AvisosDeInventarioWorkerTests` |
| OE7 | Las cifras del dashboard coinciden con consultas directas | ✅ | `DashboardServiceTests` compara contra consultas escritas aparte, con datos conocidos y bordes del periodo |

## Pendientes

Lo único del documento que no está construido, de más a menos recomendable, con una estimación de tamaño:

| # | Qué | Por qué conviene | Tamaño |
|---|---|---|---|
| 1 | **CU-12: pantalla de auditoría** (Administrador, solo lectura, con filtros y paginación) | Cierra RNF-11 y RN-08 de punta a punta: hoy la bitácora se escribe pero nadie puede verla sin SSMS. Los datos y la matriz de permisos (§3 de `decisiones.md`) ya existen | Chico: una pantalla de lectura sin reglas nuevas |
| 2 | **RF-10: horarios alternativos** | CU-04 y el alcance (§3.1) del documento lo mencionan. El servicio ya sabe qué horas están libres (lo usa el calendario) | Mediano: una regla nueva y su pantalla |
| 3 | **RF-33: reportes** | El alcance los pide, pero el documento da prioridad a la estructura que entregue el profesor. Sin ella, habría que inventar el formato | Depende del profesor |

No hay que construir nada de esto para cumplir los requisitos de prioridad alta.
