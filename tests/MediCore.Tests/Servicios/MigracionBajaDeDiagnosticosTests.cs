using MediCore.Tests.Helpers;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-51: la migración que agrega la baja lógica de diagnósticos (columna <c>Activo</c>) debe conservar los diagnósticos que ya existen:
/// todos quedan activos, nada se pierde, y deshacerla y volver a aplicarla también funciona. Como en la prueba de T-49, usa su propia base
/// de datos sin migrar, porque necesita detenerse a mitad del camino.
/// </summary>
public sealed class MigracionBajaDeDiagnosticosTests : IAsyncLifetime
{
    private const string MigracionAnterior = "20261205201000_AgregaDescarteDeNotificaciones";

    private readonly TestDatabase _db = new();

    public Task InitializeAsync() => Task.CompletedTask; // a propósito sin migrar: cada prueba avanza hasta donde necesita

    public Task DisposeAsync() => _db.DisposeAsync();

    private async Task MigrarAsync(string? destino = null)
    {
        await using var contexto = _db.CrearContexto();
        await contexto.GetService<IMigrator>().MigrateAsync(destino);
    }

    private async Task<int> NumeroAsync(string sql)
    {
        await using var contexto = _db.CrearContexto();
        return (await contexto.Database.SqlQueryRaw<int>(sql).ToListAsync()).Single();
    }

    /// <summary>Con la base ya migrada, crea una consulta con tres diagnósticos (uno de ellos retirado). Devuelve el id de la consulta.</summary>
    private async Task<int> CrearConsultaConTresDiagnosticosAsync()
    {
        var actorId = await CitasDePrueba.CrearActorAsync(_db);
        var paciente = await PacientesDePrueba.CrearAsync(_db, PacientesDePrueba.MarcaUnica());
        var (_, medicoId) = await MedicosDePrueba.CrearDirectoAsync(_db);
        var cita = await CitasDePrueba.CrearAsync(_db, actorId, paciente.Id, medicoId, new DateTime(2026, 11, 9, 9, 0, 0), EstadoCita.Atendida);

        await using var contexto = _db.CrearContexto();
        var consulta = new Consulta
        {
            CitaId = cita.Id,
            Notas = "Notas de la migración",
            FechaRegistro = new DateTime(2026, 11, 9, 10, 0, 0),
            Diagnosticos =
            [
                new Diagnostico { Descripcion = "Dx 1" },
                new Diagnostico { Descripcion = "Dx 2" },
                new Diagnostico { Descripcion = "Dx 3 retirado", Activo = false },
            ],
        };
        contexto.Consultas.Add(consulta);
        await contexto.SaveChangesAsync();
        return consulta.Id;
    }

    [Fact]
    public async Task Antes_de_la_migracion_no_existe_la_columna_y_despues_es_obligatoria()
    {
        await MigrarAsync(MigracionAnterior);
        Assert.Equal(1, await NumeroAsync("SELECT CASE WHEN COL_LENGTH(N'Diagnosticos', N'Activo') IS NULL THEN 1 ELSE 0 END AS [Value]"));

        await MigrarAsync();

        Assert.Equal(1, await NumeroAsync("SELECT CASE WHEN COL_LENGTH(N'Diagnosticos', N'Activo') IS NOT NULL THEN 1 ELSE 0 END AS [Value]"));
        Assert.Equal(0, await NumeroAsync(
            "SELECT CAST(c.[is_nullable] AS int) AS [Value] FROM sys.columns AS c " +
            "WHERE c.[object_id] = OBJECT_ID(N'Diagnosticos') AND c.[name] = N'Activo'"));
    }

    [Fact]
    public async Task Los_diagnosticos_que_ya_existian_quedan_activos_al_aplicar_la_migracion()
    {
        // Se arma la base como estaba antes (con diagnósticos), ya con las migraciones nuevas, y se deshace la de T-51 para tener datos "viejos".
        await MigrarAsync();
        var consultaId = await CrearConsultaConTresDiagnosticosAsync();
        await MigrarAsync(MigracionAnterior); // quita la columna Activo; las filas siguen ahí
        Assert.Equal(3, await NumeroAsync($"SELECT COUNT(*) AS [Value] FROM [Diagnosticos] WHERE [ConsultaId] = {consultaId}"));

        await MigrarAsync(); // vuelve a agregarla

        // Los tres existen y los tres quedan activos (lo que ya estaba guardado nunca fue "retirado").
        Assert.Equal(3, await NumeroAsync($"SELECT COUNT(*) AS [Value] FROM [Diagnosticos] WHERE [ConsultaId] = {consultaId}"));
        Assert.Equal(3, await NumeroAsync($"SELECT COUNT(*) AS [Value] FROM [Diagnosticos] WHERE [ConsultaId] = {consultaId} AND [Activo] = 1"));

        // Y el texto no se tocó.
        await using var contexto = _db.CrearContexto();
        var textos = await contexto.Diagnosticos.AsNoTracking().Where(d => d.ConsultaId == consultaId).OrderBy(d => d.Id).Select(d => d.Descripcion).ToListAsync();
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3 retirado" }, textos.ToArray());
    }

    [Fact]
    public async Task Los_diagnosticos_nuevos_conservan_su_marca_de_retirado()
    {
        await MigrarAsync();

        var consultaId = await CrearConsultaConTresDiagnosticosAsync();

        Assert.Equal(2, await NumeroAsync($"SELECT COUNT(*) AS [Value] FROM [Diagnosticos] WHERE [ConsultaId] = {consultaId} AND [Activo] = 1"));
        Assert.Equal(1, await NumeroAsync($"SELECT COUNT(*) AS [Value] FROM [Diagnosticos] WHERE [ConsultaId] = {consultaId} AND [Activo] = 0"));
    }

    [Fact]
    public async Task Una_base_vacia_tambien_migra_hasta_el_final_sin_cambios_pendientes()
    {
        await MigrarAsync();

        // Si el modelo del código y la instantánea de las migraciones difieren, EF se negaría a arrancar la aplicación.
        await using var contexto = _db.CrearContexto();
        Assert.False(contexto.Database.HasPendingModelChanges());
        Assert.Equal(0, await NumeroAsync("SELECT COUNT(*) AS [Value] FROM [Diagnosticos]"));
    }
}
