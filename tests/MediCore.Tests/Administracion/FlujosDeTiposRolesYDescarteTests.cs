using System.Net;
using System.Text.Encodings.Web;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Administracion;

/// <summary>
/// T-49, recorridos completos con el navegador: el catálogo de tipos de habitación, los roles personalizados (con el botón «Administrar
/// roles» del formulario de usuarios) y el descarte de notificaciones. Los textos que salen de datos o mensajes (no de la plantilla) se
/// codifican en el HTML (ó → &amp;#xF3;), por eso se comparan con <see cref="Codificado"/>.
/// </summary>
public class FlujosDeTiposRolesYDescarteTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private const string Contrasena = "Clave1234";

    private static string Codificado(string texto) => HtmlEncoder.Default.Encode(texto);

    private static void AssertRedireccion(HttpResponseMessage respuesta, string destino)
    {
        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.Equal(destino, respuesta.Headers.Location!.OriginalString);
    }

    private static string NombreUnico() => $"T{Guid.NewGuid():N}";

    private async Task<TipoHabitacion> TipoAsync(string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.TiposHabitacion.AsNoTracking().SingleAsync(t => t.Nombre == nombre);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string usuarioId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == usuarioId && a.Accion == accion).ToListAsync();
    }

    // ---------- Tipos de habitación ----------

    [Fact]
    public async Task El_administrador_crea_un_tipo_lo_ve_en_la_lista_y_lo_elige_al_crear_una_habitacion()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var nombre = NombreUnico();

        var creacion = await FormulariosHttp.EnviarAsync(
            admin, "/TiposHabitacion/Crear", "/TiposHabitacion/Crear", new Dictionary<string, string> { ["Nombre"] = nombre });

        AssertRedireccion(creacion, "/TiposHabitacion");
        var lista = await admin.GetStringAsync($"/TiposHabitacion?busqueda={nombre}");
        Assert.Contains(Codificado("Tipo de habitación creado."), lista);
        Assert.Contains($"<td class=\"fw-bold\">{nombre}</td>", lista);
        Assert.Contains("Activo</span>", lista);

        // Aparece en la lista desplegable del formulario de habitaciones.
        var tipo = await TipoAsync(nombre);
        var formulario = await admin.GetStringAsync("/Habitaciones/Crear");
        Assert.Contains($"<option value=\"{tipo.Id}\">{nombre}</option>", formulario);

        var codigo = HospitalizacionesDePrueba.CodigoUnico();
        var habitacion = await FormulariosHttp.EnviarAsync(
            admin, "/Habitaciones/Crear", "/Habitaciones/Crear",
            new Dictionary<string, string> { ["Codigo"] = codigo, ["TipoHabitacionId"] = tipo.Id.ToString() });
        AssertRedireccion(habitacion, $"/Habitaciones?busqueda={codigo}");
        Assert.Contains($"<td>{nombre}</td>", await admin.GetStringAsync($"/Habitaciones?busqueda={codigo}"));
    }

    [Fact]
    public async Task Crear_un_tipo_sin_nombre_o_repetido_muestra_el_error_y_no_crea_nada()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var nombre = NombreUnico();
        await TiposDePrueba.IdAsync(db, nombre);

        var vacio = await FormulariosHttp.EnviarAsync(
            admin, "/TiposHabitacion/Crear", "/TiposHabitacion/Crear", new Dictionary<string, string> { ["Nombre"] = "  " });
        var repetido = await FormulariosHttp.EnviarAsync(
            admin, "/TiposHabitacion/Crear", "/TiposHabitacion/Crear", new Dictionary<string, string> { ["Nombre"] = nombre.ToLowerInvariant() });

        Assert.Equal(HttpStatusCode.OK, vacio.StatusCode);
        Assert.Contains("Ingresa el nombre", await vacio.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Contains(Codificado("Ya existe un tipo de habitación con ese nombre."), await repetido.Content.ReadAsStringAsync());

        await using var contexto = db.CrearContexto();
        Assert.Equal(1, await contexto.TiposHabitacion.CountAsync(t => t.Nombre == nombre));
    }

    [Fact]
    public async Task El_administrador_renombra_un_tipo_y_la_habitacion_muestra_el_nombre_nuevo()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var original = NombreUnico();
        var nuevo = NombreUnico();
        var tipoId = await TiposDePrueba.IdAsync(db, original);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, tipo: original);
        var ruta = $"/TiposHabitacion/Editar/{tipoId}";

        var formulario = await admin.GetStringAsync(ruta);
        Assert.Contains($"value=\"{original}\"", formulario);

        var envio = await FormulariosHttp.EnviarAsync(
            admin, ruta, ruta, new Dictionary<string, string> { ["Id"] = tipoId.ToString(), ["Nombre"] = nuevo });

        AssertRedireccion(envio, "/TiposHabitacion");
        Assert.Contains(Codificado("Tipo de habitación actualizado."), await admin.GetStringAsync("/TiposHabitacion"));
        Assert.Contains($"<td>{nuevo}</td>", await admin.GetStringAsync($"/Habitaciones?busqueda={habitacion.Codigo}"));
    }

    [Fact]
    public async Task Un_tipo_en_uso_no_se_da_de_baja_y_uno_sin_uso_se_da_de_baja_se_audita_y_se_reactiva()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, usuarioAdmin) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var enUso = NombreUnico();
        var libre = NombreUnico();
        var enUsoId = await TiposDePrueba.IdAsync(db, enUso);
        var libreId = await TiposDePrueba.IdAsync(db, libre);
        await HospitalizacionesDePrueba.CrearHabitacionAsync(fabrica.Services, tipo: enUso);
        var rutaLista = "/TiposHabitacion";

        // En uso: se rechaza con el motivo y el tipo sigue activo.
        var rechazada = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, $"/TiposHabitacion/CambiarEstado/{enUsoId}", new Dictionary<string, string> { ["activo"] = "false" });
        AssertRedireccion(rechazada, "/TiposHabitacion?incluirInactivos=true");
        var conError = await admin.GetStringAsync($"/TiposHabitacion?incluirInactivos=true&busqueda={enUso}");
        Assert.Contains("lo usan 1 habitaci", conError);
        Assert.True((await TipoAsync(enUso)).Activo);

        // Sin uso: se da de baja y desaparece de las opciones de habitación, pero sigue en la lista con baja incluida.
        var baja = await FormulariosHttp.EnviarAsync(
            admin, rutaLista, $"/TiposHabitacion/CambiarEstado/{libreId}", new Dictionary<string, string> { ["activo"] = "false" });
        AssertRedireccion(baja, "/TiposHabitacion?incluirInactivos=true");
        var conBaja = await admin.GetStringAsync($"/TiposHabitacion?incluirInactivos=true&busqueda={libre}");
        Assert.Contains("De baja</span>", conBaja);
        Assert.DoesNotContain($">{libre}</option>", await admin.GetStringAsync("/Habitaciones/Crear"));
        Assert.DoesNotContain($"<td class=\"fw-bold\">{libre}</td>", await admin.GetStringAsync($"/TiposHabitacion?busqueda={libre}"));
        Assert.Single(await AuditoriasAsync(usuarioAdmin.Id, AccionesAuditoria.TipoHabitacionDesactivado));

        // Reactivar lo deja otra vez a elegir.
        var activacion = await FormulariosHttp.EnviarAsync(
            admin, "/TiposHabitacion?incluirInactivos=true", $"/TiposHabitacion/CambiarEstado/{libreId}",
            new Dictionary<string, string> { ["activo"] = "true" });
        AssertRedireccion(activacion, "/TiposHabitacion?incluirInactivos=true");
        Assert.Contains($">{libre}</option>", await admin.GetStringAsync("/Habitaciones/Crear"));
        Assert.Single(await AuditoriasAsync(usuarioAdmin.Id, AccionesAuditoria.TipoHabitacionActivado));
    }

    [Fact]
    public async Task Abrir_la_edicion_de_un_tipo_que_no_existe_da_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var respuesta = await admin.GetAsync("/TiposHabitacion/Editar/2000000000");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    // ---------- Roles ----------

    [Fact]
    public async Task La_pantalla_de_roles_muestra_los_seis_roles_del_sistema_sin_acciones_y_explica_los_permisos_fijos()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var html = await admin.GetStringAsync("/Roles");

        Assert.Contains("Agregar un rol", html);
        Assert.Contains("name=\"nombre\"", html);
        Assert.Contains("seis roles del sistema", html);
        foreach (var rol in Roles.Todos)
        {
            Assert.Contains($"<td class=\"fw-bold\">{Codificado(Roles.NombreVisible(rol))}</td>", html);
        }

        Assert.Contains("Permisos fijos", html);
    }

    [Fact]
    public async Task El_administrador_agrega_renombra_y_elimina_un_rol_personalizado()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, usuarioAdmin) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var original = $"Rol {Guid.NewGuid():N}";
        var nuevo = $"Rol {Guid.NewGuid():N}";

        // Agregar
        var creacion = await FormulariosHttp.EnviarAsync(
            admin, "/Roles", "/Roles/Crear", new Dictionary<string, string> { ["nombre"] = original });
        AssertRedireccion(creacion, "/Roles");
        var lista = await admin.GetStringAsync("/Roles");
        Assert.Contains("Rol creado.", lista);
        Assert.Contains($"<td class=\"fw-bold\">{original}</td>", lista);
        Assert.Contains("Personalizado</span>", lista);

        string rolId;
        await using (var contexto = db.CrearContexto())
        {
            rolId = (await contexto.Roles.AsNoTracking().SingleAsync(r => r.Name == original)).Id;
        }

        // Renombrar
        var rutaEditar = $"/Roles/Editar/{rolId}";
        Assert.Contains($"value=\"{original}\"", await admin.GetStringAsync(rutaEditar));
        var edicion = await FormulariosHttp.EnviarAsync(
            admin, rutaEditar, rutaEditar, new Dictionary<string, string> { ["Id"] = rolId, ["Nombre"] = nuevo });
        AssertRedireccion(edicion, "/Roles");
        var conNuevoNombre = await admin.GetStringAsync("/Roles");
        Assert.Contains("Rol actualizado.", conNuevoNombre);
        Assert.Contains($"<td class=\"fw-bold\">{nuevo}</td>", conNuevoNombre);
        Assert.DoesNotContain($"<td class=\"fw-bold\">{original}</td>", conNuevoNombre);

        // Eliminar
        var eliminacion = await FormulariosHttp.EnviarAsync(admin, "/Roles", $"/Roles/Eliminar/{rolId}", new Dictionary<string, string>());
        AssertRedireccion(eliminacion, "/Roles");
        var final = await admin.GetStringAsync("/Roles");
        Assert.Contains("Rol eliminado.", final);
        Assert.DoesNotContain(nuevo, final);

        Assert.Single(await AuditoriasAsync(usuarioAdmin.Id, AccionesAuditoria.RolCreado));
        Assert.Single(await AuditoriasAsync(usuarioAdmin.Id, AccionesAuditoria.RolRenombrado));
        Assert.Single(await AuditoriasAsync(usuarioAdmin.Id, AccionesAuditoria.RolEliminado));
    }

    [Fact]
    public async Task Agregar_un_rol_repetido_o_vacio_vuelve_a_la_lista_con_el_error()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var repetido = await FormulariosHttp.EnviarAsync(admin, "/Roles", "/Roles/Crear", new Dictionary<string, string> { ["nombre"] = "MEDICO" });
        AssertRedireccion(repetido, "/Roles");
        Assert.Contains("Ya existe un rol con ese nombre", await admin.GetStringAsync("/Roles"));

        var vacio = await FormulariosHttp.EnviarAsync(admin, "/Roles", "/Roles/Crear", new Dictionary<string, string> { ["nombre"] = "" });
        AssertRedireccion(vacio, "/Roles");
        Assert.Contains("Ingresa el nombre del rol.", await admin.GetStringAsync("/Roles"));
    }

    [Fact]
    public async Task Los_roles_del_sistema_no_se_editan_ni_se_eliminan_aunque_se_envie_el_formulario_a_mano()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        string medicoId;
        await using (var contexto = db.CrearContexto())
        {
            medicoId = (await contexto.Roles.AsNoTracking().SingleAsync(r => r.Name == Roles.Medico)).Id;
        }

        var pantalla = await admin.GetAsync($"/Roles/Editar/{medicoId}");
        AssertRedireccion(pantalla, "/Roles");
        Assert.Contains("dependen de su nombre", await admin.GetStringAsync("/Roles"));

        var renombrar = await FormulariosHttp.EnviarAsync(
            admin, "/Roles", $"/Roles/Editar/{medicoId}", new Dictionary<string, string> { ["Id"] = medicoId, ["Nombre"] = "Doctor" });
        var eliminar = await FormulariosHttp.EnviarAsync(admin, "/Roles", $"/Roles/Eliminar/{medicoId}", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.OK, renombrar.StatusCode); // vuelve al formulario con el motivo
        Assert.Contains("dependen de su nombre", await renombrar.Content.ReadAsStringAsync());
        AssertRedireccion(eliminar, "/Roles");
        Assert.Contains("el sistema los necesita", await admin.GetStringAsync("/Roles"));

        await using var lectura = db.CrearContexto();
        Assert.True(await lectura.Roles.AnyAsync(r => r.Id == medicoId && r.Name == Roles.Medico));
    }

    [Fact]
    public async Task Abrir_la_edicion_de_un_rol_que_no_existe_da_404()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var respuesta = await admin.GetAsync("/Roles/Editar/no-existe");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    // ---------- Un usuario con rol personalizado ----------

    [Fact]
    public async Task El_formulario_de_usuarios_ofrece_los_roles_personalizados_y_lleva_al_boton_administrar_roles()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var rol = $"Rol {Guid.NewGuid():N}";
        await FormulariosHttp.EnviarAsync(admin, "/Roles", "/Roles/Crear", new Dictionary<string, string> { ["nombre"] = rol });

        var formulario = await admin.GetStringAsync("/Usuarios/Create");

        Assert.Contains("Administrar roles", formulario);
        Assert.Contains("href=\"/Roles\"", formulario);
        Assert.Contains($">{rol}</option>", formulario);
        Assert.Contains($">{Codificado("Médico")}</option>", formulario); // los seis del sistema siguen ahí
    }

    [Fact]
    public async Task Un_usuario_con_rol_personalizado_entra_pero_no_ve_modulos_y_el_rol_con_usuarios_no_se_elimina()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var rol = $"Rol {Guid.NewGuid():N}";
        var correo = UsuariosDePrueba.CorreoUnico();
        await FormulariosHttp.EnviarAsync(admin, "/Roles", "/Roles/Crear", new Dictionary<string, string> { ["nombre"] = rol });

        var alta = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios/Create", "/Usuarios/Create", new Dictionary<string, string>
            {
                ["NombreCompleto"] = "Persona Con Rol Propio",
                ["Correo"] = correo,
                ["Rol"] = rol,
                ["Contrasena"] = Contrasena,
                ["ConfirmarContrasena"] = Contrasena,
            });
        AssertRedireccion(alta, "/Usuarios");

        // Entra, ve el aviso de que su rol no tiene módulos y no tiene el menú de Notificaciones ni acceso a la bandeja.
        var persona = UsuariosDePrueba.CrearCliente(fabrica);
        var login = await UsuariosDePrueba.IniciarSesionAsync(persona, correo, Contrasena);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var inicio = await persona.GetStringAsync("/");
        Assert.Contains("Tu rol (", inicio);
        Assert.Contains(rol, inicio);
        Assert.Contains("asignados", inicio);
        Assert.DoesNotContain("href=\"/Notificaciones\"", inicio);
        var bandeja = await persona.GetAsync("/Notificaciones");
        Assert.Equal(HttpStatusCode.Redirect, bandeja.StatusCode);
        Assert.Contains("/Account/AccessDenied", bandeja.Headers.Location!.OriginalString);

        // El rol ya tiene un usuario: la pantalla de roles no ofrece eliminarlo y un envío directo se rechaza.
        string rolId;
        await using (var contexto = db.CrearContexto())
        {
            rolId = (await contexto.Roles.AsNoTracking().SingleAsync(r => r.Name == rol)).Id;
        }

        var lista = await admin.GetStringAsync("/Roles");
        Assert.Contains("title=\"Lo tienen usuarios", lista);
        var eliminar = await FormulariosHttp.EnviarAsync(admin, "/Roles", $"/Roles/Eliminar/{rolId}", new Dictionary<string, string>());
        AssertRedireccion(eliminar, "/Roles");
        Assert.Contains("lo tienen 1 usuario", await admin.GetStringAsync("/Roles"));
    }

    [Fact]
    public async Task Los_usuarios_de_los_seis_roles_del_sistema_no_ven_el_aviso_de_rol_sin_modulos()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);

        var inicio = await admin.GetStringAsync("/");

        Assert.DoesNotContain("Tu rol (", inicio);
        Assert.Contains("href=\"/Notificaciones\"", inicio);
    }

    [Fact]
    public async Task Crear_un_usuario_con_un_rol_que_no_existe_sigue_rechazandose()
    {
        await using var fabrica = db.CrearFabrica();
        var (admin, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Administrador);
        var correo = UsuariosDePrueba.CorreoUnico();

        var respuesta = await FormulariosHttp.EnviarAsync(
            admin, "/Usuarios/Create", "/Usuarios/Create", new Dictionary<string, string>
            {
                ["NombreCompleto"] = "Persona Sin Rol",
                ["Correo"] = correo,
                ["Rol"] = "RolInventado",
                ["Contrasena"] = Contrasena,
                ["ConfirmarContrasena"] = Contrasena,
            });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Contains("Selecciona un rol v", await respuesta.Content.ReadAsStringAsync());
        await using var contexto = db.CrearContexto();
        Assert.False(await contexto.Users.AnyAsync(u => u.Email == correo));
    }

    // ---------- Descartar notificaciones ----------

    [Fact]
    public async Task Una_persona_descarta_una_notificacion_desde_su_bandeja_y_ya_no_la_ve_ni_la_cuenta()
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, usuario) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Farmacia);
        var mensajeConservado = $"Se queda {Guid.NewGuid():N}";
        var mensajeDescartado = $"Se descarta {Guid.NewGuid():N}";
        long idDescartada;
        await using (var contexto = db.CrearContexto())
        {
            var ahora = DateTime.Now;
            contexto.Notificaciones.Add(new Notificacion { UsuarioDestinoId = usuario.Id, Tipo = "TIPO_DE_PRUEBA", Mensaje = mensajeConservado, Fecha = ahora });
            var descartada = new Notificacion { UsuarioDestinoId = usuario.Id, Tipo = "TIPO_DE_PRUEBA", Mensaje = mensajeDescartado, Fecha = ahora.AddMinutes(1) };
            contexto.Notificaciones.Add(descartada);
            await contexto.SaveChangesAsync();
            idDescartada = descartada.Id;
        }

        var antes = await cliente.GetStringAsync("/Notificaciones");
        Assert.Contains(mensajeDescartado, antes);
        Assert.Contains("Descartar", antes);
        Assert.Contains("<span class=\"contador-menu\">2<span class=\"visually-hidden\"> sin leer</span></span>", await cliente.GetStringAsync("/"));

        var envio = await FormulariosHttp.EnviarAsync(cliente, "/Notificaciones", "/Notificaciones/Descartar", new Dictionary<string, string>
        {
            ["id"] = idDescartada.ToString(),
            ["soloSinLeer"] = "false",
            ["pagina"] = "1",
        });
        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);

        var despues = await cliente.GetStringAsync(envio.Headers.Location!.OriginalString);
        Assert.DoesNotContain(mensajeDescartado, despues);
        Assert.Contains(mensajeConservado, despues);
        Assert.Contains("<span class=\"contador-menu\">1<span class=\"visually-hidden\"> sin leer</span></span>", await cliente.GetStringAsync("/"));

        // La fila no se borra: queda marcada como descartada.
        await using var lectura = db.CrearContexto();
        Assert.True((await lectura.Notificaciones.AsNoTracking().SingleAsync(n => n.Id == idDescartada)).Descartada);
    }

    [Fact]
    public async Task Nadie_puede_descartar_la_notificacion_de_otra_persona()
    {
        await using var fabrica = db.CrearFabrica();
        var (ana, usuarioAna) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var (beto, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, Roles.Recepcion);
        var mensaje = $"Solo de Ana {Guid.NewGuid():N}";
        long id;
        await using (var contexto = db.CrearContexto())
        {
            var notificacion = new Notificacion { UsuarioDestinoId = usuarioAna.Id, Tipo = "TIPO_DE_PRUEBA", Mensaje = mensaje, Fecha = DateTime.Now };
            contexto.Notificaciones.Add(notificacion);
            await contexto.SaveChangesAsync();
            id = notificacion.Id;
        }

        var envio = await FormulariosHttp.EnviarAsync(beto, "/Notificaciones", "/Notificaciones/Descartar", new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
        });

        Assert.Equal(HttpStatusCode.Redirect, envio.StatusCode);
        Assert.Contains("no existe", await beto.GetStringAsync(envio.Headers.Location!.OriginalString));
        Assert.Contains(mensaje, await ana.GetStringAsync("/Notificaciones")); // la de Ana sigue ahí
    }
}
