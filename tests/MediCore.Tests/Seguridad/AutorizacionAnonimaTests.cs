using System.Net;
using MediCore.Tests.Helpers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// RN-07 / RNF-02: sin haber iniciado sesión no se puede entrar a nada, salvo a la pantalla de login.
/// Estas pruebas no necesitan base de datos: el rechazo ocurre antes de llegar a ella.
/// </summary>
public class AutorizacionAnonimaTests(MediCoreFactory fabrica) : IClassFixture<MediCoreFactory>
{
    // AllowAutoRedirect = false: queremos ver la redirección en sí, no seguirla.
    private HttpClient CrearCliente() =>
        fabrica.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/")]
    [InlineData("/Home/Index")]
    [InlineData("/Usuarios")]
    [InlineData("/Especialidades")]
    [InlineData("/Medicos")]
    [InlineData("/Medicos/Horarios/1")]
    [InlineData("/Pacientes")]
    [InlineData("/Citas")]
    [InlineData("/Citas/Programar?medicoId=1&inicio=2030-01-07T09:00")]
    [InlineData("/Citas/Cancelar/1")]
    [InlineData("/Citas/Reprogramar/1")]
    [InlineData("/Consultas")]
    [InlineData("/Consultas/Registrar/1")]
    [InlineData("/Consultas/Ver/1")]
    [InlineData("/Consultas/EditarDiagnostico/1")]
    [InlineData("/Notificaciones")]
    [InlineData("/Hospitalizacion")]
    [InlineData("/Hospitalizacion/Ingresar?camaId=1")]
    [InlineData("/Hospitalizacion/Egresar/1")]
    [InlineData("/Habitaciones")]
    [InlineData("/Habitaciones/Crear")]
    [InlineData("/Habitaciones/Editar/1")]
    [InlineData("/Habitaciones/EditarCama/1")]
    [InlineData("/TiposHabitacion")]
    [InlineData("/TiposHabitacion/Crear")]
    [InlineData("/TiposHabitacion/Editar/1")]
    [InlineData("/Roles")]
    [InlineData("/Roles/Editar/uno")]
    [InlineData("/Medicamentos")]
    [InlineData("/Medicamentos/Crear")]
    [InlineData("/Medicamentos/Editar/1")]
    [InlineData("/Medicamentos/Detalle/1")]
    [InlineData("/Lotes/Crear?medicamentoId=1")]
    [InlineData("/Lotes/Movimiento/1")]
    [InlineData("/Alertas")]
    [InlineData("/Dashboard")]
    [InlineData("/Dashboard?desde=&hasta=")]
    public async Task Las_rutas_protegidas_redirigen_al_login_si_no_hay_sesion(string ruta)
    {
        var respuesta = await CrearCliente().GetAsync(ruta);

        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Contains("/Account/Login", respuesta.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task La_pantalla_de_login_es_publica()
    {
        var respuesta = await CrearCliente().GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }

    [Fact]
    public async Task Cerrar_sesion_sin_estar_autenticado_tambien_redirige_al_login()
    {
        // POST sin sesión: la política global lo rechaza antes de revisar el token antifalsificación.
        var respuesta = await CrearCliente().PostAsync("/Account/Logout", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Contains("/Account/Login", respuesta.Headers.Location!.OriginalString);
    }
}
