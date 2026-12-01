using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos de Farmacia (RF-22 a RF-26, RF-28, CU-09, RN-04, RN-05) como los haría una persona con el navegador: Farmacia da de alta
/// medicamentos y lotes y registra movimientos; el Administrador solo consulta. La aplicación usa la hora REAL, así que las fechas se calculan
/// a partir de hoy. La lista muestra TODOS los medicamentos de la base de datos de la clase: cada prueba busca solo los suyos (nombre único).
/// Los textos con acento salen codificados en el HTML (ó → &amp;#xF3;): se comparan después de pasarlos por el mismo codificador que usa Razor
/// (<see cref="HtmlEncoder"/>) o se buscan fragmentos sin acentos.
/// </summary>
public class FlujosDeInventarioTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(DateTime.Now);

    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    private static string Iso(DateOnly fecha) => fecha.ToString("yyyy-MM-dd");

    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    private static bool EsAccesoDenegado(HttpResponseMessage respuesta) =>
        respuesta.StatusCode == HttpStatusCode.Redirect
        && respuesta.Headers.Location!.OriginalString.Contains("/Account/AccessDenied");

    /// <summary>La ruta de la lista filtrada por el nombre de un medicamento: a donde se vuelve después de crearlo.</summary>
    private static string RutaDeLista(string nombre) => $"/Medicamentos?busqueda={Uri.EscapeDataString(nombre)}";

    /// <summary>La fila de la lista de medicamentos que corresponde a uno, por su nombre.</summary>
    private static string FilaDe(string html, string nombre)
    {
        var coincidencia = Regex.Match(
            html, $"<tr>\\s*<td class=\"fw-bold tarjeta-titulo\">{Regex.Escape(Codificado(nombre))}</td>.*?</tr>", RegexOptions.Singleline);

        Assert.True(coincidencia.Success, $"No se encontró la fila de {nombre} en la lista.");
        return coincidencia.Value;
    }

    private static Dictionary<string, string> CamposDeMovimiento(int loteId, string operacion, int unidades, string observacion = "") =>
        new()
        {
            ["LoteId"] = loteId.ToString(),
            ["Operacion"] = operacion,
            ["Unidades"] = unidades.ToString(),
            ["Observacion"] = observacion,
        };

    private async Task<int> UnidadesAsync(int loteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.MovimientosInventario.Where(m => m.LoteId == loteId).SumAsync(m => (int?)m.Cantidad) ?? 0;
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string usuarioId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == usuarioId && a.Accion == accion).ToListAsync();
    }

    private async Task<Medicamento> MedicamentoPorNombreAsync(string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Medicamentos.AsNoTracking().SingleAsync(m => m.Nombre == nombre);
    }

    private async Task<Medicamento> MedicamentoPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Medicamentos.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    // ---------- El recorrido completo de Farmacia ----------

    [Fact]
    public async Task Farmacia_da_de_alta_un_medicamento_le_registra_un_lote_y_surte_una_salida()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var nombre = InventarioDePrueba.NombreUnico();

        // 1. Alta del medicamento: aparece en la lista, todavía sin existencias.
        var formulario = await cliente.GetStringAsync("/Medicamentos/Crear");
        Assert.Contains("Crear medicamento", formulario);

        var alta = await FormulariosHttp.EnviarAsync(
            cliente, "/Medicamentos/Crear", "/Medicamentos/Crear", new Dictionary<string, string> { ["Nombre"] = nombre, ["StockMinimo"] = "5" });
        AssertRedireccion(alta, RutaDeLista(nombre));

        var lista = await cliente.GetStringAsync(RutaDeLista(nombre));
        Assert.Contains("Medicamento creado.", lista);
        var medicamento = await MedicamentoPorNombreAsync(nombre);
        Assert.Equal(5, medicamento.StockMinimo);
        var fila = FilaDe(lista, nombre);
        Assert.Contains("Sin existencias", fila);
        Assert.Contains($"href=\"/Medicamentos/Detalle/{medicamento.Id}\"", fila);

        // 2. Alta de un lote: nace con su entrada inicial y se ofrece como el que hay que surtir primero.
        var rutaLote = $"/Lotes/Crear?medicamentoId={medicamento.Id}";
        var pantallaLote = await cliente.GetStringAsync(rutaLote);
        Assert.Contains(Codificado(nombre), pantallaLote);
        Assert.Contains("Registrar lote", pantallaLote);

        var numero = InventarioDePrueba.NumeroUnico();
        var altaLote = await FormulariosHttp.EnviarAsync(cliente, rutaLote, "/Lotes/Crear", new Dictionary<string, string>
        {
            ["MedicamentoId"] = medicamento.Id.ToString(),
            ["NumeroLote"] = numero,
            ["FechaCaducidad"] = Iso(Hoy.AddDays(365)),
            ["Unidades"] = "20",
        });
        AssertRedireccion(altaLote, $"/Medicamentos/Detalle/{medicamento.Id}");

        var detalle = await cliente.GetStringAsync($"/Medicamentos/Detalle/{medicamento.Id}");
        Assert.Contains("Lote registrado con su entrada inicial.", detalle);
        Assert.Matches($"{Regex.Escape(numero)}\\s*<span class=\"badge text-bg-info ms-1\">Surtir primero</span>", detalle);
        Assert.Contains("Lote sugerido para surtir", detalle);

        Lote lote;
        await using (var contexto = db.CrearContexto())
        {
            lote = await contexto.Lotes.AsNoTracking().SingleAsync(l => l.MedicamentoId == medicamento.Id);
        }

        Assert.Equal(20, await UnidadesAsync(lote.Id));

        // 3. Una salida desde el formulario del lote (llega con la operación ya elegida).
        var rutaMovimiento = $"/Lotes/Movimiento/{lote.Id}?operacion=Salida";
        var pantallaMovimiento = await cliente.GetStringAsync(rutaMovimiento);
        Assert.Contains(numero, pantallaMovimiento);
        Assert.Matches("<option[^>]*selected[^>]*value=\"Salida\"|<option[^>]*value=\"Salida\"[^>]*selected", pantallaMovimiento);

        var salida = await FormulariosHttp.EnviarAsync(
            cliente, rutaMovimiento, "/Lotes/Movimiento", CamposDeMovimiento(lote.Id, "Salida", 8, "Surtido de prueba"));
        AssertRedireccion(salida, $"/Medicamentos/Detalle/{medicamento.Id}");

        var conSalida = await cliente.GetStringAsync($"/Medicamentos/Detalle/{medicamento.Id}");
        Assert.Contains("Salida registrada.", conSalida);
        Assert.Contains("Surtido de prueba", conSalida);
        Assert.Contains(">-8<", conSalida);
        Assert.Equal(12, await UnidadesAsync(lote.Id));

        // 4. Todo quedó auditado a nombre de quien lo hizo.
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.LoteRegistrado));
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.SalidaDeInventario));
    }

    [Fact]
    public async Task Una_salida_mayor_a_lo_disponible_muestra_el_error_y_no_registra_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 5);
        var ruta = $"/Lotes/Movimiento/{lote.Id}";

        var respuesta = await FormulariosHttp.EnviarAsync(cliente, ruta, "/Lotes/Movimiento", CamposDeMovimiento(lote.Id, "Salida", 6));

        // La pantalla se vuelve a mostrar con el error (no hay redirección), y el stock sigue igual.
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();
        Assert.Contains("solo tiene 5", html);
        Assert.Equal(5, await UnidadesAsync(lote.Id));
        Assert.Empty(await AuditoriasAsync(usuario.Id, AccionesAuditoria.SalidaDeInventario));
    }

    [Fact]
    public async Task Un_lote_vencido_avisa_que_solo_admite_ajustes_y_se_descarta_con_un_ajuste()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var vencido = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(-3), 5);
        var ruta = $"/Lotes/Movimiento/{vencido.Id}";

        // El formulario avisa antes de intentar nada.
        var pantalla = await cliente.GetStringAsync(ruta);
        Assert.Contains("ya no admite entradas ni salidas", pantalla);

        // Una salida se rechaza (RN-05).
        var salida = await FormulariosHttp.EnviarAsync(cliente, ruta, "/Lotes/Movimiento", CamposDeMovimiento(vencido.Id, "Salida", 1));
        Assert.Equal(HttpStatusCode.OK, salida.StatusCode);
        // Este fragmento solo está en el mensaje del servicio (la advertencia de la pantalla dice otra cosa), así que prueba que el rechazo se mostró.
        Assert.Contains("Para retirarlo del inventario registra un ajuste", await salida.Content.ReadAsStringAsync());
        Assert.Equal(5, await UnidadesAsync(vencido.Id));

        // Un ajuste sin motivo también se rechaza.
        var sinMotivo = await FormulariosHttp.EnviarAsync(cliente, ruta, "/Lotes/Movimiento", CamposDeMovimiento(vencido.Id, "AjusteDisminuye", 5));
        Assert.Equal(HttpStatusCode.OK, sinMotivo.StatusCode);
        Assert.Contains("Escribe el motivo del ajuste.", await sinMotivo.Content.ReadAsStringAsync());
        Assert.Equal(5, await UnidadesAsync(vencido.Id));

        // Un ajuste con motivo sí descarta el lote.
        var ajuste = await FormulariosHttp.EnviarAsync(
            cliente, ruta, "/Lotes/Movimiento", CamposDeMovimiento(vencido.Id, "AjusteDisminuye", 5, "Descarte por caducidad"));
        AssertRedireccion(ajuste, $"/Medicamentos/Detalle/{medicamento.Id}");
        Assert.Equal(0, await UnidadesAsync(vencido.Id));
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.AjusteDeInventario));
    }

    // ---------- Lo que muestra el detalle (RF-25, RF-28, RN-05) ----------

    [Fact]
    public async Task El_detalle_sugiere_solo_el_lote_vigente_que_caduca_primero_y_avisa_de_lo_vencido()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);
        var vencido = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(-5), 9);
        var proximo = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(20), 4);
        var lejano = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(300), 30);

        var detalle = await cliente.GetStringAsync($"/Medicamentos/Detalle/{medicamento.Id}");

        // Un solo "Surtir primero", junto al lote vigente que caduca antes; nunca junto al vencido.
        Assert.Equal(1, Regex.Count(detalle, "Surtir primero"));
        Assert.Matches($"{Regex.Escape(proximo.NumeroLote)}\\s*<span class=\"badge text-bg-info ms-1\">Surtir primero</span>", detalle);
        Assert.DoesNotMatch($"{Regex.Escape(vencido.NumeroLote)}\\s*<span class=\"badge text-bg-info", detalle);
        Assert.DoesNotMatch($"{Regex.Escape(lejano.NumeroLote)}\\s*<span class=\"badge text-bg-info", detalle);

        // Cada lote con su estado y el aviso de las unidades vencidas.
        Assert.Contains("badge text-bg-danger\">Vencido", detalle);
        Assert.Contains("badge text-bg-warning\">Por caducar", detalle);
        Assert.Contains("badge text-bg-success\">Vigente", detalle);
        Assert.Contains("Hay 9 unidades en lotes vencidos", detalle);
    }

    [Fact]
    public async Task La_lista_avisa_del_stock_bajo_los_lotes_por_caducar_y_las_unidades_vencidas()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(10), 4);   // por caducar
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(-1), 7);   // vencido

        var lista = await cliente.GetStringAsync(RutaDeLista(medicamento.Nombre));

        var fila = FilaDe(lista, medicamento.Nombre);
        Assert.Contains("Stock bajo", fila);          // 4 disponibles con mínimo 10
        Assert.Contains("1 lote por caducar", fila);
        Assert.Contains("7 vencidas", fila);
    }

    [Fact]
    public async Task El_nombre_del_medicamento_y_las_observaciones_se_escapan_en_pantalla()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var marca = InventarioDePrueba.MarcaUnica()[..8];
        var nombre = $"<i>{marca}</i>";
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, nombre);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 5);
        await InventarioDePrueba.AgregarMovimientoAsync(db, lote.Id, usuario.Id, TipoMovimiento.Ajuste, -1, $"<b>{marca}</b>");

        var lista = await cliente.GetStringAsync(RutaDeLista(marca));
        var detalle = await cliente.GetStringAsync($"/Medicamentos/Detalle/{medicamento.Id}");

        Assert.DoesNotContain(nombre, lista);
        Assert.Contains(Codificado(nombre), lista);
        Assert.DoesNotContain($"<b>{marca}</b>", detalle);
        Assert.Contains(Codificado($"<b>{marca}</b>"), detalle);
    }

    // ---------- Editar, dar de baja y reactivar (RF-22) ----------

    [Fact]
    public async Task Farmacia_edita_un_medicamento_y_el_nombre_repetido_se_rechaza()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var uno = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services, stockMinimo: 3);
        var otro = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var ruta = $"/Medicamentos/Editar/{uno.Id}";
        var nuevoNombre = InventarioDePrueba.NombreUnico();

        // El nombre de otro medicamento no se acepta.
        var repetido = await FormulariosHttp.EnviarAsync(
            cliente, ruta, "/Medicamentos/Editar",
            new Dictionary<string, string> { ["Id"] = uno.Id.ToString(), ["Nombre"] = otro.Nombre, ["StockMinimo"] = "3" });
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Contains("Ya existe un medicamento con ese nombre.", await repetido.Content.ReadAsStringAsync());

        // Uno nuevo sí, y se vuelve al detalle.
        var cambio = await FormulariosHttp.EnviarAsync(
            cliente, ruta, "/Medicamentos/Editar",
            new Dictionary<string, string> { ["Id"] = uno.Id.ToString(), ["Nombre"] = nuevoNombre, ["StockMinimo"] = "40" });
        AssertRedireccion(cambio, $"/Medicamentos/Detalle/{uno.Id}");

        var guardado = await MedicamentoPorIdAsync(uno.Id);
        Assert.Equal(nuevoNombre, guardado.Nombre);
        Assert.Equal(40, guardado.StockMinimo);
    }

    [Fact]
    public async Task Dar_de_baja_un_medicamento_con_unidades_explica_por_que_no_se_puede()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 7);

        var envio = await FormulariosHttp.EnviarAsync(
            cliente, RutaDeLista(medicamento.Nombre), $"/Medicamentos/CambiarEstado/{medicamento.Id}", new Dictionary<string, string> { ["activo"] = "false" });
        AssertRedireccion(envio, "/Medicamentos?incluirInactivos=true");

        var lista = await cliente.GetStringAsync("/Medicamentos?incluirInactivos=true");
        Assert.Contains("tiene 7 unidades en existencia", lista);
        Assert.True((await MedicamentoPorIdAsync(medicamento.Id)).Activo);
    }

    [Fact]
    public async Task Un_medicamento_sin_existencias_se_da_de_baja_se_oculta_y_se_puede_reactivar()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var rutaLista = RutaDeLista(medicamento.Nombre);

        // Baja: sale de la lista normal.
        var baja = await FormulariosHttp.EnviarAsync(
            cliente, rutaLista, $"/Medicamentos/CambiarEstado/{medicamento.Id}", new Dictionary<string, string> { ["activo"] = "false" });
        AssertRedireccion(baja, "/Medicamentos?incluirInactivos=true");
        Assert.Contains("Medicamento dado de baja.", await cliente.GetStringAsync("/Medicamentos?incluirInactivos=true"));
        Assert.Contains("No hay medicamentos que coincidan", await cliente.GetStringAsync(rutaLista));

        // Pero se encuentra pidiendo incluir los dados de baja, con su botón para activarlo.
        var conInactivos = await cliente.GetStringAsync(rutaLista + "&incluirInactivos=true");
        var fila = FilaDe(conInactivos, medicamento.Nombre);
        Assert.Contains("De baja", fila);
        Assert.Contains("Activar", fila);

        // Un medicamento de baja no recibe lotes: la pantalla lo explica y lleva de vuelta al detalle.
        var intento = await cliente.GetAsync($"/Lotes/Crear?medicamentoId={medicamento.Id}");
        AssertRedireccion(intento, $"/Medicamentos/Detalle/{medicamento.Id}");

        // Reactivar.
        var alta = await FormulariosHttp.EnviarAsync(
            cliente, rutaLista + "&incluirInactivos=true", $"/Medicamentos/CambiarEstado/{medicamento.Id}", new Dictionary<string, string> { ["activo"] = "true" });
        AssertRedireccion(alta, "/Medicamentos?incluirInactivos=true");
        Assert.True((await MedicamentoPorIdAsync(medicamento.Id)).Activo);
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.MedicamentoDesactivado));
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.MedicamentoActivado));
    }

    // ---------- Validación de formularios ----------

    [Fact]
    public async Task El_formulario_de_medicamento_pide_nombre_y_stock_minimo()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);

        var respuesta = await FormulariosHttp.EnviarAsync(
            cliente, "/Medicamentos/Crear", "/Medicamentos/Crear", new Dictionary<string, string> { ["Nombre"] = "", ["StockMinimo"] = "" });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();
        Assert.Contains("Ingresa el nombre del medicamento.", html);
        Assert.Contains(Codificado("Ingresa el stock mínimo (puede ser 0)."), html);
    }

    [Fact]
    public async Task Un_nombre_repetido_o_un_lote_vencido_se_rechazan_con_un_mensaje_claro()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var existente = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);

        var repetido = await FormulariosHttp.EnviarAsync(
            cliente, "/Medicamentos/Crear", "/Medicamentos/Crear",
            new Dictionary<string, string> { ["Nombre"] = existente.Nombre, ["StockMinimo"] = "1" });
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Contains("Ya existe un medicamento con ese nombre.", await repetido.Content.ReadAsStringAsync());

        var rutaLote = $"/Lotes/Crear?medicamentoId={existente.Id}";
        var vencido = await FormulariosHttp.EnviarAsync(cliente, rutaLote, "/Lotes/Crear", new Dictionary<string, string>
        {
            ["MedicamentoId"] = existente.Id.ToString(),
            ["NumeroLote"] = InventarioDePrueba.NumeroUnico(),
            ["FechaCaducidad"] = Iso(Hoy.AddDays(-1)),
            ["Unidades"] = "5",
        });
        Assert.Equal(HttpStatusCode.OK, vencido.StatusCode);
        Assert.Contains(Codificado("El lote ya está vencido"), await vencido.Content.ReadAsStringAsync());

        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Lotes.AnyAsync(l => l.MedicamentoId == existente.Id));
    }

    [Fact]
    public async Task El_formulario_de_lote_pide_todos_sus_datos()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var rutaLote = $"/Lotes/Crear?medicamentoId={medicamento.Id}";

        var respuesta = await FormulariosHttp.EnviarAsync(cliente, rutaLote, "/Lotes/Crear", new Dictionary<string, string>
        {
            ["MedicamentoId"] = medicamento.Id.ToString(),
            ["NumeroLote"] = "",
            ["FechaCaducidad"] = "",
            ["Unidades"] = "",
        });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();
        Assert.Contains(Codificado("Ingresa el número de lote."), html);
        Assert.Contains(Codificado("Ingresa la fecha de caducidad."), html);
        Assert.Contains("Ingresa las unidades que llegaron.", html);
    }

    [Fact]
    public async Task El_formulario_de_movimiento_pide_la_operacion_y_las_unidades()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 5);
        var ruta = $"/Lotes/Movimiento/{lote.Id}";

        var respuesta = await FormulariosHttp.EnviarAsync(
            cliente, ruta, "/Lotes/Movimiento",
            new Dictionary<string, string> { ["LoteId"] = lote.Id.ToString(), ["Operacion"] = "", ["Unidades"] = "", ["Observacion"] = "" });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();
        Assert.Contains(Codificado("Elige la operación."), html);
        Assert.Contains("Ingresa cu", html); // "Ingresa cuántas unidades." (con acento codificado)
        Assert.Equal(5, await UnidadesAsync(lote.Id));
    }

    // ---------- Quién ve y quién puede hacer qué ----------

    [Fact]
    public async Task El_Administrador_consulta_medicamentos_y_lotes_pero_no_ve_botones_para_modificar()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (farmacia, usuarioFarmacia) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuarioFarmacia.Id, Hoy.AddDays(100), 5);
        var rutaDetalle = $"/Medicamentos/Detalle/{medicamento.Id}";

        // El Administrador ve la lista y el detalle completos...
        var lista = await admin.GetStringAsync(RutaDeLista(medicamento.Nombre));
        var filaAdmin = FilaDe(lista, medicamento.Nombre);
        var detalleAdmin = await admin.GetStringAsync(rutaDetalle);
        Assert.Contains(lote.NumeroLote, detalleAdmin);
        Assert.Contains("Historial de movimientos", detalleAdmin);

        // ...pero sin ninguna acción que modifique.
        Assert.DoesNotContain("Nuevo medicamento", lista);
        Assert.DoesNotContain("Dar de baja", filaAdmin);
        Assert.DoesNotContain("Editar", filaAdmin);
        Assert.DoesNotContain("Nuevo lote", detalleAdmin);
        Assert.DoesNotContain("Registrar movimiento", detalleAdmin);
        Assert.DoesNotContain("Registrar salida", detalleAdmin);

        // Farmacia, en cambio, sí las ve.
        var detalleFarmacia = await farmacia.GetStringAsync(rutaDetalle);
        Assert.Contains("Nuevo lote", detalleFarmacia);
        Assert.Contains("Registrar movimiento", detalleFarmacia);
        Assert.Contains("Registrar salida", detalleFarmacia);
        Assert.Contains("Nuevo medicamento", await farmacia.GetStringAsync(RutaDeLista(medicamento.Nombre)));
    }

    [Theory]
    [InlineData(Roles.Administrador, true)]
    [InlineData(Roles.Farmacia, true)]
    [InlineData(Roles.Recepcion, false)]
    [InlineData(Roles.Medico, false)]
    [InlineData(Roles.Enfermeria, false)]
    [InlineData(Roles.Direccion, false)]
    public async Task El_menu_solo_muestra_Farmacia_a_quien_puede_usarla(string rol, bool veFarmacia)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var inicio = await cliente.GetStringAsync("/");

        Assert.Equal(veFarmacia, inicio.Contains("href=\"/Medicamentos\""));
    }

    // ---------- Lo que no existe y lo que no es de un formulario legítimo ----------

    [Fact]
    public async Task Un_medicamento_o_lote_que_no_existe_responde_no_encontrado()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);

        foreach (var ruta in new[] { "/Medicamentos/Detalle/999999", "/Medicamentos/Editar/999999", "/Lotes/Crear?medicamentoId=999999", "/Lotes/Movimiento/999999" })
        {
            var respuesta = await cliente.GetAsync(ruta);

            Assert.True(respuesta.StatusCode == HttpStatusCode.NotFound, $"{ruta} debería responder 404 y respondió {(int)respuesta.StatusCode}.");
        }
    }

    [Fact]
    public async Task Un_movimiento_enviado_sin_el_token_antifalsificacion_se_rechaza()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 5);

        var respuesta = await cliente.PostAsync(
            "/Lotes/Movimiento", new FormUrlEncodedContent(CamposDeMovimiento(lote.Id, "Salida", 1)));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(5, await UnidadesAsync(lote.Id));
    }

    [Fact]
    public async Task Una_operacion_inventada_en_la_direccion_no_se_preselecciona()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var medicamento = await InventarioDePrueba.CrearMedicamentoAsync(fabrica.Services);
        var lote = await InventarioDePrueba.CrearLoteAsync(fabrica.Services, medicamento.Id, usuario.Id, Hoy.AddDays(100), 5);

        var respuesta = await cliente.GetAsync($"/Lotes/Movimiento/{lote.Id}?operacion=99");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.DoesNotMatch("<option[^>]*selected", await respuesta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Las_rutas_de_farmacia_rechazan_a_Recepcion_con_acceso_denegado()
    {
        // Comprobación de punta a punta con un rol sin permiso, además de la tabla de AccesoPorRolTests.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);

        Assert.True(EsAccesoDenegado(await cliente.GetAsync("/Medicamentos")));
        Assert.True(EsAccesoDenegado(await cliente.GetAsync("/Medicamentos/Detalle/1")));
    }
}
