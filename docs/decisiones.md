# Registro de decisiones

Última actualización: 6 de noviembre de 2026 (Etapa 0 terminada; Etapa 1, entrega 1A).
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
- Reprogramar **modifica la misma cita** y registra en auditoría el horario anterior.
- La cita pasa a "Atendida" al registrar su consulta.
- Un paciente no puede tener dos hospitalizaciones activas a la vez.
- El médico solo ve sus propias consultas.
- No se permiten salidas de inventario desde lotes vencidos.
- Alerta de stock mínimo: stock disponible ≤ mínimo (el disponible excluye lotes vencidos).
- Alerta de caducidad: **30 días** de aviso (configurable).
- Notificación duplicada = misma clave para el mismo usuario mientras exista una sin leer.
- Se audita: usuarios y roles, bajas, citas (crear, cancelar, reprogramar), consultas, ingresos y egresos,
  movimientos de inventario e intentos fallidos de login.
- Usuarios (RF-03): el administrador define la contraseña inicial y se la entrega a la persona; en la V1 no hay cambio ni
  restablecimiento de contraseña (si sobra tiempo: "Cambiar mi contraseña"). El correo es el nombre de usuario y no se puede cambiar.
- Cada usuario tiene **un solo rol**. Se puede cambiar el rol de otra persona, pero **nadie puede cambiar su propio rol ni
  desactivar su propia cuenta**: así siempre queda al menos un administrador activo. (Desde la entrega 1B tampoco se podrá
  cambiar el rol de un usuario vinculado a un médico.)
- Desactivar a un usuario le cierra la sesión que tuviera abierta (T-21) y le impide volver a entrar; reactivarlo no borra nada.
- Especialidades (RF-06): el nombre es único sin distinguir mayúsculas y se limpian los espacios sobrantes; se dan de baja con
  `Activa = false` (no se borran). Desde la entrega 1B no se podrá desactivar una especialidad con médicos activos.
- Se audita: usuarios (alta, cambio de rol, activación y desactivación) y baja o reactivación de especialidades.
- Pacientes: nombre, apellidos, fecha de nacimiento y teléfono obligatorios; correo opcional.
- Médico ↔ usuario: vínculo obligatorio y único.
- Reportes (RF-33): en pantalla con filtros y exportación CSV, a la espera de la estructura del profesor.
- Calendario (RF-12): vista por día con tabla Bootstrap.

## 5. Alcance priorizado

**Núcleo (se entrega sí o sí):** acceso y roles, usuarios básicos, especialidades, médicos y horarios, pacientes,
agenda (programar, cancelar, reprogramar, conflictos, calendario), consulta básica, hospitalización,
farmacia con lotes y movimientos, alertas de inventario, dashboard (RF-31, RF-32), datos de demostración y respaldo.

**Si sobra tiempo (en este orden):** RF-29 sin duplicados completo (puede subir al núcleo, ver abajo), RF-10 horarios alternativos,
RF-13 notificar cambios de cita, RF-15 diagnósticos, bandeja de notificaciones (RF-30), reportes (RF-33), pantalla de auditoría (CU-12).

## 6. Pendientes por confirmar

1. **OE6 contra RF-29.** El objetivo OE6 exige alertas "sin duplicados", pero RF-29 es de prioridad media. Si el profesor evalúa OE6 al pie de la letra, RF-29 sube al núcleo (≈ 1 día más).
2. Estructura de reportes que pedirá el profesor (RF-33).
3. Si hay un diagrama entidad-relación oficial, compararlo con `modelo-datos.md`.
4. Avisar al resto del equipo del orden de trabajo y de qué quedó "si sobra tiempo".
5. Sección 1.1 del análisis (validación del problema), responsable de cada riesgo y estructura de reporte: siguen en blanco en el documento.

## 7. Deuda técnica conocida

- Quitar la referencia directa a `System.Security.Cryptography.Pkcs` (T-17) cuando el paquete que la trae indirectamente ya pida una versión corregida. Se revisa con `dotnet list package --vulnerable --include-transitive`.
- Sin función para cambiar o restablecer contraseñas en la V1 (ver sección 4). Si se agrega, debe actualizar el *security stamp*.
- Las pantallas validan solo en el servidor (no se incluyó la biblioteca de validación en el navegador, para no sumar dependencias locales).
  Si sobra tiempo se puede agregar `jquery-validation`.
- Dos administradores que creen el mismo correo, o que se desactiven mutuamente, en el mismo instante: la base de datos lo
  impide con el índice único, pero lanzaría un error en lugar de un mensaje claro. Probabilidad despreciable para el prototipo.
- Dos procesos creando la misma notificación en el mismo instante: el índice único lo impide pero lanzaría un error de base de datos. Se trata en la etapa de alertas.
- Endurecimiento previo a la demo: cabeceras de seguridad HTTP, revisión de mensajes de error y de dependencias.
- Auditar también los inicios de sesión exitosos y los cierres de sesión no está definido en el documento; hoy solo se registran los fallidos.
