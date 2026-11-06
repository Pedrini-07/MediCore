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

- No se usa el patrón *Repository*: `AppDbContext` ya es repositorio y unidad de trabajo.
- Cada regla crítica se protege **en tres lugares**: el servicio (da un mensaje claro), la base de datos (índice, `CHECK` o clave foránea que impide el error aunque falle el servicio) y una prueba automatizada.

## Seguridad

- Autorización cerrada por defecto (`Program.cs`): toda ruta exige sesión salvo `[AllowAnonymous]`.
- Cada controlador o acción declara sus roles con las constantes de `Roles`: `[Authorize(Roles = Roles.Recepcion)]`.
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

- Los cambios al modelo se hacen en el código y se convierten en migración
  (`dotnet ef migrations add <Nombre> --project src/MediCore.Web --output-dir Data/Migrations`).
  Las migraciones se versionan y **nunca se editan una vez compartidas**: se crea otra nueva.

## Pruebas (xUnit)

- Una carpeta por módulo en `tests/MediCore.Tests/`. Los nombres de las pruebas describen el comportamiento
  (`Un_usuario_inactivo_no_puede_iniciar_sesion...`).
- Las reglas críticas se prueban contra **SQL Server real** (`TestDatabase`), no contra el proveedor InMemory.
- Cada regla de negocio (RN-xx) tiene al menos una prueba del caso permitido y una del caso rechazado.
- Una etapa se considera terminada cuando compila sin errores, todas las pruebas pasan, se verificó a mano y
  `docs/` quedó actualizado.

## Git

- `main` siempre debe compilar y pasar las pruebas.
- Una rama por etapa (`etapa-0-fundacion`, `etapa-2-agenda`...). Se integra a `main` al terminar la etapa.
- Mensajes de commit en español, en presente, empezando con un verbo: `Agrega login con bloqueo por intentos fallidos`.
- Nunca se suben secretos, contraseñas ni cadenas de conexión con credenciales.

## Sin internet (RNF-10)

- Bootstrap y Chart.js se sirven desde `wwwroot/lib`. **No** se usan CDN, fuentes web ni iconos remotos.
