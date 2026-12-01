/* =====================================================================================================
   MediCore - Respaldo de la base de datos de demostración
   Documento de análisis: RNF-10 ("existe respaldo de la base de datos de demostración") y riesgo R5.

   QUÉ HACE
     Guarda una copia completa de la base en un archivo .bak y comprueba que el archivo sea legible.
     Después muestra cuántas filas tiene cada tabla, para comparar con lo que muestre la restauración.
     No cambia nada en la base: solo la lee. Usa COPY_ONLY, así que no altera otras rutinas de respaldo.

   CÓMO USARLO
     1. Abre este archivo en SSMS (conectado a tu SQL Server) y pulsa Ejecutar (F5).
     2. Casi siempre no hace falta cambiar nada: deja @Carpeta vacío y usa la carpeta de respaldos de tu SQL Server.
     3. Copia el .bak que indica el mensaje a una memoria USB o a la nube. NO lo subas a Git (los .bak están ignorados).

   SI FALLA
     "Operating system error 5 (Access is denied)": la cuenta de SQL Server no puede escribir en esa carpeta.
     Deja @Carpeta vacío o elige una carpeta donde sí pueda (con LocalDB sirve cualquiera de tu usuario).
     Guía completa: docs/guia-de-demostracion.md
   ===================================================================================================== */

USE master;
GO

SET NOCOUNT ON;

-- ===== Lo único que quizá necesites cambiar =====================================================
DECLARE @Base    sysname       = N'MediCore';           -- base que se respalda
DECLARE @Carpeta nvarchar(260) = N'';                   -- vacío = carpeta de respaldos de tu SQL Server (recomendado)
DECLARE @Nombre  nvarchar(200) = N'MediCore_demo.bak';  -- nombre del archivo; si ya existe, se reemplaza
-- =================================================================================================

IF DB_ID(@Base) IS NULL
BEGIN
    RAISERROR(N'No existe la base de datos "%s" en este servidor. Revisa el valor de @Base.', 16, 1, @Base);
    RETURN;
END;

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

BEGIN TRY
    PRINT N'Respaldando "' + @Base + N'" en: ' + @Archivo;

    BACKUP DATABASE @Base
        TO DISK = @Archivo
        WITH COPY_ONLY, INIT, CHECKSUM, STATS = 25,
             NAME = N'MediCore - respaldo de demostración',
             DESCRIPTION = N'Datos ficticios. Prototipo académico.';

    RESTORE VERIFYONLY FROM DISK = @Archivo WITH CHECKSUM;
    PRINT N'Verificación correcta: el archivo se puede leer y no está dañado.';
END TRY
BEGIN CATCH
    PRINT N'El respaldo no se pudo completar: ' + ERROR_MESSAGE();
    PRINT N'Pistas: si dice "Operating system error 5", SQL Server no puede escribir en esa carpeta; usa otra en @Carpeta.';
    PRINT N'Si dice que el archivo está en uso, ciérralo (por ejemplo, si lo tienes abierto en otro programa).';
    THROW;
END CATCH;

-- Cuándo terminó y cuánto pesa (según el historial de SQL Server).
SELECT TOP (1)
       bs.backup_finish_date                            AS Terminado,
       CAST(bs.backup_size / 1048576.0 AS decimal(10, 2)) AS [Tamaño (MB)],
       @Archivo                                         AS Archivo
FROM msdb.dbo.backupset AS bs
WHERE bs.database_name = @Base
ORDER BY bs.backup_set_id DESC;

-- Contenido de la base en este momento: compáralo con el resumen que da restaurar-bd.sql.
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

PRINT N'Listo. Copia el archivo a un lugar seguro (USB o nube). No lo subas a Git.';
