/* =====================================================================================================
   MediCore - Restaurar la base de datos de demostración desde un respaldo (.bak)
   Documento de análisis: RNF-10 y riesgo R5 ("respaldo de la base de datos y una instalación ensayada").

   QUÉ HACE
     Crea la base a partir del archivo .bak. Si la base ya existe, la REEMPLAZA: se pierde todo lo que tenga
     ahora y queda exactamente como estaba al hacer el respaldo. Por eso pide confirmación (@Confirmo = 1).
     Funciona también en OTRA computadora: el script decide dónde guardar los archivos de datos.

   ANTES DE EJECUTARLO
     1. CIERRA la aplicación de MediCore (si sigue abierta, mantiene la base ocupada y la restauración falla).
     2. Si el .bak está en otra carpeta o en otra computadora, cópialo a la carpeta de respaldos de tu SQL Server
        (el script la usa por omisión). SQL Server no puede leer archivos de tu Escritorio o de una USB.

   ENSAYO SIN RIESGO
     Cambia @Base a N'MediCore_ensayo': crea una base aparte y no toca la real. Compara el resumen final con el que
     mostró respaldar-bd.sql. Al terminar, bórrala desde SSMS (clic derecho > Eliminar).

   SI FALLA
     "Logical file ... is not part of database": los nombres internos del respaldo son distintos. Ejecuta
     RESTORE FILELISTONLY FROM DISK = N'ruta\al\archivo.bak';  y copia la columna LogicalName en @LogicoDatos y @LogicoLog.
     Guía completa: docs/guia-de-demostracion.md
   ===================================================================================================== */

USE master;
GO

SET NOCOUNT ON;

-- ===== Lo único que quizá necesites cambiar =====================================================
DECLARE @Base        sysname       = N'MediCore';           -- base que se crea o se reemplaza (N'MediCore_ensayo' = ensayo)
DECLARE @Carpeta     nvarchar(260) = N'';                   -- vacío = carpeta de respaldos de tu SQL Server
DECLARE @Nombre      nvarchar(200) = N'MediCore_demo.bak';  -- archivo que se restaura
DECLARE @Confirmo    bit           = 0;                     -- 1 = permito REEMPLAZAR la base si ya existe
DECLARE @LogicoDatos sysname       = N'MediCore';           -- nombre interno del archivo de datos en el respaldo
DECLARE @LogicoLog   sysname       = N'MediCore_log';       -- nombre interno del archivo de registro en el respaldo
-- =================================================================================================

-- Carpeta de respaldos: si la dejaste vacía, se usa la que tu SQL Server tiene configurada.
IF @Carpeta = N''
BEGIN
    EXEC master.dbo.xp_instance_regread
        N'HKEY_LOCAL_MACHINE',
        N'Software\Microsoft\MSSQLServer\MSSQLServer',
        N'BackupDirectory',
        @Carpeta OUTPUT;
END;

IF ISNULL(@Carpeta, N'') = N''
BEGIN
    RAISERROR(N'No pude averiguar la carpeta de respaldos de tu SQL Server. Escribe una en @Carpeta (por ejemplo N''C:\MediCoreRespaldos\''); la carpeta debe existir.', 16, 1);
    RETURN;
END;

IF RIGHT(@Carpeta, 1) <> N'\' SET @Carpeta = @Carpeta + N'\';
DECLARE @Archivo nvarchar(520) = @Carpeta + @Nombre;

-- 1) El archivo debe existir y estar sano.
BEGIN TRY
    RESTORE VERIFYONLY FROM DISK = @Archivo WITH CHECKSUM;
END TRY
BEGIN CATCH
    PRINT N'No pude leer el respaldo "' + @Archivo + N'": ' + ERROR_MESSAGE();
    PRINT N'Pistas: revisa que el archivo exista en esa carpeta y que SQL Server tenga permiso de lectura (cópialo a la carpeta de respaldos).';
    THROW;
END CATCH;

-- 2) Si la base ya existe, solo se reemplaza con tu confirmación explícita.
DECLARE @Existe bit = CASE WHEN DB_ID(@Base) IS NULL THEN 0 ELSE 1 END;

IF @Existe = 1 AND @Confirmo = 0
BEGIN
    RAISERROR(N'La base "%s" ya existe y esta restauración la REEMPLAZARÍA (se perderían sus datos actuales). Si es lo que quieres: cierra la aplicación, cambia @Confirmo a 1 y ejecuta de nuevo. Para un ensayo sin riesgo, cambia @Base a N''MediCore_ensayo''.', 16, 1, @Base);
    RETURN;
END;

-- 3) Dónde guardar los archivos: la carpeta de datos por omisión de este SQL Server (sirve en cualquier computadora).
DECLARE @RutaDatos nvarchar(260) = CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultDataPath'));
DECLARE @RutaLog   nvarchar(260) = CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultLogPath'));

