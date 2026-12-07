# Guía de demostración y respaldo

Cubre **RNF-10** ("las funciones principales funcionan sin internet y existe respaldo de la base de datos de demostración") y el riesgo **R5** del documento de análisis ("fallas durante la exposición": datos de demostración, respaldo de la base de datos e instalación ensayada).

Todo se hace con dos archivos que abres en SSMS, en la carpeta `scripts/`. La aplicación no tiene botones de respaldo a propósito (ver T-46 en `decisiones.md`).

| Archivo | Para qué sirve |
|---|---|
| `scripts/respaldar-bd.sql` | Guarda una copia de la base en un archivo `MediCore_demo.bak` y comprueba que no esté dañado |
| `scripts/restaurar-bd.sql` | Vuelve a crear la base desde ese archivo, en esta computadora o en otra |

## 1. Respaldar o reconstruir: cuál usar

Los datos de demostración tienen fechas **relativas al día en que se cargaron** (citas en los próximos días hábiles, un lote que caduca en 12 días). Por eso hay dos herramientas distintas:

| Situación | Qué hacer | Resultado |
|---|---|---|
| Algo se rompió o alguien cambió datos durante la demo | **Restaurar** el respaldo | La base queda **exactamente** como cuando hiciste el respaldo, con las mismas fechas |
| Pasaron días y quieres citas y caducidades "de hoy" | **Reconstruir**: borrar la base y cargar los datos de demostración otra vez (README, "Datos de demostración") | Datos nuevos con fechas de hoy |

Recomendación: **la mañana de la demo**, reconstruye la base con los datos de demostración, revisa que todo se vea bien y **entonces** haz el respaldo. Así el respaldo tiene fechas de ese día. Un respaldo hecho la semana anterior y restaurado el día de la demo funciona, pero mostrará citas "próximas" que ya pasaron.

## 2. Hacer un respaldo

1. En SSMS: **Archivo > Abrir > Archivo…** y elige `scripts/respaldar-bd.sql`. Comprueba que arriba esté conectado a tu SQL Server.
2. Pulsa **Ejecutar** (F5). Normalmente no hace falta cambiar nada: usa la carpeta de respaldos de tu SQL Server.
3. En la pestaña **Mensajes** debe aparecer `Verificación correcta`. En **Resultados** verás cuándo terminó, cuánto pesa, dónde quedó y cuántas filas tiene cada tabla.
4. **Copia el archivo `.bak`** a una memoria USB o a la nube (el mensaje dice dónde quedó). Un respaldo que vive solo en la computadora que falla no sirve.

El respaldo **no se sube a Git**: está en `.gitignore` porque contiene los usuarios y las contraseñas cifradas (aunque sean ficticios).

Si prefieres la terminal: `sqlcmd -S localhost -E -i scripts/respaldar-bd.sql` (cambia `localhost` por tu servidor si es otro).

## 3. Restaurar

> **Restaurar sobre una base que ya existe la reemplaza: se pierde todo lo que tenga en ese momento.** Por eso el script exige que cambies `@Confirmo` a `1`.

1. **Cierra la aplicación** de MediCore (si sigue corriendo, mantiene la base ocupada).
2. Si el `.bak` está en otra carpeta, otra computadora o una USB, **cópialo a la carpeta de respaldos de tu SQL Server** (la que mostró `respaldar-bd.sql`). SQL Server no puede leer tu Escritorio ni una USB.
3. Abre `scripts/restaurar-bd.sql`. Para reemplazar la base real, cambia `@Confirmo` a `1`. Ejecuta (F5).
4. Los mensajes muestran el avance y, al final, el resumen de filas por tabla. **Debe coincidir** con el que dio el respaldo.
5. Abre la aplicación. Los usuarios y contraseñas son los que había al hacer el respaldo. Si ya tenías una sesión abierta en el navegador, vuelve a iniciar sesión.

### Ensayo sin riesgo

Para comprobar que tu respaldo sirve **sin tocar la base real**: en `restaurar-bd.sql` cambia `@Base` a `N'MediCore_ensayo'` (con `@Confirmo` en `0`) y ejecuta. Se crea una base aparte. Compara el resumen con el del respaldo y, al terminar, bórrala en SSMS (clic derecho sobre `MediCore_ensayo` > **Eliminar**, con la casilla "Cerrar conexiones existentes").

### En otra computadora (si falla la de la exposición)

Es el caso para el que sirve todo esto. Hay una guía completa, con lista de verificación y problemas comunes, en [`instalacion-en-otra-laptop.md`](instalacion-en-otra-laptop.md). En resumen, en la computadora nueva:

1. Instala lo de la tabla "Requisitos" del README (SDK de .NET, SQL Server, Git) y ejecuta `dotnet dev-certs https --trust`.
2. Clona el repositorio y ejecuta `dotnet build` desde su carpeta raíz.
3. Copia el `.bak` a la carpeta de respaldos del SQL Server de esa computadora y ejecuta `restaurar-bd.sql` (la base no existe, así que no pide confirmación).
4. Si ese SQL Server **no** es `localhost`, configura la cadena de conexión como en el paso 2 de "Primera ejecución" del README.
5. Ejecuta `dotnet run --project src/MediCore.Web --launch-profile https`. **No hace falta** la contraseña del administrador en *User Secrets*: el usuario ya viene en la base restaurada.

