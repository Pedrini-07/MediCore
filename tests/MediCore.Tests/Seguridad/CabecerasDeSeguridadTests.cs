using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Seguridad;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// Endurecimiento previo a la demo (T-47): toda respuesta lleva las cabeceras de seguridad HTTP, también las
/// redirecciones, los archivos estáticos y las rutas que no existen. No necesitan base de datos.
/// </summary>
public class CabecerasDeSeguridadTests(MediCoreFactory fabrica) : IClassFixture<MediCoreFactory>
{
    private HttpClient CrearCliente() =>
        fabrica.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/Account/Login")]            // página pública (200)
    [InlineData("/Dashboard")]                // ruta protegida sin sesión (redirección al login)
    [InlineData("/css/site.css")]             // archivo estático
    [InlineData("/esta-ruta-no-existe")]      // 404
    public async Task Toda_respuesta_lleva_las_cabeceras_de_seguridad(string ruta)
    {
        var respuesta = await CrearCliente().GetAsync(ruta);

        foreach (var (nombre, esperado) in CabecerasDeSeguridad.Valores)
        {
            Assert.True(respuesta.Headers.TryGetValues(nombre, out var valores), $"Falta la cabecera {nombre} en {ruta}.");
            Assert.Equal(esperado, Assert.Single(valores));
        }
    }

    [Fact]
    public async Task Los_valores_son_los_esperados_y_no_se_pueden_cambiar_por_descuido()
    {
        var respuesta = await CrearCliente().GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("nosniff", Assert.Single(respuesta.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(respuesta.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("no-referrer", Assert.Single(respuesta.Headers.GetValues("Referrer-Policy")));
        Assert.Contains("camera=()", Assert.Single(respuesta.Headers.GetValues("Permissions-Policy")));
    }
}
