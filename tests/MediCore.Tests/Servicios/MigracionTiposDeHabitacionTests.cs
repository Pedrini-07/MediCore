using MediCore.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-49: las dos migraciones nuevas deben conservar los datos que ya existen. Aquí se crea una base de datos con el esquema ANTERIOR
/// (hasta AgregaFarmacia), se le insertan habitaciones y una notificación con el formato viejo, se aplican las migraciones nuevas y se
/// comprueba que nada se perdió: cada habitación conserva su tipo, y volver atrás también funciona. También se comprueba que el modelo del
/// código coincide con la instantánea de las migraciones (si no, EF se negaría a arrancar la aplicación).
/// Usa su propia base de datos (no la de <see cref="TestDatabase"/> ya migrada), porque necesita detenerse a mitad del camino.
/// </summary>
public sealed class MigracionTiposDeHabitacionTests : IAsyncLifetime
{
    private const string MigracionAnterior = "20261127215341_AgregaFarmacia";
    private const string MigracionDeTipos = "20261205200000_NormalizaTiposDeHabitacion";
    private const string MigracionDeDescarte = "20261205201000_AgregaDescarteDeNotificaciones";

    private readonly TestDatabase _db = new();

    public Task InitializeAsync() => Task.CompletedTask; // a propósito sin migrar: cada prueba avanza hasta donde necesita

    public Task DisposeAsync() => _db.DisposeAsync();

