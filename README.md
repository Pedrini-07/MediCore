# MediCore

Sistema inteligente de gestión hospitalaria — **prototipo académico**.
Usa exclusivamente datos ficticios y no debe utilizarse para decisiones clínicas reales.

Tecnologías: C#, ASP.NET Core MVC (.NET 10), Entity Framework Core, SQL Server, ASP.NET Core Identity, Bootstrap, JavaScript con Chart.js y xUnit.

## Requisitos

| Herramienta | Para qué | Cómo comprobar |
|---|---|---|
| .NET SDK 10.0.300 o superior (ver `global.json`) | Compilar y ejecutar | `dotnet --version` |
| SQL Server (Developer, Express o LocalDB) + SSMS | Base de datos | Conectarse desde SSMS |
| Git | Control de versiones | `git --version` |
| Herramienta `dotnet-ef` | Crear migraciones | `dotnet ef --version` |
| Certificado HTTPS de desarrollo | Abrir la app con https | `dotnet dev-certs https --trust` |

Instalar `dotnet-ef` (una sola vez): `dotnet tool install --global dotnet-ef`

## Primera ejecución

Todos los comandos se ejecutan desde la carpeta raíz del repositorio.

1. **Contraseña del administrador inicial** (se guarda en *User Secrets*, fuera del repositorio).
   Debe tener mínimo 8 caracteres, con mayúscula, minúscula y número. **El texto `<tu contraseña>` es solo un marcador:
   reemplázalo (con todo y los símbolos `<>`) por la contraseña que tú elijas.**

   ```
   dotnet user-secrets set "Seed:AdminPassword" "<tu contraseña>" --project src/MediCore.Web
   ```

2. **Solo si tu SQL Server no es `localhost`** (por ejemplo `localhost\SQLEXPRESS` o `(localdb)\MSSQLLocalDB`):

   ```
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=MediCore;Trusted_Connection=True;TrustServerCertificate=True" --project src/MediCore.Web
   ```

3. **Compilar:** `dotnet build`

4. **Migraciones.** La carpeta `src/MediCore.Web/Data/Migrations` se versiona en el repositorio, así que al clonar el proyecto
   ya están todas. No hace falta "actualizar la base de datos" a mano: la aplicación aplica las migraciones pendientes al arrancar.

   Solo cuando **cambia el modelo** (una entidad o su configuración nueva) hay que crear una migración **antes de ejecutar la
   aplicación o las pruebas**; si no, EF avisa de que el modelo tiene "cambios pendientes" y se niega a continuar:

   ```
   dotnet ef migrations add <NombreDeLaMigracion> --project src/MediCore.Web --output-dir Data/Migrations
   ```

5. **Ejecutar:** `dotnet run --project src/MediCore.Web --launch-profile https`
   Entra con `Admin1@medicore.com` (el correo del administrador inicial sale de `Seed:AdminEmail` en `appsettings.json`) y la contraseña del paso 1.

## Datos de demostración

Para probar todo sin capturar datos a mano, el sistema trae un cargador de **datos ficticios**: un usuario por rol, 4 médicos con
horario, 20 pacientes, 25 citas (con consultas, canceladas y próximas), habitaciones con hospitalizaciones y 12 medicamentos con lotes
en todos los estados (normal, stock bajo, sin existencias, por caducar, vencido). Las fechas son relativas a **hoy**.

No se carga solo: hay que pedirlo y únicamente funciona en Desarrollo. Desde la raíz del repositorio, en PowerShell:

```
$env:Demostracion__Cargar = "true"
$env:Demostracion__Password = "<contraseña de los usuarios de demostración>"
dotnet run --project src/MediCore.Web --launch-profile https
```

Las cuentas se llaman como su rol y un número, todas con el dominio `@medicore.com`:

| Cuenta | Rol |
|---|---|
| `Admin1` | Administrador (la crea el arranque normal con `Seed:AdminPassword`, no este cargador) |
| `Admin2` | Administrador (segunda cuenta) |
| `Recepcion1` | Recepción |
| `Recepcion2` | Recepción, **dada de baja** (no puede entrar; sirve para mostrar el filtro de inactivos) |
| `Medico1` a `Medico4` | Médico (Dra. Salazar, Dr. Quintero, Dra. Ortega y Dr. Beltrán) |
| `Enfermeria1`, `Enfermeria2` | Enfermería |
| `Farmacia1` | Farmacia |
| `Direccion1` | Dirección |