IF @RutaDatos IS NULL
BEGIN
    -- Respaldo por si esa propiedad no existe (LocalDB, versiones viejas): la carpeta donde vive la base "master".
    DECLARE @Master nvarchar(260) = (SELECT physical_name FROM sys.master_files WHERE database_id = 1 AND file_id = 1);
    SET @RutaDatos = LEFT(@Master, LEN(@Master) - CHARINDEX(N'\', REVERSE(@Master)) + 1);
END;
IF @RutaLog IS NULL SET @RutaLog = @RutaDatos;

DECLARE @DestinoDatos nvarchar(520) = @RutaDatos + @Base + N'.mdf';
DECLARE @DestinoLog   nvarchar(520) = @RutaLog   + @Base + N'_log.ldf';

-- RESTORE no acepta variables en MOVE, así que la instrucción se arma como texto (con las comillas protegidas).
DECLARE @q nchar(1) = N'''';
DECLARE @Instruccion nvarchar(max) =
      N'RESTORE DATABASE ' + QUOTENAME(@Base)
    + N' FROM DISK = ' + @q + REPLACE(@Archivo, @q, @q + @q) + @q
    + N' WITH REPLACE, CHECKSUM, RECOVERY, STATS = 25,'
    + N' MOVE ' + @q + REPLACE(@LogicoDatos, @q, @q + @q) + @q + N' TO ' + @q + REPLACE(@DestinoDatos, @q, @q + @q) + @q + N','
    + N' MOVE ' + @q + REPLACE(@LogicoLog,   @q, @q + @q) + @q + N' TO ' + @q + REPLACE(@DestinoLog,   @q, @q + @q) + @q;

PRINT N'Restaurando "' + @Base + N'" desde: ' + @Archivo;
PRINT N'Archivos nuevos: ' + @DestinoDatos + N'  y  ' + @DestinoLog;

-- 4) Restaurar. Si la base existía, primero se desconecta a quien la use (por eso la aplicación debe estar cerrada).
BEGIN TRY
    IF @Existe = 1
        EXEC (N'ALTER DATABASE ' + QUOTENAME(@Base) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');

    EXEC (@Instruccion);

    EXEC (N'ALTER DATABASE ' + QUOTENAME(@Base) + N' SET MULTI_USER;');
END TRY
BEGIN CATCH
    PRINT N'La restauración falló: ' + ERROR_MESSAGE();
    PRINT N'Pistas: cierra la aplicación y cualquier ventana de SSMS que esté usando la base. Si dice "Logical file ... is not part of database", ver las instrucciones al inicio de este archivo.';

    -- Que la base anterior no se quede bloqueada en modo de un solo usuario.
    BEGIN TRY
        IF DB_ID(@Base) IS NOT NULL
            EXEC (N'ALTER DATABASE ' + QUOTENAME(@Base) + N' SET MULTI_USER;');
    END TRY
    BEGIN CATCH
        PRINT N'(No pude devolver la base a modo normal; revisa su estado en SSMS.)';
    END CATCH;

    THROW;
END CATCH;

-- 5) Contenido restaurado: debe coincidir con el resumen que mostró respaldar-bd.sql.
DECLARE @Resumen nvarchar(max) = N'
SELECT N''Usuarios''               AS Tabla, COUNT(*) AS Filas FROM {BD}.dbo.AspNetUsers
UNION ALL SELECT N''Especialidades'',        COUNT(*) FROM {BD}.dbo.Especialidades
UNION ALL SELECT N''Medicos'',               COUNT(*) FROM {BD}.dbo.Medicos
UNION ALL SELECT N''Pacientes'',             COUNT(*) FROM {BD}.dbo.Pacientes
UNION ALL SELECT N''Citas'',                 COUNT(*) FROM {BD}.dbo.Citas
UNION ALL SELECT N''Consultas'',             COUNT(*) FROM {BD}.dbo.Consultas
UNION ALL SELECT N''Habitaciones'',          COUNT(*) FROM {BD}.dbo.Habitaciones
UNION ALL SELECT N''Camas'',                 COUNT(*) FROM {BD}.dbo.Camas
UNION ALL SELECT N''Hospitalizaciones'',     COUNT(*) FROM {BD}.dbo.Hospitalizaciones
UNION ALL SELECT N''Medicamentos'',          COUNT(*) FROM {BD}.dbo.Medicamentos
UNION ALL SELECT N''Lotes'',                 COUNT(*) FROM {BD}.dbo.Lotes
UNION ALL SELECT N''MovimientosInventario'', COUNT(*) FROM {BD}.dbo.MovimientosInventario
UNION ALL SELECT N''Notificaciones'',        COUNT(*) FROM {BD}.dbo.Notificaciones
UNION ALL SELECT N''Auditoria'',             COUNT(*) FROM {BD}.dbo.Auditoria';
SET @Resumen = REPLACE(@Resumen, N'{BD}', QUOTENAME(@Base));
EXEC (@Resumen);

PRINT N'Listo. Abre la aplicación: los usuarios y contraseñas son los que había al hacer el respaldo.';
PRINT N'Si restauraste con otro nombre, la aplicación sigue apuntando a la base de siempre; para usar la de ensayo hay que cambiar la cadena de conexión.';
