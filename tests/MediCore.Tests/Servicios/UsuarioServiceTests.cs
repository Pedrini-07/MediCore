using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Usuarios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Servicios;

/// <summary>RF-02 y RF-03: crear, editar, activar y desactivar usuarios, con auditoría y sin dejar datos a medias.</summary>
public class UsuarioServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static NuevoUsuario DatosValidos(
        string? correo = null,
        string rol = Roles.Recepcion,
        string nombre = "Persona de prueba",
        string contrasena = UsuariosDePrueba.ContrasenaValida) =>
        new(nombre, correo ?? UsuariosDePrueba.CorreoUnico(), rol, contrasena);

    private static Task<ApplicationUser> CrearAdministradorAsync(MediCoreFactory fabrica) =>
        UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);

    // Las comprobaciones leen con un contexto nuevo para asegurarse de que lo guardado está de verdad en la base de datos.
    private async Task<ApplicationUser?> BuscarPorCorreoAsync(string correo)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Users.SingleOrDefaultAsync(u => u.Email == correo);
    }

    private async Task<List<string>> RolesDeAsync(string usuarioId)
    {
        await using var contexto = db.CrearContexto();
        return await (
                from ur in contexto.UserRoles
                join r in contexto.Roles on ur.RoleId equals r.Id
                where ur.UserId == usuarioId
                select r.Name!)
            .ToListAsync();
    }

    private async Task<List<string>> AccionesDeAuditoriaAsync(string usuarioId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria
            .Where(a => a.Entidad == "Usuario" && a.EntidadId == usuarioId)
            .OrderBy(a => a.Id)
            .Select(a => a.Accion)
            .ToListAsync();
    }

    [Fact]
    public async Task Crear_deja_al_usuario_activo_con_su_rol_y_su_contrasena_y_lo_audita_sin_guardar_la_contrasena()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos(rol: Roles.Medico, nombre: "  Ana   López ");

        var resultado = await servicio.CrearAsync(datos, admin.Id);

        Assert.True(resultado.Exito);
        var creado = await BuscarPorCorreoAsync(datos.Correo);
        Assert.NotNull(creado);
        Assert.True(creado.Activo);
        Assert.Equal("Ana López", creado.NombreCompleto);
        Assert.Equal(Roles.Medico, Assert.Single(await RolesDeAsync(creado.Id)));
        Assert.True(await userManager.CheckPasswordAsync(creado, datos.Contrasena));

        await using var lectura = db.CrearContexto();
        var registro = await lectura.RegistrosAuditoria.SingleAsync(
            a => a.Accion == AccionesAuditoria.UsuarioCreado && a.EntidadId == creado.Id);
        Assert.Equal(admin.Id, registro.UsuarioId);
        Assert.DoesNotContain(datos.Contrasena, registro.Detalle);
    }

    [Fact]
    public async Task Crear_con_un_correo_repetido_falla_sin_importar_las_mayusculas_y_no_deja_registros_extra()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var primero = DatosValidos();
        Assert.True((await servicio.CrearAsync(primero, admin.Id)).Exito);

        var repetido = await servicio.CrearAsync(primero with { Correo = primero.Correo.ToUpperInvariant() }, admin.Id);

        Assert.False(repetido.Exito);
        Assert.Contains("Ya existe un usuario", repetido.Error);
        await using var lectura = db.CrearContexto();
        Assert.Equal(1, await lectura.Users.CountAsync(u => u.Email == primero.Correo));
        Assert.Equal(1, await lectura.RegistrosAuditoria.CountAsync(
            a => a.Accion == AccionesAuditoria.UsuarioCreado && a.Detalle!.Contains(primero.Correo)));
    }

    [Theory]
    [InlineData("Ab1", "al menos 8")]
    [InlineData("abcdefg1", "mayúscula")]
    [InlineData("ABCDEFG1", "minúscula")]
    [InlineData("Abcdefgh", "número")]
    public async Task Crear_con_una_contrasena_debil_falla_con_mensaje_en_espanol_y_no_crea_al_usuario(
        string contrasena, string fragmentoDelMensaje)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos(contrasena: contrasena);

        var resultado = await servicio.CrearAsync(datos, admin.Id);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelMensaje, resultado.Error);
        Assert.Null(await BuscarPorCorreoAsync(datos.Correo));
    }

    [Fact]
    public async Task Crear_con_un_rol_inexistente_falla_y_no_crea_al_usuario()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos(rol: "Superusuario");

        var resultado = await servicio.CrearAsync(datos, admin.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("rol", resultado.Error);
        Assert.Null(await BuscarPorCorreoAsync(datos.Correo));
    }

    [Fact]
    public async Task Crear_sin_nombre_o_sin_correo_falla()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);

        var sinNombre = await servicio.CrearAsync(DatosValidos(nombre: "   "), admin.Id);
        var sinCorreo = await servicio.CrearAsync(DatosValidos() with { Correo = "  " }, admin.Id);

        Assert.False(sinNombre.Exito);
        Assert.Contains("nombre", sinNombre.Error);
        Assert.False(sinCorreo.Exito);
        Assert.Contains("correo", sinCorreo.Error);
    }

    [Fact]
    public async Task Editar_cambia_el_nombre_y_el_rol_y_audita_el_cambio_de_rol()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos(rol: Roles.Recepcion);
        await servicio.CrearAsync(datos, admin.Id);
        var usuario = (await BuscarPorCorreoAsync(datos.Correo))!;

        var resultado = await servicio.EditarAsync(new EdicionUsuario(usuario.Id, "  Nuevo   Nombre ", Roles.Enfermeria), admin.Id);

        Assert.True(resultado.Exito);
        var despues = (await BuscarPorCorreoAsync(datos.Correo))!;
        Assert.Equal("Nuevo Nombre", despues.NombreCompleto);
        Assert.Equal(Roles.Enfermeria, Assert.Single(await RolesDeAsync(usuario.Id))); // un solo rol: el anterior se quitó

        await using var lectura = db.CrearContexto();
        var registro = await lectura.RegistrosAuditoria.SingleAsync(
            a => a.Accion == AccionesAuditoria.UsuarioRolCambiado && a.EntidadId == usuario.Id);
        Assert.Equal(admin.Id, registro.UsuarioId);
        Assert.Contains(Roles.Recepcion, registro.Detalle);
        Assert.Contains(Roles.Enfermeria, registro.Detalle);
    }

    [Fact]
    public async Task Editar_solo_el_nombre_no_registra_cambio_de_rol_en_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos(rol: Roles.Farmacia);
        await servicio.CrearAsync(datos, admin.Id);
        var usuario = (await BuscarPorCorreoAsync(datos.Correo))!;

        var resultado = await servicio.EditarAsync(new EdicionUsuario(usuario.Id, "Otro Nombre", Roles.Farmacia), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Equal("Otro Nombre", (await BuscarPorCorreoAsync(datos.Correo))!.NombreCompleto);
        Assert.Equal(Roles.Farmacia, Assert.Single(await RolesDeAsync(usuario.Id)));
        Assert.Equal(new[] { AccionesAuditoria.UsuarioCreado }, (await AccionesDeAuditoriaAsync(usuario.Id)).ToArray());
    }

    [Fact]
    public async Task Nadie_puede_cambiar_su_propio_rol_pero_si_su_nombre()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);

        var cambioDeRol = await servicio.EditarAsync(new EdicionUsuario(admin.Id, "Nombre", Roles.Recepcion), admin.Id);
        var cambioDeNombre = await servicio.EditarAsync(new EdicionUsuario(admin.Id, "Nombre Nuevo", Roles.Administrador), admin.Id);

        Assert.False(cambioDeRol.Exito);
        Assert.Contains("propio rol", cambioDeRol.Error);
        Assert.Equal(Roles.Administrador, Assert.Single(await RolesDeAsync(admin.Id)));
        Assert.True(cambioDeNombre.Exito);
    }

    [Fact]
    public async Task Editar_rechaza_un_rol_invalido_y_un_usuario_inexistente()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos();
        await servicio.CrearAsync(datos, admin.Id);
        var usuario = (await BuscarPorCorreoAsync(datos.Correo))!;

        var rolInvalido = await servicio.EditarAsync(new EdicionUsuario(usuario.Id, "Nombre", "Superusuario"), admin.Id);
        var inexistente = await servicio.EditarAsync(new EdicionUsuario(Guid.NewGuid().ToString(), "Nombre", Roles.Medico), admin.Id);

        Assert.False(rolInvalido.Exito);
        Assert.Equal(Roles.Recepcion, Assert.Single(await RolesDeAsync(usuario.Id)));
        Assert.False(inexistente.Exito);
        Assert.Contains("no existe", inexistente.Error);
    }

    [Fact]
    public async Task Desactivar_marca_al_usuario_inactivo_cambia_su_sello_de_seguridad_y_lo_audita()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos();
        await servicio.CrearAsync(datos, admin.Id);
        var antes = (await BuscarPorCorreoAsync(datos.Correo))!;

        var resultado = await servicio.CambiarEstadoAsync(antes.Id, false, admin.Id);

        Assert.True(resultado.Exito);
        var despues = (await BuscarPorCorreoAsync(datos.Correo))!;
        Assert.False(despues.Activo);
        // El sello de seguridad es lo que permite cerrar las sesiones que ya estaban abiertas.
        Assert.NotEqual(antes.SecurityStamp, despues.SecurityStamp);
        Assert.Equal(
            new[] { AccionesAuditoria.UsuarioCreado, AccionesAuditoria.UsuarioDesactivado },
            (await AccionesDeAuditoriaAsync(antes.Id)).ToArray());
    }

    [Fact]
    public async Task Reactivar_vuelve_a_dejar_al_usuario_activo_y_repetir_el_cambio_no_duplica_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var datos = DatosValidos();
        await servicio.CrearAsync(datos, admin.Id);
        var usuario = (await BuscarPorCorreoAsync(datos.Correo))!;

        await servicio.CambiarEstadoAsync(usuario.Id, false, admin.Id);
        await servicio.CambiarEstadoAsync(usuario.Id, false, admin.Id); // repetido: no debe auditarse otra vez
        var reactivacion = await servicio.CambiarEstadoAsync(usuario.Id, true, admin.Id);

        Assert.True(reactivacion.Exito);
        Assert.True((await BuscarPorCorreoAsync(datos.Correo))!.Activo);
        Assert.Equal(
            new[] { AccionesAuditoria.UsuarioCreado, AccionesAuditoria.UsuarioDesactivado, AccionesAuditoria.UsuarioActivado },
            (await AccionesDeAuditoriaAsync(usuario.Id)).ToArray());
    }

    [Fact]
    public async Task Nadie_puede_desactivarse_a_si_mismo()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);

        var resultado = await servicio.CambiarEstadoAsync(admin.Id, false, admin.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("propia cuenta", resultado.Error);
        Assert.True((await BuscarPorCorreoAsync(admin.Email!))!.Activo);
    }

    [Fact]
    public async Task Cambiar_el_estado_de_un_usuario_inexistente_o_sin_id_falla_con_mensaje()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);

        var inexistente = await servicio.CambiarEstadoAsync(Guid.NewGuid().ToString(), false, admin.Id);
        var sinId = await servicio.CambiarEstadoAsync(null, false, admin.Id);

        Assert.False(inexistente.Exito);
        Assert.False(sinId.Exito);
        Assert.Contains("no existe", sinId.Error);
        Assert.Null(await servicio.ObtenerAsync(null));
    }

    [Fact]
    public async Task Listar_muestra_el_rol_de_cada_usuario_y_filtra_por_nombre_o_correo()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var marca = Guid.NewGuid().ToString("N");
        await servicio.CrearAsync(DatosValidos(nombre: $"Alicia {marca}", rol: Roles.Medico), admin.Id);
        await servicio.CrearAsync(DatosValidos(nombre: $"Beto {marca}", rol: Roles.Farmacia), admin.Id);
        var correoDeCarla = $"carla-{marca}@medicore.test";
        await servicio.CrearAsync(DatosValidos(correo: correoDeCarla, nombre: "Carla Sin Marca", rol: Roles.Direccion), admin.Id);

        var porNombre = await servicio.ListarAsync(marca, 1);
        var porCorreo = await servicio.ListarAsync($"carla-{marca}", 1);

        // Ordenados por nombre y cada uno con su rol (la consulta de roles se hace aparte, así que se comprueba que cuadre).
        Assert.Equal(3, porNombre.Total);
        Assert.Equal(new[] { "Alicia", "Beto", "Carla" }, porNombre.Elementos.Select(u => u.NombreCompleto.Split(' ')[0]).ToArray());
        Assert.Equal(new[] { Roles.Medico, Roles.Farmacia, Roles.Direccion }, porNombre.Elementos.Select(u => u.Rol).ToArray());
        Assert.All(porNombre.Elementos, u => Assert.True(u.Activo));

        var carla = Assert.Single(porCorreo.Elementos);
        Assert.Equal(correoDeCarla, carla.Correo);
        Assert.Equal(Roles.Direccion, carla.Rol);

        var obtenido = await servicio.ObtenerAsync(carla.Id);
        Assert.Equal(carla, obtenido);
    }

    [Fact]
    public async Task No_se_puede_cambiar_el_rol_de_un_usuario_vinculado_a_un_medico_pero_si_su_nombre()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (medico, _) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);

        var cambioDeRol = await servicio.EditarAsync(new EdicionUsuario(medico.Id, "Nombre Nuevo", Roles.Recepcion), admin.Id);

        Assert.False(cambioDeRol.Exito);
        Assert.Contains("vinculado a un médico", cambioDeRol.Error);
        Assert.Equal(Roles.Medico, Assert.Single(await RolesDeAsync(medico.Id)));
        // Un rechazo no deja cambios a medias: ni siquiera el nombre se guardó.
        Assert.Equal("Médico de prueba", (await BuscarPorCorreoAsync(medico.Email!))!.NombreCompleto);

        var soloNombre = await servicio.EditarAsync(new EdicionUsuario(medico.Id, "Nombre Nuevo", Roles.Medico), admin.Id);

        Assert.True(soloNombre.Exito);
        Assert.Equal("Nombre Nuevo", (await BuscarPorCorreoAsync(medico.Email!))!.NombreCompleto);
        Assert.Equal(Roles.Medico, Assert.Single(await RolesDeAsync(medico.Id)));
    }

    [Fact]
    public async Task El_rol_de_un_usuario_con_rol_Medico_que_aun_no_tiene_perfil_si_se_puede_cambiar()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IUsuarioService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var sinPerfil = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        var resultado = await servicio.EditarAsync(new EdicionUsuario(sinPerfil.Id, "Ya no es médico", Roles.Recepcion), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Equal(Roles.Recepcion, Assert.Single(await RolesDeAsync(sinPerfil.Id)));
    }
}