Por ejemplo, `Enfermeria1@medicore.com`. La contraseña (mínimo 8 caracteres, con mayúscula, minúscula y número) puede ser **una sola
para todas las cuentas** o **una por cuenta**: si escribes `{usuario}` dentro, se reemplaza por el nombre de la cuenta. Con
`"{usuario}Demo1"`, `Enfermeria1` entra con `Enfermeria1Demo1` y `Medico2` con `Medico2Demo1`. Las contraseñas nunca se escriben en el
código: vienen de esta configuración (T-48). Al terminar de cargar, la aplicación arranca normal; en la consola aparece el resumen de
lo creado.

Se puede pedir otra vez sin miedo: **no duplica nada** (si todo ya estaba, avisa que no creó nada nuevo). Para dejar de pedirlo,
cierra la terminal o ejecuta `Remove-Item Env:Demostracion__Cargar, Env:Demostracion__Password`. Para empezar de cero, borra la base
de datos `MediCore` desde SSMS y vuelve a ejecutar la aplicación. **Si ya cargaste datos con los correos anteriores
(`@medicore.local`), bórrala:** el cargador busca por correo y, sobre esa base, crearía cuentas y médicos nuevos al lado de los viejos.
Detalles y motivos en `docs/decisiones.md` (T-43 y T-48).

## Alertas de inventario

La pantalla **Alertas** (Farmacia y Administrador) muestra los medicamentos con stock en el mínimo o por debajo y los lotes que caducan pronto.
Los avisos de la bandeja salen **al instante** cuando Farmacia registra un lote, registra un movimiento o cambia el stock mínimo (T-50). Además, un
proceso en segundo plano revisa el inventario **al arrancar y cada 30 minutos**, para lo que pasa sin que nadie toque nada (por ejemplo, un lote que
entra a la ventana de caducidad). En los dos casos el aviso llega a la bandeja de Farmacia y Administración, como máximo uno por situación y por día.
Se ajusta en `appsettings.json`:

```
"Inventario": { "DiasAvisoCaducidad": 30 },
"Alertas": { "Habilitado": true, "IntervaloMinutos": 30 }
```

Con `Habilitado: false` el proceso no corre (la pantalla y los avisos inmediatos siguen funcionando). Detalles y motivos en `docs/decisiones.md` (T-42, T-44 y T-50).

## Dashboard

La pantalla **Dashboard** (Dirección y Administrador, solo lectura) muestra las **citas** programadas, atendidas y canceladas del periodo que elijas
(por defecto, el mes en curso; también *Hoy*, *Esta semana*, *Este mes* y *Todas*), la **ocupación de camas** y las **existencias críticas** (medicamentos
con stock en el mínimo o por debajo). El periodo solo cambia las citas: camas y existencias son las de hoy. Las gráficas usan Chart.js, que viaja dentro del
proyecto (`wwwroot/lib/chartjs`), y las cifras salen de consultas reales a la base de datos. No necesita configuración. Detalles y motivos en `docs/decisiones.md` (T-45).

## Respaldo y restauración de la base de demostración

Para no depender de que todo salga bien el día de la exposición, hay dos scripts en `scripts/` que se abren en SSMS:
`respaldar-bd.sql` guarda la base en un archivo `MediCore_demo.bak` y comprueba que no esté dañado; `restaurar-bd.sql` la vuelve a crear
desde ese archivo (también en otra computadora). La restauración **no hace nada si la base ya existe** hasta que cambies `@Confirmo` a `1`, y
conviene **ensayarla primero con otro nombre** (`@Base = N'MediCore_ensayo'`). Cierra la aplicación antes de restaurar. El archivo `.bak` no se
sube a Git: contiene usuarios y contraseñas cifradas. Paso a paso, lista de verificación y recorrido de la demo en
[`docs/guia-de-demostracion.md`](docs/guia-de-demostracion.md); motivos en `docs/decisiones.md` (T-46).

## Pruebas

```
dotnet test
```

