using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// Recorridos completos como los haría una persona con el navegador: abrir el formulario, enviarlo y ver el resultado.
/// Comprueban que controlador, vistas, token antifalsificación y servicio funcionan juntos.
/// Nota: el HTML escapa las letras con acento (á → &amp;#xE1;), por eso los textos se buscan sin acentos.
/// </summary>
public class FlujosDeAdministracionTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private const string ContrasenaNueva = "Clave1234";

    private static Dictionary<string, string> CamposDeUsuario(string correo, string rol, string contrasena, string confirmacion) =>
        new()
        {
            ["NombreCompleto"] = "Ana Lopez",
            ["Correo"] = correo,
            ["Rol"] = rol,
            ["Contrasena"] = contrasena,
            ["ConfirmarContrasena"] = confirmacion,
        };

    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task El_administrador_crea_un_usuario_desde_el_formulario_y_esa_persona_ya_puede_entrar()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var correo = UsuariosDePrueba.CorreoUnico();

        var envio = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios/Create", "/Usuarios/Create", CamposDeUsuario(correo, Roles.Medico, ContrasenaNueva, ContrasenaNueva));

        AssertRedireccion(envio, "/Usuarios");
        var lista = await admin.GetStringAsync($"/Usuarios?busqueda={Uri.EscapeDataString(correo)}"); // primera página tras crear: trae el aviso
        Assert.Contains("Usuario creado", lista);
        Assert.Contains(correo, lista);
        Assert.Contains("Activo", lista);

        var nuevo = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(nuevo, correo, ContrasenaNueva);
        AssertRedireccion(login, "/");
    }

    [Fact]
    public async Task Una_contrasena_debil_o_que_no_coincide_vuelve_a_mostrar_el_formulario_con_el_error_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var correoDebil = UsuariosDePrueba.CorreoUnico();
        var correoDistinta = UsuariosDePrueba.CorreoUnico();

        var debil = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios/Create", "/Usuarios/Create", CamposDeUsuario(correoDebil, Roles.Recepcion, "abcdefgh", "abcdefgh"));
        var distinta = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios/Create", "/Usuarios/Create", CamposDeUsuario(correoDistinta, Roles.Recepcion, ContrasenaNueva, "OtraClave123"));

        Assert.Equal(HttpStatusCode.OK, debil.StatusCode);
        Assert.Contains("al menos una letra may", await debil.Content.ReadAsStringAsync()); // "…mayúscula" en español, dicho por Identity
        Assert.Equal(HttpStatusCode.OK, distinta.StatusCode);
        Assert.Contains("no coinciden", await distinta.Content.ReadAsStringAsync());

        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Users.AnyAsync(u => u.Email == correoDebil || u.Email == correoDistinta));
    }

    [Fact]
    public async Task El_administrador_desactiva_y_reactiva_a_otro_usuario_desde_la_lista()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var otro = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Recepcion);
        var rutaLista = $"/Usuarios?busqueda={Uri.EscapeDataString(otro.Email!)}";

        var desactivar = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, "/Usuarios/CambiarEstado", new Dictionary<string, string> { ["id"] = otro.Id, ["activo"] = "false" });

        AssertRedireccion(desactivar, "/Usuarios");
        var listaInactivo = await admin.GetStringAsync(rutaLista);
        Assert.Contains("Usuario desactivado", listaInactivo);
        Assert.Contains("Inactivo", listaInactivo);

        var reactivar = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, "/Usuarios/CambiarEstado", new Dictionary<string, string> { ["id"] = otro.Id, ["activo"] = "true" });

        AssertRedireccion(reactivar, "/Usuarios");
        var listaActivo = await admin.GetStringAsync(rutaLista);
        Assert.Contains("Usuario activado", listaActivo);
        Assert.DoesNotContain("Inactivo", listaActivo);
    }

    [Fact]
    public async Task El_administrador_no_puede_desactivar_su_propia_cuenta_ni_siquiera_enviando_el_formulario_a_mano()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, usuarioAdmin) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios", "/Usuarios/CambiarEstado", new Dictionary<string, string> { ["id"] = usuarioAdmin.Id, ["activo"] = "false" });

        AssertRedireccion(envio, "/Usuarios");
        Assert.Contains("No puedes desactivar tu propia cuenta", await admin.GetStringAsync("/Usuarios"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Usuarios")).StatusCode); // sigue con sesión
    }

    [Fact]
    public async Task Editar_un_usuario_que_no_existe_responde_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var respuesta = await admin.GetAsync($"/Usuarios/Edit/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task El_administrador_edita_el_nombre_y_el_rol_de_un_usuario_desde_el_formulario()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var otro = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Recepcion);

        var pantalla = await admin.GetStringAsync($"/Usuarios/Edit/{otro.Id}");
        Assert.Contains(otro.Email!, pantalla);

        var envio = await FormulariosHttp.EnviarAsync(
            admin,
            $"/Usuarios/Edit/{otro.Id}",
            "/Usuarios/Edit",
            new Dictionary<string, string> { ["Id"] = otro.Id, ["NombreCompleto"] = "Nombre Editado", ["Rol"] = Roles.Enfermeria });

        AssertRedireccion(envio, "/Usuarios");
        var lista = await admin.GetStringAsync($"/Usuarios?busqueda={Uri.EscapeDataString(otro.Email!)}");
        Assert.Contains("Nombre Editado", lista);
        Assert.Contains("Enfermer", lista); // "Enfermería" sale con la í escapada
    }

    [Fact]
    public async Task El_administrador_crea_edita_y_desactiva_una_especialidad_y_recepcion_solo_la_consulta()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var (recepcion, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var nombre = $"Esp {Guid.NewGuid():N}";
        var nombreNuevo = $"Esp {Guid.NewGuid():N}";

        // Crear
        var crear = await FormulariosHttp.EnviarAsync(
            admin, "/Especialidades/Create", "/Especialidades/Create", new Dictionary<string, string> { ["Nombre"] = nombre });
        AssertRedireccion(crear, "/Especialidades");

        int id;
        await using (var contexto = db.CrearContexto())
        {
            id = await contexto.Especialidades.Where(e => e.Nombre == nombre).Select(e => e.Id).SingleAsync();
        }

        // Repetirla muestra el error en el mismo formulario
        var repetida = await FormulariosHttp.EnviarAsync(
            admin, "/Especialidades/Create", "/Especialidades/Create", new Dictionary<string, string> { ["Nombre"] = nombre.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.OK, repetida.StatusCode);
        Assert.Contains("Ya existe una especialidad", await repetida.Content.ReadAsStringAsync());

        // Recepción la ve, pero sin los botones de modificar
        var vistaRecepcion = await recepcion.GetStringAsync($"/Especialidades?busqueda={Uri.EscapeDataString(nombre)}");
        Assert.Contains(nombre, vistaRecepcion);
        Assert.DoesNotContain("Nueva especialidad", vistaRecepcion);
        Assert.DoesNotContain("Desactivar", vistaRecepcion);

        // Editar
        var editar = await FormulariosHttp.EnviarAsync(
            admin, $"/Especialidades/Edit/{id}", "/Especialidades/Edit",
            new Dictionary<string, string> { ["Id"] = id.ToString(), ["Nombre"] = nombreNuevo });
        AssertRedireccion(editar, "/Especialidades");

        // Desactivar: desaparece de la lista normal y aparece al pedir las inactivas
        var desactivar = await FormulariosHttp.EnviarAsync(
            admin, $"/Especialidades?busqueda={Uri.EscapeDataString(nombreNuevo)}", "/Especialidades/CambiarEstado",
            new Dictionary<string, string> { ["id"] = id.ToString(), ["activa"] = "false" });
        AssertRedireccion(desactivar, "/Especialidades");

        var soloActivas = await admin.GetStringAsync($"/Especialidades?busqueda={Uri.EscapeDataString(nombreNuevo)}");
        Assert.DoesNotContain($">{nombreNuevo}<", soloActivas);

        var conInactivas = await admin.GetStringAsync($"/Especialidades?busqueda={Uri.EscapeDataString(nombreNuevo)}&incluirInactivas=true");
        Assert.Contains($">{nombreNuevo}<", conInactivas);
        Assert.Contains("Inactiva", conInactivas);
    }

    [Fact]
    public async Task Editar_una_especialidad_que_no_existe_responde_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var respuesta = await admin.GetAsync($"/Especialidades/Edit/{int.MaxValue}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }
}