El SQL Server de destino debe ser de la **misma versión o más nueva** que donde se hizo el respaldo; una versión anterior no puede restaurarlo.

## 4. Lista de verificación para la demo

**La víspera o la mañana de la demo**

- [ ] `dotnet build` sin errores y `dotnet test` en verde.
- [ ] `dotnet list package --vulnerable --include-transitive` sin vulnerabilidades (si aparece alguna, revisar T-17).
- [ ] Base reconstruida con los datos de demostración (fechas de hoy).
- [ ] Recorrido de la sección 5 hecho una vez, con cada rol, sin errores.
- [ ] **Sin internet** (apaga el Wi-Fi): la aplicación, los iconos, la tipografía y las gráficas se ven igual (RNF-10).
- [ ] Ventana angosta o modo móvil (F12 > modo dispositivo): las pantallas principales se pueden usar (RNF-06).
- [ ] Tiempos: las pantallas principales cargan en menos de 3 segundos (RNF-07; F12 > Red, mira el tiempo total).
- [ ] Respaldo hecho y copiado fuera de la computadora (USB o nube).
- [ ] Ensayo de restauración hecho (`MediCore_ensayo`), con el mismo resumen de filas.
- [ ] Copia del repositorio fuera de la computadora (clon o ZIP).
- [ ] Contraseñas del administrador y de los usuarios de demostración anotadas **fuera del repositorio**.

**Quince minutos antes**

- [ ] Aplicación arrancada con `dotnet run --project src/MediCore.Web --launch-profile https`.
- [ ] Sesión iniciada una vez con cada rol que vas a mostrar (el primer arranque de cada pantalla es el más lento).

**Si algo falla durante la demo**

1. Cierra la aplicación (Ctrl+C en la terminal).
2. Ejecuta `restaurar-bd.sql` con `@Confirmo = 1`.
3. Vuelve a ejecutar la aplicación. Todo el proceso toma unos minutos.

## 5. Recorrido sugerido (10 a 15 minutos)

Sigue los cuatro flujos prioritarios del documento (sección 3.3) y los indicadores de cada objetivo. Los correos de los usuarios de demostración están en el README; todos comparten la contraseña que elegiste al cargar los datos.

| Paso | Rol | Qué mostrar | Objetivo |
|---|---|---|---|
| 1 | Recepción | Programar una cita; después intentar otra en la misma hora del mismo médico (se rechaza) y otra fuera de su horario (se rechaza) | OE2 |
| 2 | Recepción | Cancelar o reprogramar una cita: el horario anterior queda libre y el médico recibe un aviso | RF-11, RF-13 |
| 3 | Médico | Registrar una consulta con diagnósticos desde su agenda; Recepción no puede abrirla | OE3 |
| 4 | Enfermería | Ingresar a un paciente en una cama libre y registrar un egreso: la cama se libera y el porcentaje de ocupación cambia | OE4 |
| 5 | Farmacia | Intentar una salida mayor a lo disponible (se rechaza); ver el lote sugerido y la pantalla de alertas | OE5, OE6 |
| 6 | Dirección | Abrir el dashboard y cambiar el periodo. Opcional, para mostrar que las cifras son reales: elige *Todas* y compáralas con lo que da SSMS en `SELECT Estado, COUNT(*) FROM MediCore.dbo.Citas GROUP BY Estado;` | OE7 |

## 6. Problemas comunes

| Síntoma (mensaje de SSMS) | Causa | Qué hacer |
|---|---|---|
| `Operating system error 5 (Access is denied)` al respaldar | La cuenta de SQL Server no puede escribir en esa carpeta | Deja `@Carpeta` vacío, o usa una carpeta donde sí pueda (con LocalDB sirve cualquiera de tu usuario) |
| `Cannot open backup device … Operating system error 2 o 5` al restaurar | El archivo no está en esa carpeta o SQL Server no puede leerlo | Cópialo a la carpeta de respaldos de tu SQL Server |
| `Exclusive access could not be obtained because the database is in use` | La aplicación o una ventana de SSMS sigue usando la base | Cierra la aplicación y las consultas abiertas sobre `MediCore`; vuelve a ejecutar |
| `Logical file 'X' is not part of database` | Los nombres internos del respaldo no son `MediCore` y `MediCore_log` | Ejecuta `RESTORE FILELISTONLY FROM DISK = N'ruta\archivo.bak';` y copia la columna `LogicalName` en `@LogicoDatos` y `@LogicoLog` |
| `The backup set holds a backup of a database other than the existing …` | Estás reemplazando una base distinta | Revisa `@Base` |
| `…was created by a more recent version of SQL Server` | El SQL Server de destino es más viejo | Instala la misma versión o una más nueva |
| La aplicación pide iniciar sesión otra vez tras restaurar | La sesión del navegador ya no corresponde a la base restaurada | Es normal: vuelve a entrar |

## 7. Qué guarda y qué no guarda el respaldo

- **Sí:** toda la base de datos: usuarios con sus contraseñas cifradas, pacientes, citas, consultas, camas, medicamentos, avisos y auditoría.
- **No:** el código (está en Git), la cadena de conexión y la contraseña inicial del administrador (viven en *User Secrets*, fuera de la base y del repositorio) ni los datos de demostración "nuevos" (para eso, reconstruye).
