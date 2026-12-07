# Instalar MediCore en otra laptop

Para dejar la aplicación corriendo en local en cada computadora de la exposición. Los pasos son los mismos en las tres. Asumo **Windows 10 u 11** y una cuenta con permisos de administrador. Hazlo todo **con internet**: el primer `dotnet build` descarga paquetes. Después la aplicación funciona sin conexión (RNF-10).

## 0. Antes de empezar, en tu laptop principal

1. **Sube a GitHub todo lo que está en tu carpeta** (`git add -A`, `git commit`, `git push`). Las otras laptops reciben el proyecto con `git clone`; si falta algo sin subir, no lo tendrán (por ejemplo, los scripts de `scripts/`).
2. **Haz el respaldo** de la base con `scripts/respaldar-bd.sql` (guía de demostración, sección 2) y copia el `MediCore_demo.bak` a una memoria USB o a la nube. El `.bak` **no está en Git** a propósito.
3. **Anota la versión de tu SQL Server**: en SSMS ejecuta `SELECT @@VERSION;`. Las otras laptops deben tener **esa versión o una más nueva**; una más vieja no puede restaurar el respaldo.
4. Ten a la mano la contraseña del administrador y la de los usuarios de demostración. Viajan dentro del respaldo: serán las mismas en las tres laptops.

## 1. Qué instalar en cada laptop

| Programa | Para qué sirve | Detalles | Cómo comprobar |
|---|---|---|---|
| **.NET SDK 10** (versión 10.0.300 o más reciente) | Compilar y ejecutar la aplicación | Instala el **SDK**, no solo el "runtime": `dotnet run` compila el proyecto. Descarga en dotnet.microsoft.com/download | `dotnet --version` muestra `10.0.300` o mayor |
| **SQL Server** (Developer o Express) | La base de datos | Misma versión o más nueva que la de tu laptop principal. Instalación **personalizada**: instancia **predeterminada** (así se llama `localhost`, sin cambiar nada), autenticación de Windows y, en "Configuración del motor de base de datos", pulsa **Agregar usuario actual** como administrador | El servicio "SQL Server (MSSQLSERVER)" está en ejecución (`services.msc`) |
| **SQL Server Management Studio (SSMS)** | Abrir y ejecutar los scripts de respaldo y restauración | Se instala aparte de SQL Server | Abre y conecta a `localhost` |
| **Git** | Descargar el proyecto | | `git --version` |

**No hace falta instalar:** `dotnet-ef` (solo sirve para crear migraciones nuevas), Visual Studio ni Node. Express es más ligero que Developer y alcanza para la demo; si eliges Express, procura elegir también la **instancia predeterminada** en la instalación personalizada, porque la de nombre `SQLEXPRESS` te obliga a cambiar la cadena de conexión (paso 6). LocalDB no se recomienda: los scripts de respaldo no se pensaron para él.

## 2. Pasos en cada laptop

Marca cada paso en la lista de la sección 4.

**Paso 1. Instalar** lo de la sección 1 y reiniciar la laptop si algún instalador lo pide.

**Paso 2. Certificado HTTPS de desarrollo** (una sola vez, en PowerShell):

```
dotnet dev-certs https --trust
```

Windows muestra un cuadro para confirmar; acepta.

**Paso 3. Descargar el proyecto:**

```
git clone <dirección del repositorio de GitHub>
cd MediCore
```

Comprueba con `git branch` que estás en la rama que ya incluye la Etapa 7 (que existan `scripts\respaldar-bd.sql` y `scripts\restaurar-bd.sql`).

**Paso 4. Compilar** (con internet; descarga los paquetes de NuGet):

```
dotnet build
```

Debe terminar con `Build succeeded` (o `Compilación correcta`, según el idioma de Windows) y 0 errores.

**Paso 5. Crear la base de datos.** Elige una opción:

**Opción A (recomendada): restaurar tu respaldo.** Las tres laptops quedan con **exactamente los mismos datos**, usuarios y contraseñas.

1. Copia `MediCore_demo.bak` a la **carpeta de respaldos de ese SQL Server**. SQL Server no puede leer el Escritorio ni una USB. Para saber cuál es, en SSMS ejecuta:

   ```sql
   EXEC master.dbo.xp_instance_regread N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'BackupDirectory';
   ```

   (Suele ser algo como `C:\Program Files\Microsoft SQL Server\MSSQL16.MSSQLSERVER\MSSQL\Backup`; el número cambia según la versión.)
2. En SSMS: **Archivo > Abrir > Archivo…** y elige `scripts\restaurar-bd.sql`. Comprueba que arriba esté conectado a `localhost`.
3. Pulsa **Ejecutar** (F5). Como la base todavía no existe, no pide confirmación.
4. En **Mensajes** debe aparecer que la verificación fue correcta, y al final el resumen de filas por tabla. **Debe coincidir** con el que dio el respaldo.

**Opción B: base vacía con datos de demostración nuevos.** Cada laptop queda con datos parecidos pero no idénticos (las fechas son relativas al día en que se cargan). Sirve si no tienes el `.bak`. Si tu SQL Server no se llama `localhost`, haz **antes** el paso 6. Desde la carpeta del proyecto, en PowerShell:

