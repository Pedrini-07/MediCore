using System.Net;
using System.Text.Encodings.Web;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Services.Alertas;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Administracion;

/// <summary>
/// CU-10, RF-27, RF-29: la pantalla de alertas y los avisos en la bandeja como los vería una persona con el navegador. La aplicación usa la hora
/// REAL, así que las fechas se calculan a partir de hoy. Las pantallas muestran TODAS las alertas de la base de datos de la clase: cada prueba
/// busca solo lo suyo (nombre único). Los textos con acento salen codificados en el HTML: se buscan fragmentos sin acentos o se pasan por el mismo
/// codificador que usa Razor.
/// </summary>
public class FlujosDeAlertasTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(DateTime.Now);

    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    [Fact]
    public async Task Farmacia_ve_el_stock_bajo_y_los_lotes_por_caducar_pero_no_lo_que_esta_en_orden()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);

        var bajo = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, bajo.Id, usuario.Id, Hoy.AddDays(200), 4);

        var porCaducar = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 0);
        var numeroDeLote = InventarioDePrueba.NumeroUnico();
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, porCaducar.Id, usuario.Id, Hoy.AddDays(5), 50, numeroDeLote);

        var enOrden = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, enOrden.Id, usuario.Id, Hoy.AddDays(200), 100);

        var respuesta = await cliente.GetAsync("/Alertas");
        var html = await respuesta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("Alertas de inventario", html);
        Assert.Contains("Stock bajo", html);
        Assert.Contains("Lotes por caducar", html);
        Assert.Contains(Codificado(bajo.Nombre), html);
        Assert.Contains(Codificado(porCaducar.Nombre), html);
        Assert.Contains(numeroDeLote, html);
        Assert.DoesNotContain(Codificado(enOrden.Nombre), html);
    }

    [Fact]
    public async Task El_Administrador_tambien_ve_las_alertas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var sinExistencias = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);

        var respuesta = await cliente.GetAsync("/Alertas");
        var html = await respuesta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains(Codificado(sinExistencias.Nombre), html);
        Assert.Contains("Sin existencias", html);
    }

    [Fact]
    public async Task El_menu_de_Farmacia_y_Administrador_enlaza_a_las_alertas_y_el_de_los_demas_no()
    {
        await using var fabrica = db.CrearFabrica();

        foreach (var (rol, debeVerlo) in new[] { (Roles.Farmacia, true), (Roles.Administrador, true), (Roles.Recepcion, false), (Roles.Direccion, false) })
        {
            var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
            var html = await (await cliente.GetAsync("/")).Content.ReadAsStringAsync();

            Assert.True(
                html.Contains("href=\"/Alertas\"") == debeVerlo,
                $"El menú de {rol} {(debeVerlo ? "debería" : "no debería")} tener el enlace a /Alertas.");
        }
    }

    [Fact]
    public async Task Los_avisos_generados_llegan_a_la_bandeja_de_Farmacia_y_no_a_la_de_otros_roles()
    {
        await using var fabrica = db.CrearFabrica();

        // Los usuarios deben existir ANTES de generar los avisos: se reparten solo entre quienes ya son Farmacia o Administrador.
        var (farmacia, usuarioDeFarmacia) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuarioDeFarmacia.Id, Hoy.AddDays(200), 3);

        using (var alcance = fabrica.Services.CreateScope())
        {
            var resumen = await alcance.ServiceProvider.GetRequiredService<IAlertaInventarioService>().GenerarAvisosAsync();
            Assert.True(resumen.Creados > 0);
        }

        var bandejaDeFarmacia = await (await farmacia.GetAsync("/Notificaciones")).Content.ReadAsStringAsync();
        var bandejaDeRecepcion = await (await recepcion.GetAsync("/Notificaciones")).Content.ReadAsStringAsync();

        Assert.Contains(Codificado(medicamento.Nombre), bandejaDeFarmacia);
        Assert.Contains("Stock bajo", bandejaDeFarmacia);
        Assert.DoesNotContain(Codificado(medicamento.Nombre), bandejaDeRecepcion);
    }
}

/// <summary>Esta clase tiene UNA sola prueba a propósito: necesita una base de datos sin ninguna alerta, y las de una clase comparten la base.</summary>
public class PantallaDeAlertasVaciaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Sin_alertas_la_pantalla_lo_dice_con_claridad()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);

        var tranquilo = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 5);
        await InventarioDePrueba.CrearLoteAsync(
            fabrica.Services, tranquilo.Id, usuario.Id, DateOnly.FromDateTime(DateTime.Now).AddDays(400), 100);

        var respuesta = await cliente.GetAsync("/Alertas");
        var html = await respuesta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("No hay alertas", html);
        Assert.DoesNotContain("Lotes por caducar", html);
    }
}
