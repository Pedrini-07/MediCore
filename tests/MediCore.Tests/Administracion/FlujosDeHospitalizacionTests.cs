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
/// Recorridos completos de Hospitalización y Habitaciones (RF-17 a RF-21, CU-07, CU-08, RN-03) como los haría una persona con el
/// navegador: la Enfermería ingresa y da de alta a pacientes desde el tablero de camas, y el Administrador crea habitaciones y camas.
/// La aplicación usa la hora REAL. El tablero muestra TODAS las camas de la base de datos de la clase, así que cada prueba busca solo
/// la fila de su cama (con un código único). Los textos con acento salen codificados en el HTML (ó → &amp;#xF3;): se comparan después
/// de pasarlos por el mismo codificador que usa Razor (<see cref="HtmlEncoder"/>) o se buscan fragmentos sin acentos.
/// </summary>
public class FlujosDeHospitalizacionTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    private static bool EsAccesoDenegado(HttpResponseMessage respuesta) =>
        respuesta.StatusCode == HttpStatusCode.Redirect
        && respuesta.Headers.Location!.OriginalString.Contains("/Account/AccessDenied");

    /// <summary>La fila de la tabla del tablero (o de la pantalla de una habitación) que corresponde a una cama, por su nombre ("H1a2b3c4d-A").</summary>
    private static string FilaDe(string html, string nombreDeCama)
    {
        var coincidencia = Regex.Match(
            html, $"<tr>\\s*<td class=\"fw-bold\">{Regex.Escape(Codificado(nombreDeCama))}</td>.*?</tr>", RegexOptions.Singleline);

        Assert.True(coincidencia.Success, $"No se encontró la fila de la cama {nombreDeCama} en la pantalla.");
        return coincidencia.Value;
    }

    private static string RutaIngresar(int camaId) => $"/Hospitalizacion/Ingresar?camaId={camaId}";

    private static Dictionary<string, string> CamposDeIngreso(int camaId, int pacienteId) =>
        new() { ["camaId"] = camaId.ToString(), ["pacienteId"] = pacienteId.ToString() };

    private static string NombreDe(Paciente paciente) => $"{paciente.Nombre} {paciente.Apellidos}";

    private static Dictionary<string, string> Activa(bool activa) => new() { ["activa"] = activa ? "true" : "false" };

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string usuarioId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == usuarioId && a.Accion == accion).ToListAsync();
    }

    private async Task<List<Hospitalizacion>> HospitalizacionesDeCamaAsync(int camaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Hospitalizaciones.AsNoTracking().Where(h => h.CamaId == camaId).OrderBy(h => h.Id).ToListAsync();
    }

    // ---------- Ingresar y egresar desde el tablero ----------

    [Theory]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Administrador)]
    public async Task Se_ingresa_a_un_paciente_desde_el_tablero_y_despues_se_registra_su_egreso(string rol)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, camas: ["A", "B"]);
        var cama = habitacion.Camas[0];
        var apellidos = $"Ciclo {PacientesDePrueba.MarcaUnica()}";
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, apellidos);

        // 1. En el tablero la cama está libre y ofrece "Ingresar paciente".
        var tablero = await cliente.GetStringAsync("/Hospitalizacion");
        var filaLibre = FilaDe(tablero, cama.Nombre);
        Assert.Contains(">Libre</span>", filaLibre);
        Assert.Contains($"href=\"{RutaIngresar(cama.Id)}\"", filaLibre);

        // 2. La pantalla de ingreso muestra la cama y ofrece al paciente (buscándolo).
        var rutaIngreso = $"{RutaIngresar(cama.Id)}&busqueda={Uri.EscapeDataString(apellidos)}";
        var pantalla = await cliente.GetStringAsync(rutaIngreso);
        Assert.Contains(Codificado(cama.Nombre), pantalla);
        Assert.Contains($"<td>{apellidos}, Ana</td>", pantalla);

        var antes = DateTime.Now.AddSeconds(-2);
        var ingreso = await FormulariosHttp.EnviarAsync(cliente, rutaIngreso, "/Hospitalizacion/Ingresar", CamposDeIngreso(cama.Id, paciente.Id));
        AssertRedireccion(ingreso, "/Hospitalizacion");

        // 3. El tablero avisa, y la cama está ocupada por ese paciente con la opción de registrar su egreso.
        var conIngreso = await cliente.GetStringAsync("/Hospitalizacion");
        Assert.Contains($"Ingreso registrado: {NombreDe(paciente)} en la cama {cama.Nombre}.", conIngreso);
        var filaOcupada = FilaDe(conIngreso, cama.Nombre);
        Assert.Contains(">Ocupada</span>", filaOcupada);
        Assert.Contains(NombreDe(paciente), filaOcupada);
        Assert.DoesNotContain("Ingresar paciente", filaOcupada);
        Assert.Contains("Registrar egreso", filaOcupada);
        // La otra cama de la habitación sigue libre.
        Assert.Contains(">Libre</span>", FilaDe(conIngreso, habitacion.Camas[1].Nombre));

        var hospitalizacion = Assert.Single(await HospitalizacionesDeCamaAsync(cama.Id));
        Assert.Equal(paciente.Id, hospitalizacion.PacienteId);
        Assert.Null(hospitalizacion.FechaEgreso);
        Assert.InRange(hospitalizacion.FechaIngreso, antes, DateTime.Now.AddSeconds(2));
        var auditoriaIngreso = Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.IngresoRegistrado));
        Assert.Equal(hospitalizacion.Id.ToString(), auditoriaIngreso.EntidadId);

        // 4. El egreso pide confirmación mostrando los datos, y al confirmar la cama queda libre.
        var rutaEgreso = $"/Hospitalizacion/Egresar/{hospitalizacion.Id}";
        var confirmacion = await cliente.GetStringAsync(rutaEgreso);
        Assert.Contains(NombreDe(paciente), confirmacion);
        Assert.Contains(Codificado(cama.Nombre), confirmacion);
        Assert.Contains("Confirmar egreso", confirmacion);

        var egreso = await FormulariosHttp.EnviarAsync(cliente, rutaEgreso, rutaEgreso, new Dictionary<string, string>());
        AssertRedireccion(egreso, "/Hospitalizacion");

        var conEgreso = await cliente.GetStringAsync("/Hospitalizacion");
        Assert.Contains(Codificado($"Egreso registrado: {NombreDe(paciente)}. La cama {cama.Nombre} quedó libre."), conEgreso);
        var filaLiberada = FilaDe(conEgreso, cama.Nombre);
        Assert.Contains(">Libre</span>", filaLiberada);
        Assert.DoesNotContain(NombreDe(paciente), filaLiberada);

        var cerrada = Assert.Single(await HospitalizacionesDeCamaAsync(cama.Id));
        Assert.NotNull(cerrada.FechaEgreso);
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.EgresoRegistrado));
    }

    [Fact]
    public async Task La_pantalla_de_ingreso_solo_ofrece_pacientes_activos_y_permite_buscar()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var marca = PacientesDePrueba.MarcaUnica();
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"Activo {marca}");
        await PacientesDePrueba.CrearAsync(fabrica.Services, $"DeBaja {marca}", activo: false);

        var lista = await enfermeria.GetStringAsync($"{RutaIngresar(habitacion.Cama.Id)}&busqueda={marca}");

        Assert.Contains($"<td>Activo {marca}, Ana</td>", lista);
        Assert.DoesNotContain($"DeBaja {marca}", lista);

        var sinResultados = await enfermeria.GetStringAsync($"{RutaIngresar(habitacion.Cama.Id)}&busqueda=zzz{marca}");

        Assert.Contains("No hay pacientes activos que coincidan con la b", sinResultados);
    }

    // ---------- Lo que no se permite (RN-03) ----------

    [Fact]
    public async Task Una_cama_ocupada_no_se_puede_ocupar_otra_vez_y_la_pantalla_lo_explica()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var cama = habitacion.Cama;
        var primero = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Primero {PacientesDePrueba.MarcaUnica()}");
        var segundo = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Segundo {PacientesDePrueba.MarcaUnica()}");
        await HospitalizacionesDePrueba.HospitalizarAsync(fabrica.Services, primero.Id, cama.Id, DateTime.Now.AddHours(-1));

        // Si alguien llega a la pantalla de esa cama (un enlace viejo, otra pestaña), vuelve al tablero con el motivo.
        var pantalla = await enfermeria.GetAsync(RutaIngresar(cama.Id));
        AssertRedireccion(pantalla, "/Hospitalizacion");
        var avisoPantalla = await enfermeria.GetStringAsync("/Hospitalizacion");
        Assert.Contains(Codificado($"La cama {cama.Nombre} ya está ocupada por otro paciente."), avisoPantalla);

        // Y si el envío llega igual (la pantalla se abrió cuando la cama aún estaba libre), tampoco entra.
        var envio = await FormulariosHttp.EnviarAsync(
            enfermeria, "/Hospitalizacion", "/Hospitalizacion/Ingresar", CamposDeIngreso(cama.Id, segundo.Id));
        AssertRedireccion(envio, "/Hospitalizacion");
        Assert.Contains(Codificado($"La cama {cama.Nombre} ya está ocupada por otro paciente."), await enfermeria.GetStringAsync("/Hospitalizacion"));

        Assert.Equal(primero.Id, Assert.Single(await HospitalizacionesDeCamaAsync(cama.Id)).PacienteId);
    }

    [Fact]
    public async Task Un_paciente_hospitalizado_no_puede_ingresar_en_otra_cama_y_se_le_deja_elegir_otro_paciente()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, camas: ["A", "B"]);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Doble {PacientesDePrueba.MarcaUnica()}");
        await HospitalizacionesDePrueba.HospitalizarAsync(fabrica.Services, paciente.Id, habitacion.Camas[0].Id, DateTime.Now.AddHours(-1));
        var camaLibre = habitacion.Camas[1];

        var envio = await FormulariosHttp.EnviarAsync(
            enfermeria, RutaIngresar(camaLibre.Id), "/Hospitalizacion/Ingresar", CamposDeIngreso(camaLibre.Id, paciente.Id));

        // La cama B sigue libre, así que se vuelve a su pantalla de ingreso (para elegir a otra persona) con el motivo.
        AssertRedireccion(envio, RutaIngresar(camaLibre.Id));
        var pantalla = await enfermeria.GetStringAsync(RutaIngresar(camaLibre.Id));
        Assert.Contains("ya est", pantalla); // "ya está hospitalizado en la cama ..."
        Assert.Contains($"hospitalizado en la cama {habitacion.Camas[0].Nombre}", pantalla);
        Assert.Empty(await HospitalizacionesDeCamaAsync(camaLibre.Id));
    }

    [Fact]
    public async Task Una_cama_fuera_de_servicio_no_ofrece_ingresar_y_su_pantalla_regresa_al_tablero()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, camasEnServicio: false);
        var cama = habitacion.Cama;

        var tablero = await enfermeria.GetStringAsync("/Hospitalizacion");
        var fila = FilaDe(tablero, cama.Nombre);
        Assert.Contains(">Fuera de servicio</span>", fila);
        Assert.DoesNotContain("Ingresar paciente", fila);
        Assert.DoesNotContain("Registrar egreso", fila);

        var pantalla = await enfermeria.GetAsync(RutaIngresar(cama.Id));
        AssertRedireccion(pantalla, "/Hospitalizacion");
        Assert.Contains($"La cama {cama.Nombre} est", await enfermeria.GetStringAsync("/Hospitalizacion")); // "... está fuera de servicio."
    }

    [Fact]
    public async Task Ingresar_o_egresar_con_datos_que_no_existen_responde_no_encontrado()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Fantasma {PacientesDePrueba.MarcaUnica()}");

        Assert.Equal(HttpStatusCode.NotFound, (await enfermeria.GetAsync(RutaIngresar(int.MaxValue))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await enfermeria.GetAsync($"/Hospitalizacion/Egresar/{int.MaxValue}")).StatusCode);

        var ingreso = await FormulariosHttp.EnviarAsync(
            enfermeria, "/Hospitalizacion", "/Hospitalizacion/Ingresar", CamposDeIngreso(int.MaxValue, paciente.Id));
        var egreso = await FormulariosHttp.EnviarAsync(
            enfermeria, "/Hospitalizacion", $"/Hospitalizacion/Egresar/{int.MaxValue}", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.NotFound, ingreso.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, egreso.StatusCode);

        // Un paciente que no existe en una cama que sí: lo rechaza el servicio y se avisa en el tablero (sin romper la pantalla).
        var sinPaciente = await FormulariosHttp.EnviarAsync(
            enfermeria, "/Hospitalizacion", "/Hospitalizacion/Ingresar", CamposDeIngreso(habitacion.Cama.Id, int.MaxValue));
        Assert.Equal(HttpStatusCode.Redirect, sinPaciente.StatusCode);
        Assert.Empty(await HospitalizacionesDeCamaAsync(habitacion.Cama.Id));
    }

    [Fact]
    public async Task Registrar_el_egreso_dos_veces_avisa_que_ya_estaba_registrado()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Alta {PacientesDePrueba.MarcaUnica()}");
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(
            fabrica.Services, paciente.Id, habitacion.Cama.Id, DateTime.Now.AddHours(-2));
        var ruta = $"/Hospitalizacion/Egresar/{hospitalizacion.Id}";

        // Dos pestañas abiertas con la misma confirmación: la primera registra el egreso...
        var primera = await FormulariosHttp.EnviarAsync(enfermeria, ruta, ruta, new Dictionary<string, string>());
        AssertRedireccion(primera, "/Hospitalizacion");

        // ...la segunda (el envío) lo rechaza sin duplicar nada...
        var segunda = await FormulariosHttp.EnviarAsync(enfermeria, "/Hospitalizacion", ruta, new Dictionary<string, string>());
        AssertRedireccion(segunda, "/Hospitalizacion");
        Assert.Contains("ya estaba registrado", await enfermeria.GetStringAsync("/Hospitalizacion"));

        // ...y abrir de nuevo la confirmación regresa al tablero con el aviso.
        var pantalla = await enfermeria.GetAsync(ruta);
        AssertRedireccion(pantalla, "/Hospitalizacion");
        Assert.Contains("su egreso ya estaba registrado", await enfermeria.GetStringAsync("/Hospitalizacion"));

        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.EgresoRegistrado));
    }

    // ---------- Dar de baja a un paciente hospitalizado ----------

    [Fact]
    public async Task Recepcion_no_puede_dar_de_baja_a_un_paciente_hospitalizado_hasta_que_Enfermeria_registre_su_egreso()
    {
        await using var fabrica = db.CrearFabrica();
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Baja {PacientesDePrueba.MarcaUnica()}");
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(
            fabrica.Services, paciente.Id, habitacion.Cama.Id, DateTime.Now.AddHours(-1));
        var baja = new Dictionary<string, string> { ["id"] = paciente.Id.ToString(), ["activo"] = "false" };

        var bloqueada = await FormulariosHttp.EnviarAsync(recepcion, "/Pacientes/Create", "/Pacientes/CambiarEstado", baja);

        AssertRedireccion(bloqueada, "/Pacientes");
        Assert.Contains(
            Codificado($"No se puede dar de baja al paciente: está hospitalizado en la cama {habitacion.Cama.Nombre}. Registra primero su egreso (Hospitalización)."),
            await recepcion.GetStringAsync("/Pacientes"));
        await using (var contexto = db.CrearContexto())
        {
            Assert.True((await contexto.Pacientes.AsNoTracking().SingleAsync(p => p.Id == paciente.Id)).Activo);
        }

        // Enfermería registra el egreso y entonces la baja sí se puede.
        var ruta = $"/Hospitalizacion/Egresar/{hospitalizacion.Id}";
        AssertRedireccion(await FormulariosHttp.EnviarAsync(enfermeria, ruta, ruta, new Dictionary<string, string>()), "/Hospitalizacion");

        var permitida = await FormulariosHttp.EnviarAsync(recepcion, "/Pacientes/Create", "/Pacientes/CambiarEstado", baja);

        AssertRedireccion(permitida, "/Pacientes");
        Assert.Contains("Paciente dado de baja.", await recepcion.GetStringAsync("/Pacientes"));
        await using var despues = db.CrearContexto();
        Assert.False((await despues.Pacientes.AsNoTracking().SingleAsync(p => p.Id == paciente.Id)).Activo);
    }

    // ---------- Habitaciones y camas (Administrador) ----------

    [Fact]
    public async Task El_administrador_crea_una_habitacion_le_agrega_camas_y_las_ve_en_el_tablero()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var codigo = HospitalizacionesDePrueba.CodigoUnico();

        var formulario = await admin.GetStringAsync("/Habitaciones/Crear");
        Assert.Contains("name=\"Codigo\"", formulario);
        Assert.Contains("name=\"TipoHabitacionId\"", formulario);
        Assert.Contains(">Cuidados intensivos</option>", formulario);
        Assert.Contains("Administrar tipos", formulario); // el mini acceso al catálogo de tipos (T-49)

        var individual = await TiposDePrueba.IdAsync(db, TiposDePrueba.Individual);
        var creacion = await FormulariosHttp.EnviarAsync(
            admin, "/Habitaciones/Crear", "/Habitaciones/Crear",
            new Dictionary<string, string> { ["Codigo"] = codigo, ["TipoHabitacionId"] = individual.ToString() });

        AssertRedireccion(creacion, $"/Habitaciones?busqueda={codigo}");
        var lista = await admin.GetStringAsync($"/Habitaciones?busqueda={codigo}");
        Assert.Contains(Codificado("Habitación creada. Usa «Editar y camas» para agregarle sus camas."), lista);
        Assert.Contains($"<td class=\"fw-bold\">{codigo}</td>", lista);
        Assert.Contains("<td>Individual</td>", lista);
        Assert.Contains("Sin camas", lista);

        int habitacionId;
        await using (var contexto = db.CrearContexto())
        {
            habitacionId = (await contexto.Habitaciones.SingleAsync(h => h.Codigo == codigo)).Id;
        }

        var rutaHabitacion = $"/Habitaciones/Editar/{habitacionId}";
        Assert.Contains("no tiene camas", await admin.GetStringAsync(rutaHabitacion));

        foreach (var cama in new[] { "A", "B" })
        {
            var agregada = await FormulariosHttp.EnviarAsync(
                admin, rutaHabitacion, $"/Habitaciones/AgregarCama/{habitacionId}", new Dictionary<string, string> { ["codigo"] = cama });
            AssertRedireccion(agregada, rutaHabitacion);
        }

        var pantalla = await admin.GetStringAsync(rutaHabitacion);
        Assert.Contains("Cama agregada.", pantalla);
        Assert.Contains(">Libre</span>", FilaDe(pantalla, $"{codigo}-A"));
        Assert.Contains(">Libre</span>", FilaDe(pantalla, $"{codigo}-B"));

        // Una cama repetida (aunque cambie la mayúscula) y una sin código se rechazan con su explicación.
        var repetida = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, $"/Habitaciones/AgregarCama/{habitacionId}", new Dictionary<string, string> { ["codigo"] = "a" });
        AssertRedireccion(repetida, rutaHabitacion);
        Assert.Contains(Codificado("Esa habitación ya tiene una cama con ese código."), await admin.GetStringAsync(rutaHabitacion));

        var vacia = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, $"/Habitaciones/AgregarCama/{habitacionId}", new Dictionary<string, string> { ["codigo"] = "  " });
        AssertRedireccion(vacia, rutaHabitacion);
        Assert.Contains(Codificado("Ingresa el código de la cama."), await admin.GetStringAsync(rutaHabitacion));

        // Las camas nuevas ya salen en el tablero, libres.
        var tablero = await admin.GetStringAsync("/Hospitalizacion");
        Assert.Contains(">Libre</span>", FilaDe(tablero, $"{codigo}-A"));
        Assert.Contains(">Libre</span>", FilaDe(tablero, $"{codigo}-B"));

        await using var final = db.CrearContexto();
        Assert.Equal(2, await final.Camas.CountAsync(c => c.HabitacionId == habitacionId));
    }

    [Fact]
    public async Task Crear_una_habitacion_sin_codigo_o_con_un_codigo_repetido_muestra_el_error_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var existente = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var general = (await TiposDePrueba.IdAsync(db, TiposDePrueba.General)).ToString();

        var sinCodigo = await FormulariosHttp.EnviarAsync(
            admin, "/Habitaciones/Crear", "/Habitaciones/Crear",
            new Dictionary<string, string> { ["Codigo"] = string.Empty, ["TipoHabitacionId"] = general });

        Assert.Equal(HttpStatusCode.OK, sinCodigo.StatusCode);
        Assert.Contains(Codificado("Ingresa el código de la habitación."), await sinCodigo.Content.ReadAsStringAsync());

        var repetida = await FormulariosHttp.EnviarAsync(
            admin, "/Habitaciones/Crear", "/Habitaciones/Crear",
            new Dictionary<string, string> { ["Codigo"] = existente.Codigo.ToLowerInvariant(), ["TipoHabitacionId"] = general });

        Assert.Equal(HttpStatusCode.OK, repetida.StatusCode);
        var html = await repetida.Content.ReadAsStringAsync();
        Assert.Contains(Codificado("Ya existe una habitación con ese código."), html);
        Assert.Contains($"value=\"{existente.Codigo.ToLowerInvariant()}\"", html); // no obliga a escribir todo otra vez

        await using var contexto = db.CrearContexto();
        Assert.Equal(1, await contexto.Habitaciones.CountAsync(h => h.Codigo == existente.Codigo));
    }

    [Fact]
    public async Task El_administrador_edita_una_habitacion_y_cambia_el_codigo_de_una_cama()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var rutaHabitacion = $"/Habitaciones/Editar/{habitacion.Id}";
        var nuevoCodigo = HospitalizacionesDePrueba.CodigoUnico();
        var cuidadosIntensivos = await TiposDePrueba.IdAsync(db, TiposDePrueba.CuidadosIntensivos);

        var edicion = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, rutaHabitacion,
            new Dictionary<string, string>
            {
                ["Id"] = habitacion.Id.ToString(),
                ["Codigo"] = nuevoCodigo,
                ["TipoHabitacionId"] = cuidadosIntensivos.ToString(),
            });

        AssertRedireccion(edicion, rutaHabitacion);
        var pantalla = await admin.GetStringAsync(rutaHabitacion);
        Assert.Contains($"<td class=\"fw-bold\">{nuevoCodigo}-A</td>", pantalla); // el nombre de la cama sigue al código de la habitación
        Assert.Contains("Cuidados intensivos", pantalla);

        var rutaCama = $"/Habitaciones/EditarCama/{habitacion.Cama.Id}";
        var renombrada = await FormulariosHttp.EnviarAsync(
            admin, rutaCama, rutaCama,
            new Dictionary<string, string> { ["Id"] = habitacion.Cama.Id.ToString(), ["Codigo"] = "Z9" });

        AssertRedireccion(renombrada, rutaHabitacion);
        Assert.Contains($"<td class=\"fw-bold\">{nuevoCodigo}-Z9</td>", await admin.GetStringAsync(rutaHabitacion));

        // Un código vacío vuelve a mostrar la pantalla con el error.
        var sinCodigo = await FormulariosHttp.EnviarAsync(
            admin, rutaCama, rutaCama,
            new Dictionary<string, string> { ["Id"] = habitacion.Cama.Id.ToString(), ["Codigo"] = string.Empty });
        Assert.Equal(HttpStatusCode.OK, sinCodigo.StatusCode);
        Assert.Contains(Codificado("Ingresa el código de la cama."), await sinCodigo.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sacar_una_cama_de_servicio_la_quita_del_tablero_y_ponerla_en_servicio_la_devuelve()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, camas: ["A", "B"]);
        var cama = habitacion.Camas[0];
        var rutaHabitacion = $"/Habitaciones/Editar/{habitacion.Id}";
        var rutaEstado = $"/Habitaciones/CambiarEstadoCama/{cama.Id}";

        var fuera = await FormulariosHttp.EnviarAsync(admin, rutaHabitacion, rutaEstado, Activa(false));

        AssertRedireccion(fuera, rutaHabitacion);
        var pantalla = await admin.GetStringAsync(rutaHabitacion);
        Assert.Contains(Codificado("La cama quedó fuera de servicio."), pantalla);
        Assert.Contains(">Fuera de servicio</span>", FilaDe(pantalla, cama.Nombre));
        Assert.Contains("Poner en servicio", FilaDe(pantalla, cama.Nombre));

        var tablero = await admin.GetStringAsync("/Hospitalizacion");
        Assert.DoesNotContain("Ingresar paciente", FilaDe(tablero, cama.Nombre));
        Assert.Contains("Ingresar paciente", FilaDe(tablero, habitacion.Camas[1].Nombre)); // la otra cama no se afecta

        var enServicio = await FormulariosHttp.EnviarAsync(admin, rutaHabitacion, rutaEstado, Activa(true));

        AssertRedireccion(enServicio, rutaHabitacion);
        Assert.Contains(Codificado("La cama volvió a estar en servicio."), await admin.GetStringAsync(rutaHabitacion));
        Assert.Contains("Ingresar paciente", FilaDe(await admin.GetStringAsync("/Hospitalizacion"), cama.Nombre));

        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.CamaFueraDeServicio));
        Assert.Single(await AuditoriasAsync(usuario.Id, AccionesAuditoria.CamaEnServicio));
    }

    [Fact]
    public async Task Una_cama_ocupada_y_su_habitacion_no_se_pueden_sacar_de_servicio_hasta_el_egreso()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var cama = habitacion.Cama;
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Internado {PacientesDePrueba.MarcaUnica()}");
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(
            fabrica.Services, paciente.Id, cama.Id, DateTime.Now.AddHours(-1));
        var rutaHabitacion = $"/Habitaciones/Editar/{habitacion.Id}";

        // En la pantalla de la habitación el botón de la cama ocupada viene desactivado, con su explicación.
        var pantalla = await admin.GetStringAsync(rutaHabitacion);
        var fila = FilaDe(pantalla, cama.Nombre);
        Assert.Contains(">Ocupada</span>", fila);
        Assert.Contains("disabled", fila);

        // Aun así, un envío directo se rechaza: la regla vive en el servidor, no en el botón.
        var cambiarCama = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, $"/Habitaciones/CambiarEstadoCama/{cama.Id}", Activa(false));
        AssertRedireccion(cambiarCama, rutaHabitacion);
        Assert.Contains(
            $"No se puede sacar de servicio la cama {cama.Nombre}: tiene un paciente hospitalizado.",
            await admin.GetStringAsync(rutaHabitacion));

        var darDeBaja = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, $"/Habitaciones/CambiarEstado/{habitacion.Id}", Activa(false));
        AssertRedireccion(darDeBaja, "/Habitaciones?incluirInactivas=true");
        var lista = await admin.GetStringAsync("/Habitaciones?incluirInactivas=true");
        Assert.Contains("No se puede dar de baja la habitaci", lista);
        Assert.Contains("tiene 1 paciente hospitalizado", lista);

        await using (var contexto = db.CrearContexto())
        {
            Assert.True((await contexto.Habitaciones.AsNoTracking().SingleAsync(h => h.Id == habitacion.Id)).Activa);
            Assert.True((await contexto.Camas.AsNoTracking().SingleAsync(c => c.Id == cama.Id)).Activa);
        }

        // Después del egreso (que el Administrador también puede registrar) la baja de la habitación sí procede.
        var rutaEgreso = $"/Hospitalizacion/Egresar/{hospitalizacion.Id}";
        AssertRedireccion(await FormulariosHttp.EnviarAsync(admin, rutaEgreso, rutaEgreso, new Dictionary<string, string>()), "/Hospitalizacion");

        var bajaPermitida = await FormulariosHttp.EnviarAsync(
            admin, rutaHabitacion, $"/Habitaciones/CambiarEstado/{habitacion.Id}", Activa(false));

        AssertRedireccion(bajaPermitida, "/Habitaciones?incluirInactivas=true");
        var conBaja = await admin.GetStringAsync("/Habitaciones?incluirInactivas=true");
        Assert.Contains(Codificado("Habitación dada de baja. Sus camas quedaron fuera de servicio."), conBaja);
        Assert.Contains(">Fuera de servicio</span>", FilaDe(await admin.GetStringAsync("/Hospitalizacion"), cama.Nombre));

        // Y se puede reactivar: la cama vuelve a estar en servicio (su propia marca nunca se tocó).
        var reactivada = await FormulariosHttp.EnviarAsync(
            admin, "/Habitaciones?incluirInactivas=true", $"/Habitaciones/CambiarEstado/{habitacion.Id}", Activa(true));
        AssertRedireccion(reactivada, "/Habitaciones?incluirInactivas=true");
        Assert.Contains(">Libre</span>", FilaDe(await admin.GetStringAsync("/Hospitalizacion"), cama.Nombre));
    }

    // ---------- Quién entra y quién no ----------

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Los_roles_sin_permiso_no_pueden_ingresar_ni_egresar_aunque_envien_el_formulario(string rol)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"Sin permiso {PacientesDePrueba.MarcaUnica()}");

        var ingreso = await cliente.PostAsync("/Hospitalizacion/Ingresar", new FormUrlEncodedContent(CamposDeIngreso(habitacion.Cama.Id, paciente.Id)));
        var egreso = await cliente.PostAsync("/Hospitalizacion/Egresar/1", new FormUrlEncodedContent([]));

        Assert.True(EsAccesoDenegado(ingreso), $"{rol} no debería poder ingresar pacientes, pero recibió {(int)ingreso.StatusCode}.");
        Assert.True(EsAccesoDenegado(egreso), $"{rol} no debería poder registrar egresos, pero recibió {(int)egreso.StatusCode}.");
        Assert.Empty(await HospitalizacionesDeCamaAsync(habitacion.Cama.Id));
    }

    [Fact]
    public async Task La_Enfermeria_no_administra_habitaciones_ni_siquiera_con_un_envio_directo()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services);
        var codigo = HospitalizacionesDePrueba.CodigoUnico();

        var crear = await enfermeria.PostAsync(
            "/Habitaciones/Crear", new FormUrlEncodedContent(new Dictionary<string, string> { ["Codigo"] = codigo, ["TipoHabitacionId"] = "1" }));
        var cambiarCama = await enfermeria.PostAsync($"/Habitaciones/CambiarEstadoCama/{habitacion.Cama.Id}", new FormUrlEncodedContent(Activa(false)));
        var cambiarHabitacion = await enfermeria.PostAsync($"/Habitaciones/CambiarEstado/{habitacion.Id}", new FormUrlEncodedContent(Activa(false)));
        var agregarCama = await enfermeria.PostAsync($"/Habitaciones/AgregarCama/{habitacion.Id}", new FormUrlEncodedContent(new Dictionary<string, string> { ["codigo"] = "X" }));

        Assert.True(EsAccesoDenegado(crear));
        Assert.True(EsAccesoDenegado(cambiarCama));
        Assert.True(EsAccesoDenegado(cambiarHabitacion));
        Assert.True(EsAccesoDenegado(agregarCama));

        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Habitaciones.AnyAsync(h => h.Codigo == codigo));
        Assert.True((await contexto.Habitaciones.AsNoTracking().SingleAsync(h => h.Id == habitacion.Id)).Activa);
        Assert.True((await contexto.Camas.AsNoTracking().SingleAsync(c => c.Id == habitacion.Cama.Id)).Activa);
        Assert.Equal(1, await contexto.Camas.CountAsync(c => c.HabitacionId == habitacion.Id));
    }

    [Theory]
    [InlineData("/Hospitalizacion/Ingresar")]
    [InlineData("/Hospitalizacion/Egresar/1")]
    [InlineData("/Habitaciones/Crear")]
    [InlineData("/Habitaciones/CambiarEstado/1")]
    [InlineData("/Habitaciones/AgregarCama/1")]
    public async Task Los_envios_sin_el_token_antifalsificacion_se_rechazan_con_400(string ruta)
    {
        await using var fabrica = db.CrearFabrica();
        // El Administrador tiene permiso en las cinco rutas: lo que falla aquí es el token, no el rol.
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var respuesta = await admin.PostAsync(ruta, new FormUrlEncodedContent(new Dictionary<string, string> { ["camaId"] = "1", ["pacienteId"] = "1" }));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Theory]
    [InlineData(Roles.Administrador, true, true)]
    [InlineData(Roles.Enfermeria, true, false)]
    [InlineData(Roles.Recepcion, false, false)]
    [InlineData(Roles.Medico, false, false)]
    [InlineData(Roles.Farmacia, false, false)]
    [InlineData(Roles.Direccion, false, false)]
    public async Task El_menu_solo_muestra_Hospitalizacion_y_Habitaciones_a_quien_puede_usarlas(string rol, bool veHospitalizacion, bool veHabitaciones)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var inicio = await cliente.GetStringAsync("/");

        Assert.Equal(veHospitalizacion, inicio.Contains("href=\"/Hospitalizacion\""));
        Assert.Equal(veHabitaciones, inicio.Contains("href=\"/Habitaciones\""));
    }

    // ---------- Seguridad de lo que se muestra ----------

    [Fact]
    public async Task El_codigo_de_la_habitacion_y_el_nombre_del_paciente_se_escapan_en_el_tablero()
    {
        await using var fabrica = db.CrearFabrica();
        var (enfermeria, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Enfermeria);
        var marca = HospitalizacionesDePrueba.CodigoUnico()[1..]; // 8 caracteres
        var codigo = $"<i>{marca}</i>";
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, codigo);
        var paciente = await PacientesDePrueba.CrearAsync(fabrica.Services, $"<b>{marca}</b>");
        await HospitalizacionesDePrueba.HospitalizarAsync(fabrica.Services, paciente.Id, habitacion.Cama.Id, DateTime.Now.AddHours(-1));

        var tablero = await enfermeria.GetStringAsync("/Hospitalizacion");

        Assert.DoesNotContain(codigo, tablero);
        Assert.DoesNotContain($"<b>{marca}</b>", tablero);
        Assert.Contains(Codificado(codigo), tablero);
        Assert.Contains(Codificado($"<b>{marca}</b>"), tablero);
    }
}
