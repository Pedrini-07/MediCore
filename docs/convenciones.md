# Convenciones de código y de trabajo

Cumple RNF-08 (mantenibilidad): las reglas de negocio viven en servicios reutilizables y el código sigue convenciones acordadas.

## Nombres

- Los nombres del dominio van en **español**: `Paciente`, `Cita`, `Hospitalizacion`, `RegistrarAsync`.
- Los sufijos técnicos van en **inglés**: `CitaService`, `AppDbContext`, `LoginViewModel`, `IdentitySeeder`.
- Sin acentos ni eñes en identificadores (`Contrasena`, `Hospitalizacion`). Los textos para el usuario sí llevan acentos.
- Campos privados con guion bajo (`_cadenaConexion`). Todo lo demás en PascalCase; variables locales y parámetros en camelCase.
- Un tipo por archivo, con el nombre del tipo. `namespace` con alcance de archivo (`namespace X;`).

## Capas y responsabilidades

| Capa | Hace | No hace |
|---|---|---|
| **Controller** | Recibe la petición, valida el modelo, llama a un servicio, devuelve una vista o redirección | Reglas de negocio, consultas complejas |
| **Service** | Reglas de negocio, validaciones, transacciones, auditoría | Nada de HTML ni de `HttpContext` |
| **Data (EF Core)** | Tablas, índices, restricciones, migraciones | Lógica de negocio |
| **ViewModel** | Datos que necesita una pantalla (y sus validaciones de formulario) | Exponer entidades completas a la vista |
| **View** | Mostrar datos | Decidir permisos (ocultar un botón no protege nada) |

- Cuando una regla de negocio no se cumple, el servicio devuelve `Resultado.Falla("mensaje")` y el controlador lo muestra
  (`ModelState.AddModelError(string.Empty, ...)` en formularios, `TempData["Error"]` en acciones que redirigen). No se usan
  excepciones para situaciones normales.
- Los controladores **nunca** reciben entidades: reciben y devuelven ViewModels (evita *overposting*: que alguien envíe campos
  que no debía poder cambiar). Lo que no debe confiarse al navegador (por ejemplo "es el usuario actual") se recalcula en el servidor.
- No se usa el patrón *Repository*: `AppDbContext` ya es repositorio y unidad de trabajo.
- Cada regla crítica se protege **en tres lugares**: el servicio (da un mensaje claro), la base de datos (índice, `CHECK` o clave foránea que impide el error aunque falle el servicio) y una prueba automatizada.

## Seguridad

- Autorización cerrada por defecto (`Program.cs`): toda ruta exige sesión salvo `[AllowAnonymous]`.
- Cada controlador o acción declara sus roles con las constantes de `Roles` (o de `GruposDeRoles` si se repite una combinación):
  `[Authorize(Roles = Roles.Recepcion)]`. Si un controlador mezcla niveles (consulta para varios roles, escritura solo para uno),
  cada acción lleva su propio atributo: varios `[Authorize]` se suman, no se sustituyen.
- La prueba `ControladoresTests` falla si alguna acción no declara roles. Cada módulo nuevo agrega sus rutas a `AccesoPorRolTests`.
- Cambios de estado de un usuario que afectan su acceso (desactivar) actualizan su *security stamp*; la sesión se revalida en cada petición (T-21).
- La autorización siempre se valida en el servidor.
- Los formularios que modifican datos usan `[HttpPost]` + `[ValidateAntiForgeryToken]`.
- Redirecciones a direcciones recibidas del cliente: solo si `Url.IsLocalUrl(...)`.
- Mensajes de error de login genéricos (no revelan qué correos existen).
- Notificaciones, reportes y auditoría **sin datos clínicos innecesarios** (RNF-03).

## Datos y transacciones

- Fechas y horas en **hora local** (`DateTime`), no `DateTimeOffset`: es un solo hospital.
- Los servicios reciben `TimeProvider` en vez de llamar a `DateTime.Now`, para que las pruebas controlen la hora (`RelojFijo`).
- Baja lógica (campo `Activo`) en lugar de borrar registros con historial.
- Operaciones que modifican varios registros (ingreso, egreso, reprogramar cita, salida de inventario) → **transacción explícita** (RNF-05):

  ```csharp
  await using var transaccion = await db.Database.BeginTransactionAsync();
  // ... cambios, auditoría, notificaciones ...
  await transaccion.CommitAsync();
  ```