```
dotnet user-secrets set "Seed:AdminPassword" "<contraseña del administrador>" --project src/MediCore.Web
$env:Demostracion__Cargar = "true"
$env:Demostracion__Password = "<contraseña de los usuarios de demostración>"
dotnet run --project src/MediCore.Web --launch-profile https
```

Reemplaza los textos entre `<>` (con todo y los símbolos) por contraseñas que tú elijas: mínimo 8 caracteres, con mayúscula, minúscula y número. Si en la contraseña de demostración escribes `{usuario}` (por ejemplo `{usuario}Demo1`), cada cuenta tiene la suya: `Enfermeria1` entra con `Enfermeria1Demo1`. Las cuentas son `Admin1`, `Admin2`, `Recepcion1`, `Medico1` a `Medico4`, `Enfermeria1`, `Enfermeria2`, `Farmacia1` y `Direccion1`, todas `@medicore.com` (lista completa en el README). *User Secrets* se guarda **en cada computadora**, no en el repositorio, así que hay que ponerlo en cada laptop. Cuando la aplicación termine de cargar, ciérrala (Ctrl+C) y sigue con el paso 7 en una terminal nueva, para que `Demostracion__Cargar` ya no esté puesta.

**Paso 6. Solo si tu SQL Server no se llama `localhost`** (por ejemplo `localhost\SQLEXPRESS`):

```
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=MediCore;Trusted_Connection=True;TrustServerCertificate=True" --project src/MediCore.Web
```

**Paso 7. Ejecutar:**

```
dotnet run --project src/MediCore.Web --launch-profile https
```

Se abre el navegador en `https://localhost:7080`. Entra con `Admin1@medicore.com` (si restauraste el respaldo, la contraseña que tenía el administrador cuando lo hiciste). Para cerrar la aplicación, Ctrl+C en la terminal.

**Paso 8. Comprobar sin internet.** Desconecta el Wi-Fi, ejecuta la aplicación y revisa que se vean las gráficas del Dashboard, los iconos y el estilo. Si algo falla aquí, es mejor enterarte hoy que frente al profesor.

## 3. Problemas comunes

| Qué ves | Causa probable | Qué hacer |
|---|---|---|
| `A compatible .NET SDK was not found` o `dotnet --version` muestra otra versión | Falta el SDK 10.0.300 o más reciente (lo pide `global.json`) | Instala el SDK 10 y abre una terminal nueva |
| SSMS: *"La cadena de certificados fue emitida por una entidad que no es de confianza"* | SSMS reciente exige cifrado | En la ventana de conexión, marca **Confiar en el certificado del servidor** |
| `Login failed for user '...'` | Tu usuario de Windows no es administrador de ese SQL Server | En SSMS (con otra cuenta administradora): Seguridad > Inicios de sesión > Nuevo, agrega tu usuario de Windows y dale el rol `sysadmin` |
| *"A network-related or instance-specific error"* | El servicio de SQL Server está detenido, o la instancia tiene nombre (`SQLEXPRESS`) | Inicia el servicio en `services.msc`; si la instancia tiene nombre, paso 6 |
| Al restaurar: `Cannot open backup device` / *error del sistema operativo 5* | El `.bak` no está en la carpeta de respaldos de ese SQL Server | Cópialo ahí (paso 5, opción A, punto 1) |
| Al restaurar: *"fue respaldada en un servidor con la versión … incompatible"* | El SQL Server de esta laptop es más viejo que el de origen | Instala una versión igual o más nueva |
| Al restaurar: la base está en uso | La aplicación sigue abierta | Ciérrala (Ctrl+C) y repite |
| El navegador avisa que la conexión no es privada | No se confió en el certificado de desarrollo | Repite el paso 2 y reinicia el navegador. Como alternativa: `--launch-profile http` y abre `http://localhost:5080` |
| *"address already in use"* | Otra copia de la aplicación sigue corriendo (puertos 7080 y 5080) | Cierra la otra terminal o ciérrala desde el Administrador de tareas |

## 4. Lista de verificación (una columna por laptop)

| Comprobación | Laptop 1 | Laptop 2 | Laptop 3 |
|---|---|---|---|
| `dotnet --version` muestra 10.0.300 o mayor | ☐ | ☐ | ☐ |
| SSMS conecta a `localhost` | ☐ | ☐ | ☐ |
| `dotnet dev-certs https --trust` aceptado | ☐ | ☐ | ☐ |
| `git clone` hecho y `dotnet build` sin errores | ☐ | ☐ | ☐ |
| Base restaurada y el resumen de filas coincide con el respaldo | ☐ | ☐ | ☐ |
| Entra como administrador | ☐ | ☐ | ☐ |
| Entra con un usuario de demostración (por ejemplo `Recepcion1@medicore.com`) | ☐ | ☐ | ☐ |
| El Dashboard muestra las gráficas | ☐ | ☐ | ☐ |
| Todo lo anterior funciona **sin internet** | ☐ | ☐ | ☐ |

## Por qué se instala así y no copiando la aplicación ya compilada

La demostración corre con `dotnet run` en modo **Desarrollo**: es el único modo en el que el cargador de datos de demostración está permitido (T-43) y el que se probó. Una versión publicada (`dotnet publish`) correría en modo Producción, con otro comportamiento de errores y de secretos, y no se ha ensayado. Por eso se recomienda clonar el proyecto, y a cambio solo hay que instalar las herramientas una vez por laptop.
