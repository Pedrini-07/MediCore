using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace MediCore.Tests.Helpers;

/// <summary>
/// Arranca la aplicación completa en memoria (sin abrir un puerto real) para probarla como lo haría un navegador.
/// Usa el entorno "Testing": la aplicación no migra ni siembra nada por su cuenta al arrancar.
///
/// xUnit exige que una clase usada como fixture tenga un único constructor público, por eso la cadena de conexión
/// se asigna con una propiedad. Lo normal es crearla con <see cref="TestDatabase.CrearFabrica"/>.
/// </summary>
public class MediCoreFactory : WebApplicationFactory<Program>
{
    /// <summary>
    /// Base de datos que usará la aplicación. Si es nula se usa la de appsettings.json, que estas pruebas
    /// nunca abren (sirve para lo que no necesita base de datos, como comprobar que un anónimo es rechazado).
    /// </summary>
    public string? CadenaConexion { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        if (CadenaConexion is not null)
        {
            builder.ConfigureAppConfiguration((_, configuracion) =>
                configuracion.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = CadenaConexion,
                }));
        }
    }
}
