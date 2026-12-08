using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// T-50 (RF-27, RF-29): los avisos de inventario salen EN EL MOMENTO en que cambia el stock, sin esperar al proceso que revisa cada 30 minutos.
/// Antes había que reiniciar la aplicación para verlos. En el entorno "Testing" ese proceso en segundo plano no se inicia, así que si el aviso
/// aparece en la bandeja justo después de la operación es porque lo creó la propia petición. Cada prueba prepara su medicamento directo en la base
/// de datos (eso no avisa a nadie) y hace la operación por HTTP, como lo haría Farmacia en el navegador.
/// </summary>
public class FlujosDeAvisosInmediatosTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(DateTime.Now);

    private static string Iso(DateOnly fecha) => fecha.ToString("yyyy-MM-dd");

    /// <summary>Quién hace la operación (Farmacia), quién más debe enterarse (el Administrador) y el medicamento con su único lote.</summary>
    private sealed record Escenario(
        HttpClient Cliente, ApplicationUser Farmacia, ApplicationUser Administrador, Medicamento Medicamento, Lote Lote);

    private static async Task<Escenario> PrepararAsync(MediCoreFactory fabrica, int stockMinimo, int unidades)
    {
        var (cliente, farmacia) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var administrador = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: stockMinimo);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, farmacia.Id, Hoy.AddDays(365), unidades);

        return new Escenario(cliente, farmacia, administrador, medicamento, lote);
    }

    /// <summary>Registra una salida desde el formulario del lote y comprueba que se guardó (redirección al detalle del medicamento).</summary>
    private static async Task SurtirAsync(Escenario e, int unidades)
    {
        var respuesta = await FormulariosHttp.EnviarAsync(
            e.Cliente, $"/Lotes/Movimiento/{e.Lote.Id}?operacion=Salida", "/Lotes/Movimiento", new Dictionary<string, string>
            {
                ["LoteId"] = e.Lote.Id.ToString(),
                ["Operacion"] = "Salida",
                ["Unidades"] = unidades.ToString(),
                ["Observacion"] = "Surtido de prueba",
            });

        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal($"/Medicamentos/Detalle/{e.Medicamento.Id}", respuesta.Headers.Location!.OriginalString);
    }

    /// <summary>Los avisos de una persona cuyo texto menciona <paramref name="texto"/> (el nombre único del medicamento o el número del lote), del más viejo al más nuevo.</summary>
    private async Task<List<Notificacion>> AvisosAsync(ApplicationUser persona, string texto)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Notificaciones
            .AsNoTracking()
            .Where(n => n.UsuarioDestinoId == persona.Id && n.Mensaje.Contains(texto))
            .OrderBy(n => n.Id)
            .ToListAsync();
    }

    [Fact]
    public async Task Una_salida_que_deja_el_stock_en_el_minimo_avisa_al_instante_a_Farmacia_y_al_Administrador()
    {
        await using var fabrica = db.CrearFabrica();
        var e = await PrepararAsync(fabrica, stockMinimo: 5, unidades: 8);
        var nombre = e.Medicamento.Nombre;

        // Punto de partida: preparar los datos escribe directo en la base y no avisa a nadie.
        Assert.Empty(await AvisosAsync(e.Farmacia, nombre));
        Assert.Empty(await AvisosAsync(e.Administrador, nombre));

        await SurtirAsync(e, 3); // quedan 5 = el mínimo

        foreach (var persona in new[] { e.Farmacia, e.Administrador })
        {
            var aviso = Assert.Single(await AvisosAsync(persona, nombre));
            Assert.Equal(TiposNotificacion.StockMinimo, aviso.Tipo);
            Assert.False(aviso.Leida);
            Assert.Contains("Stock bajo", aviso.Mensaje);
            Assert.Contains("5 unidades disponibles", aviso.Mensaje);
            Assert.Equal("Medicamento", aviso.EntidadTipo);
            Assert.Equal(e.Medicamento.Id.ToString(), aviso.EntidadId);
        }

        // Y se ve en la bandeja de quien surtió, sin reiniciar nada.
        var bandeja = await e.Cliente.GetStringAsync("/Notificaciones");
        Assert.Contains(nombre, bandeja);
    }

    [Fact]
    public async Task Sin_motivo_no_hay_aviso_ni_al_surtir_ni_al_registrar_un_lote_lejano()
    {
        await using var fabrica = db.CrearFabrica();
        var e = await PrepararAsync(fabrica, stockMinimo: 5, unidades: 20);

        await SurtirAsync(e, 3); // quedan 17, muy por encima del mínimo

        var numero = InventarioDePrueba.NumeroUnico();
        var alta = await FormulariosHttp.EnviarAsync(
            e.Cliente, $"/Lotes/Crear?medicamentoId={e.Medicamento.Id}", "/Lotes/Crear", new Dictionary<string, string>
            {
                ["MedicamentoId"] = e.Medicamento.Id.ToString(),
                ["NumeroLote"] = numero,
                ["FechaCaducidad"] = Iso(Hoy.AddDays(200)),
                ["Unidades"] = "10",
            });
        Assert.Equal(HttpStatusCode.Redirect, alta.StatusCode);

        foreach (var persona in new[] { e.Farmacia, e.Administrador })
        {
            Assert.Empty(await AvisosAsync(persona, e.Medicamento.Nombre));
            Assert.Empty(await AvisosAsync(persona, numero));
        }
    }

    [Fact]
    public async Task Registrar_un_lote_que_caduca_pronto_avisa_al_instante()
    {
        await using var fabrica = db.CrearFabrica();
        var e = await PrepararAsync(fabrica, stockMinimo: 5, unidades: 50);
        var numero = InventarioDePrueba.NumeroUnico();

        var alta = await FormulariosHttp.EnviarAsync(
            e.Cliente, $"/Lotes/Crear?medicamentoId={e.Medicamento.Id}", "/Lotes/Crear", new Dictionary<string, string>
            {
                ["MedicamentoId"] = e.Medicamento.Id.ToString(),
                ["NumeroLote"] = numero,
                ["FechaCaducidad"] = Iso(Hoy.AddDays(10)),
                ["Unidades"] = "5",
            });
        Assert.Equal(HttpStatusCode.Redirect, alta.StatusCode);

        foreach (var persona in new[] { e.Farmacia, e.Administrador })
        {
            var aviso = Assert.Single(await AvisosAsync(persona, numero));
            Assert.Equal(TiposNotificacion.CaducidadProxima, aviso.Tipo);
            Assert.Contains("en 10 días", aviso.Mensaje);
            Assert.Equal("Lote", aviso.EntidadTipo);

            // El stock total sigue muy por encima del mínimo: de esa situación no hay aviso.
            Assert.DoesNotContain(await AvisosAsync(persona, e.Medicamento.Nombre), a => a.Tipo == TiposNotificacion.StockMinimo);
        }
    }

    [Fact]
    public async Task Subir_el_stock_minimo_por_encima_de_lo_disponible_avisa_al_instante()
    {
        await using var fabrica = db.CrearFabrica();
        var e = await PrepararAsync(fabrica, stockMinimo: 5, unidades: 8);

        var cambio = await FormulariosHttp.EnviarAsync(
            e.Cliente, $"/Medicamentos/Editar/{e.Medicamento.Id}", "/Medicamentos/Editar", new Dictionary<string, string>
            {
                ["Id"] = e.Medicamento.Id.ToString(),
                ["Nombre"] = e.Medicamento.Nombre,
                ["StockMinimo"] = "10",
            });
        Assert.Equal(HttpStatusCode.Redirect, cambio.StatusCode);

        foreach (var persona in new[] { e.Farmacia, e.Administrador })
        {
            var aviso = Assert.Single(await AvisosAsync(persona, e.Medicamento.Nombre));
            Assert.Equal(TiposNotificacion.StockMinimo, aviso.Tipo);
            Assert.Contains("8 unidades disponibles (mínimo 10)", aviso.Mensaje);
        }
    }

    [Fact]
    public async Task El_mismo_dia_no_se_repite_el_aviso_pero_pasar_a_cero_si_avisa()
    {
        await using var fabrica = db.CrearFabrica();
        var e = await PrepararAsync(fabrica, stockMinimo: 5, unidades: 8);
        var nombre = e.Medicamento.Nombre;

        await SurtirAsync(e, 3); // 5: stock bajo
        Assert.Single(await AvisosAsync(e.Farmacia, nombre));

        await SurtirAsync(e, 1); // 4: sigue en "stock bajo", es la misma situación del mismo día
        Assert.Single(await AvisosAsync(e.Farmacia, nombre));

        await SurtirAsync(e, 4); // 0: es otra situación (sin existencias) y sí se avisa
        var avisos = await AvisosAsync(e.Farmacia, nombre);
        Assert.Equal(2, avisos.Count);
        Assert.Contains("Stock bajo", avisos[0].Mensaje);
        Assert.Contains("Sin existencias", avisos[1].Mensaje);

        // Lo mismo le llega al Administrador, una vez por situación.
        Assert.Equal(2, (await AvisosAsync(e.Administrador, nombre)).Count);
    }

    [Fact]
    public async Task Crear_un_medicamento_nuevo_no_avisa_porque_todavia_no_tiene_lotes()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, farmacia) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var nombre = InventarioDePrueba.NombreUnico();

        var alta = await FormulariosHttp.EnviarAsync(
            cliente, "/Medicamentos/Crear", "/Medicamentos/Crear", new Dictionary<string, string> { ["Nombre"] = nombre, ["StockMinimo"] = "5" });
        Assert.Equal(HttpStatusCode.Redirect, alta.StatusCode);

        // Decisión de T-50: un medicamento recién creado nace sin lotes y lo normal es registrarle el primero enseguida. Avisar «sin existencias» en
        // ese instante sería ruido; si nadie le registra lotes, la revisión periódica sí lo avisa.
        Assert.Empty(await AvisosAsync(farmacia, nombre));
    }
}