    private async Task MigrarAsync(string? destino = null)
    {
        await using var contexto = _db.CrearContexto();
        await contexto.GetService<IMigrator>().MigrateAsync(destino);
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var contexto = _db.CrearContexto();
        await contexto.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<List<string>> TextosAsync(string sql)
    {
        await using var contexto = _db.CrearContexto();
        return await contexto.Database.SqlQueryRaw<string>(sql).ToListAsync();
    }

    private async Task<int> NumeroAsync(string sql)
    {
        await using var contexto = _db.CrearContexto();
        return (await contexto.Database.SqlQueryRaw<int>(sql).ToListAsync()).Single();
    }

    private const string InsertarHabitacionesViejas =
        "INSERT INTO [Habitaciones] ([Codigo], [Tipo], [Activa]) VALUES " +
        "(N'M-1', N'General', 1), (N'M-2', N'Individual', 1), (N'M-3', N'CuidadosIntensivos', 0);";

    [Fact]
    public void El_modelo_del_codigo_coincide_con_la_instantanea_de_las_migraciones()
    {
        // Si falla, falta una migración (o la instantánea escrita a mano no coincide con el modelo): ejecuta
        // "dotnet ef migrations add <nombre>" y compara el resultado con las migraciones de T-49.
        using var contexto = _db.CrearContexto();

        Assert.False(contexto.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Al_normalizar_cada_habitacion_conserva_su_tipo_y_quedan_los_tres_tipos_de_siempre()
    {
        await MigrarAsync(MigracionAnterior);
        await EjecutarAsync(InsertarHabitacionesViejas);

        await MigrarAsync(MigracionDeTipos);

        var habitaciones = await TextosAsync(
            "SELECT CONCAT(h.[Codigo], N'|', t.[Nombre], N'|', CAST(h.[Activa] AS int)) AS [Value] " +
            "FROM [Habitaciones] AS h INNER JOIN [TiposHabitacion] AS t ON t.[Id] = h.[TipoHabitacionId] ORDER BY h.[Codigo]");
        Assert.Equal(new[] { "M-1|General|1", "M-2|Individual|1", "M-3|Cuidados intensivos|0" }, habitaciones.ToArray());

        var tipos = await TextosAsync("SELECT CONCAT([Nombre], N'|', CAST([Activo] AS int)) AS [Value] FROM [TiposHabitacion] ORDER BY [Nombre]");
        Assert.Equal(new[] { "Cuidados intensivos|1", "General|1", "Individual|1" }, tipos.ToArray());
    }

    [Fact]
    public async Task Al_normalizar_desaparece_la_columna_vieja_y_la_nueva_es_obligatoria_con_su_llave_foranea()
    {
        await MigrarAsync(MigracionAnterior);

        await MigrarAsync(MigracionDeTipos);

        Assert.Equal(1, await NumeroAsync("SELECT CASE WHEN COL_LENGTH(N'Habitaciones', N'Tipo') IS NULL THEN 1 ELSE 0 END AS [Value]"));
        Assert.Equal(0, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM sys.check_constraints WHERE [name] = N'CK_Habitaciones_Tipo'"));
        Assert.Equal(0, await NumeroAsync(
            "SELECT CAST(c.[is_nullable] AS int) AS [Value] FROM sys.columns AS c " +
            "WHERE c.[object_id] = OBJECT_ID(N'Habitaciones') AND c.[name] = N'TipoHabitacionId'"));
        Assert.Equal(1, await NumeroAsync(
            "SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE [name] = N'FK_Habitaciones_TiposHabitacion_TipoHabitacionId'"));
        // Sin valor por defecto: una habitación nueva debe elegir su tipo a propósito.
        Assert.Equal(0, await NumeroAsync(
            "SELECT COUNT(*) AS [Value] FROM sys.default_constraints WHERE [parent_object_id] = OBJECT_ID(N'Habitaciones')" +
            " AND [parent_column_id] = COLUMNPROPERTY(OBJECT_ID(N'Habitaciones'), N'TipoHabitacionId', 'ColumnId')"));
    }

    [Fact]
    public async Task Una_base_vacia_tambien_migra_y_deja_los_tres_tipos()
    {
        await MigrarAsync();

        Assert.Equal(3, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [TiposHabitacion]"));
        Assert.Equal(0, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [Habitaciones]"));
    }

    [Fact]
    public async Task Las_notificaciones_que_ya_existian_quedan_sin_descartar()
    {
        await MigrarAsync(MigracionDeTipos); // todo menos el descarte
        await EjecutarAsync(
            "INSERT INTO [AspNetUsers] ([Id], [NombreCompleto], [Activo], [EmailConfirmed], [PhoneNumberConfirmed], [TwoFactorEnabled], " +
            "[LockoutEnabled], [AccessFailedCount]) VALUES (N'usuario-de-migracion', N'Persona', 1, 0, 0, 0, 0, 0);" +
            "INSERT INTO [Notificaciones] ([UsuarioDestinoId], [Tipo], [Mensaje], [Fecha], [Leida]) VALUES " +
            "(N'usuario-de-migracion', N'PRUEBA', N'Una de antes', '2026-12-01T09:00:00', 0), " +
            "(N'usuario-de-migracion', N'PRUEBA', N'Otra de antes', '2026-12-01T10:00:00', 1);");

        await MigrarAsync(MigracionDeDescarte);

        Assert.Equal(2, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [Notificaciones] WHERE [Descartada] = 0"));
        Assert.Equal(0, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [Notificaciones] WHERE [Descartada] = 1"));
        // El estado de lectura no se toca.
        Assert.Equal(1, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [Notificaciones] WHERE [Leida] = 1"));
    }

    [Fact]
    public async Task Volver_atras_restituye_el_texto_viejo_y_convierte_los_tipos_creados_despues_en_General_y_se_puede_avanzar_otra_vez()
    {
        await MigrarAsync();
        await EjecutarAsync(
            "INSERT INTO [TiposHabitacion] ([Nombre], [Activo]) VALUES (N'Aislamiento', 1);" +
            "INSERT INTO [Habitaciones] ([Codigo], [TipoHabitacionId], [Activa]) VALUES " +
            "(N'V-1', (SELECT [Id] FROM [TiposHabitacion] WHERE [Nombre] = N'Individual'), 1), " +
            "(N'V-2', (SELECT [Id] FROM [TiposHabitacion] WHERE [Nombre] = N'Cuidados intensivos'), 1), " +
            "(N'V-3', (SELECT [Id] FROM [TiposHabitacion] WHERE [Nombre] = N'Aislamiento'), 1);");

        await MigrarAsync(MigracionAnterior);

        var antiguas = await TextosAsync("SELECT CONCAT([Codigo], N'|', [Tipo]) AS [Value] FROM [Habitaciones] ORDER BY [Codigo]");
        Assert.Equal(new[] { "V-1|Individual", "V-2|CuidadosIntensivos", "V-3|General" }, antiguas.ToArray());
        Assert.Equal(1, await NumeroAsync("SELECT CASE WHEN OBJECT_ID(N'TiposHabitacion') IS NULL THEN 1 ELSE 0 END AS [Value]"));
        Assert.Equal(1, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM sys.check_constraints WHERE [name] = N'CK_Habitaciones_Tipo'"));
        Assert.Equal(1, await NumeroAsync("SELECT CASE WHEN COL_LENGTH(N'Notificaciones', N'Descartada') IS NULL THEN 1 ELSE 0 END AS [Value]"));

        // Y otra vez hacia adelante: los datos del camino de vuelta se conservan.
        await MigrarAsync();

        var nuevas = await TextosAsync(
            "SELECT CONCAT(h.[Codigo], N'|', t.[Nombre]) AS [Value] FROM [Habitaciones] AS h " +
            "INNER JOIN [TiposHabitacion] AS t ON t.[Id] = h.[TipoHabitacionId] ORDER BY h.[Codigo]");
        Assert.Equal(new[] { "V-1|Individual", "V-2|Cuidados intensivos", "V-3|General" }, nuevas.ToArray());
    }
}