Las pruebas que usan base de datos crean y borran bases temporales llamadas `MediCore_Test_*` en tu SQL Server
(usan autenticación de Windows; tu usuario necesita permiso para crear bases de datos).
Si tu SQL Server no es `localhost`, define la variable de entorno `MEDICORE_TEST_SERVER`
(por ejemplo `setx MEDICORE_TEST_SERVER "localhost\SQLEXPRESS"` y reinicia la terminal o Visual Studio).

## Estructura

```
MediCore.slnx
global.json            versión fija del SDK
docs/                  decisiones, modelo de datos, convenciones, guía de demostración y revisión contra el documento
scripts/               respaldo y restauración de la base de datos (T-SQL, para SSMS)
src/MediCore.Web/
  Authorization/       roles y políticas
  Controllers/         reciben la petición y devuelven una vista (sin reglas de negocio)
  Data/                DbContext, configuración de tablas, migraciones y datos iniciales
  Domain/Entities/     las clases que representan las tablas
  Seguridad/           cabeceras de seguridad HTTP (T-47)
  Services/            reglas de negocio, una carpeta por módulo
  ViewModels/          datos que necesita cada pantalla
  Views/               pantallas (Razor)
  wwwroot/lib/         Bootstrap, iconos, tipografía y Chart.js locales (la demo funciona sin internet)
tests/MediCore.Tests/  pruebas xUnit
```

## Documentación

- [Decisiones técnicas y funcionales](docs/decisiones.md)
- [Modelo de datos](docs/modelo-datos.md)
- [Convenciones de código y de trabajo](docs/convenciones.md)
- [Permisos por tabla: quién crea, consulta, actualiza y elimina](docs/permisos-por-tabla.md)
- [Guía de demostración y respaldo](docs/guia-de-demostracion.md)
- [Instalar MediCore en otra laptop](docs/instalacion-en-otra-laptop.md)
- [Cumplimiento: requisitos del documento de análisis contra lo construido](docs/cumplimiento.md)

## Estado

| Etapa | Estado |
|---|---|
| 0. Fundación (Identity, roles, login, layout, auditoría y notificaciones base) | Terminada |
| 1. Catálogos y personas | Terminada |
| &nbsp;&nbsp;1A. Usuarios (RF-03) y especialidades (RF-06) | Terminada |
| &nbsp;&nbsp;1B. Médicos (RF-05) y horarios (RF-07), con varias especialidades por médico y rediseño visual | Terminada |
| &nbsp;&nbsp;1C. Pacientes (RF-04) | Terminada |
| 2. Agenda | Terminada |
| &nbsp;&nbsp;2A. Programar citas (RF-08, RF-09) y calendario por médico y día (RF-12) | Terminada |
| &nbsp;&nbsp;2B. Cancelar y reprogramar (RF-11), avisos al médico (RF-13) y bandeja mínima | Terminada |
| 3. Consultas y diagnósticos (RF-14, RF-15, RF-16) | Terminada |
| 4. Hospitalización: habitaciones y camas (RF-17), ingreso (RF-18, RF-19), egreso (RF-20) y tablero de camas con ocupación (RF-21) | Terminada |
| 5. Farmacia y alertas | Terminada |
| &nbsp;&nbsp;5A. Medicamentos (RF-22), lotes (RF-23), movimientos (RF-24), existencias (RF-25), salidas sin exceder lo disponible (RF-26) y lote sugerido sin vencidos (RF-28) | Terminada |
| &nbsp;&nbsp;5B. Alertas de stock mínimo y caducidad (RF-27), avisos sin duplicados (RF-29) y pantalla de alertas (CU-10) | Terminada |
| 6. Dashboard: citas por estado (RF-31), ocupación de camas y existencias críticas con gráficas (RF-32, CU-11) | Terminada |
| 7. Cierre y demo: datos de demostración (T-43), respaldo y restauración (T-46), guía de demostración, repaso contra el documento y cabeceras de seguridad (T-47) | En verificación |
| 8. CRUD completo pedido por el profesor: tipos de habitación normalizados, roles personalizados y descarte de notificaciones (T-49) | En verificación |
| 9. Avisos de inventario al instante, sin esperar al reloj ni reiniciar la aplicación (T-50) | En verificación |
| 10. CRUD de diagnósticos: el médico edita, agrega y retira diagnósticos desde la pantalla de la consulta (T-51) | En verificación |
