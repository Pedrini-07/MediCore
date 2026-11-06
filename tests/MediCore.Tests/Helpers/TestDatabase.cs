using MediCore.Web.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Helpers;

/// <summary>
/// Base de datos SQL Server temporal para las pruebas. Se crea aplicando las migraciones reales y se borra al terminar.
/// Se usa SQL Server de verdad (y no el proveedor "InMemory" de EF) porque InMemory no respeta índices únicos,
/// restricciones ni transacciones, y las reglas de negocio dependen justamente de eso.
///
/// Uso en una clase de pruebas:  public class MisPruebas(TestDatabase db) : IClassFixture&lt;TestDatabase&gt;
/// Cada clase de pruebas obtiene su propia base de datos, así que las clases pueden correr en paralelo sin estorbarse.
///
/// Si tu SQL Server no es "localhost", define la variable de entorno MEDICORE_TEST_SERVER (por ejemplo "localhost\SQLEXPRESS").
/// </summary>
public sealed class TestDatabase : IAsyncLifetime
{
    public string ConnectionString { get; } = new SqlConnectionStringBuilder
    {
        DataSource = ObtenerServidor(),
        InitialCatalog = $"MediCore_Test_{Guid.NewGuid():N}",
        IntegratedSecurity = true,
        TrustServerCertificate = true,
    }.ConnectionString;

    /// <summary>Crea un contexto nuevo. Cada prueba debe usar los suyos y desecharlos (using).</summary>
    public AppDbContext CrearContexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    /// <summary>Crea la aplicación en memoria apuntando a esta base de datos temporal. Debe desecharse (await using).</summary>
    public MediCoreFactory CrearFabrica() => new() { CadenaConexion = ConnectionString };

    public async Task InitializeAsync()
    {
        await using var contexto = CrearContexto();
        await contexto.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var contexto = CrearContexto();
        await contexto.Database.EnsureDeletedAsync();
    }

    private static string ObtenerServidor()
    {
        var valor = Environment.GetEnvironmentVariable("MEDICORE_TEST_SERVER");
        return string.IsNullOrWhiteSpace(valor) ? "localhost" : valor;
    }
}