- Listados: siempre ordenados y paginados con `PaginarAsync` (10 por página) y la vista parcial `_Paginacion`.
- Los cambios al modelo se hacen en el código y se convierten en migración
  (`dotnet ef migrations add <Nombre> --project src/MediCore.Web --output-dir Data/Migrations`).
  Las migraciones se versionan y **nunca se editan una vez compartidas**: se crea otra nueva.
  **Hay que crear la migración antes de ejecutar la aplicación o las pruebas**: EF se niega a migrar si el modelo tiene cambios pendientes.

## Pruebas (xUnit)

- Una carpeta por módulo en `tests/MediCore.Tests/`. Los nombres de las pruebas describen el comportamiento
  (`Un_usuario_inactivo_no_puede_iniciar_sesion...`).
- Las reglas críticas se prueban contra **SQL Server real** (`TestDatabase`), no contra el proveedor InMemory.
- Cada regla de negocio (RN-xx) tiene al menos una prueba del caso permitido y una del caso rechazado.
- Las pruebas que comparten base de datos (una por clase) usan datos únicos (`Guid`) y nunca asumen que las tablas están vacías.
- Hay tres niveles: **servicio** (reglas), **HTTP de extremo a extremo** (`FormulariosHttp`: pedir el formulario, tomar el token
  antifalsificación y enviarlo) y **seguridad** (roles, sesiones, guardián de controladores).
- Los textos HTML con acentos salen escapados (`á` → `&#xE1;`): en las pruebas HTTP se buscan fragmentos sin acento.
- Una etapa se considera terminada cuando compila sin errores, todas las pruebas pasan, se verificó a mano y
  `docs/` quedó actualizado.

## Git

- `main` siempre debe compilar y pasar las pruebas.
- Una rama por etapa (`etapa-0-fundacion`, `etapa-2-agenda`...). Se integra a `main` al terminar la etapa.
- Mensajes de commit en español, en presente, empezando con un verbo: `Agrega login con bloqueo por intentos fallidos`.
- Nunca se suben secretos, contraseñas ni cadenas de conexión con credenciales.

## Interfaz

- **Estructura.** `_Layout` (menú lateral, avisos de `TempData` y pie) para las pantallas con sesión; `_LayoutLogin` solo para el inicio de sesión.
  Un módulo nuevo agrega un `<li>` al menú de `_Layout`, con su icono y visible solo para los roles que lo usan (ocultar el enlace no protege nada).
- **Estilos.** Todo en `wwwroot/css/site.css`. Los colores y las medidas son variables CSS (`--mc-*`) al inicio del archivo; no se usan estilos
  en línea ni colores sueltos. Las piezas que se repiten tienen clase propia: `encabezado-pagina`, `filtros`, `panel`, `acciones-formulario`,
  `acciones-fila`, `vacio`, `enlace-volver`, `dia-horario*`, `acceso*`.
- **Iconos.** `<i class="bi bi-nombre" aria-hidden="true"></i>` seguido del texto. Un botón siempre lleva texto visible; el icono solo acompaña.
- **Estados.** Insignias suaves (`badge text-bg-success`, `-secondary`, `-warning`...): el estado nunca depende solo del color (llevan punto y texto).
- **Accesibilidad mínima.** Foco visible, enlace "Saltar al contenido", `aria-current` en el menú, texto con contraste suficiente
  y animaciones desactivadas si la persona lo pide (`prefers-reduced-motion`).
- **Las pruebas HTTP dependen de algo de marcado**: la celda `<td>{correo}</td>`, la insignia `<span class="badge text-bg-success">Activo</span>`,
  las casillas `name="EspecialidadIds" id="especialidad-N"` y ciertos textos. Al rediseñar una vista hay que conservarlos o actualizar la prueba.

## Sin internet (RNF-10)

- Bootstrap, Bootstrap Icons, la tipografía (Atkinson Hyperlegible Next) y, más adelante, Chart.js se sirven desde `wwwroot/lib`. **No** se usan CDN, fuentes web ni iconos remotos. La prueba `RecursosLocalesTests` falla si una página o una hoja de estilos apunta a una dirección externa o a un archivo que no existe.
