using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Data.Seed;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Usuarios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-49: administración de roles. Se pueden agregar, renombrar y eliminar roles PERSONALIZADOS; los seis roles de la matriz de permisos
/// (RN-07) están protegidos porque el código decide qué puede hacer cada uno por su nombre. Los nombres no se repiten (sin distinguir
/// acentos ni mayúsculas), un rol con usuarios no se elimina y todo queda auditado sin dejar nada a medias (RNF-05).
/// </summary>
public class RolServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    /// <summary>Un nombre distinto en cada llamada ("Rol" y 32 caracteres): válido y fácil de buscar solo en lo de una prueba.</summary>
    private static string NombreUnico() => $"Rol{Guid.NewGuid():N}";

    /// <summary>Arranca la aplicación en memoria con roles del sistema sembrados y entrega el servicio ya listo.</summary>
    private static async Task<IServiceScope> PrepararAsync(MediCoreFactory fabrica)
    {
        var alcance = fabrica.Services.CreateScope();
        await IdentitySeeder.SembrarRolesAsync(alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());
        return alcance;
    }

    private static IRolService Servicio(IServiceScope alcance) => alcance.ServiceProvider.GetRequiredService<IRolService>();

    private async Task<IdentityRole?> BuscarRolAsync(string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Name == nombre);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId).OrderBy(a => a.Id).ToListAsync();
    }

    /// <summary>Crea el rol por el servicio y devuelve su Id (falla la prueba si no se pudo crear).</summary>
    private async Task<string> CrearRolAsync(IRolService servicio, string actorId, string? nombre = null)
    {
        nombre ??= NombreUnico();
        var resultado = await servicio.CrearAsync(nombre, actorId);
        Assert.True(resultado.Exito, resultado.Error);
        return (await BuscarRolAsync(nombre))!.Id;
    }

    // ---------- Consultar ----------

    [Fact]
    public async Task Listar_muestra_primero_los_seis_roles_del_sistema_en_su_orden_y_despues_los_personalizados_por_nombre()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var marca = Guid.NewGuid().ToString("N")[..8];
        await servicio.CrearAsync($"Zeta {marca}", actor);
        await servicio.CrearAsync($"Alfa {marca}", actor);

        var roles = await servicio.ListarAsync();

        Assert.Equal(Roles.Todos.ToArray(), roles.Take(6).Select(r => r.Nombre).ToArray());
        Assert.All(roles.Take(6), r => Assert.True(r.EsDelSistema));
        var personalizados = roles.Skip(6).Where(r => r.Nombre.EndsWith(marca)).Select(r => r.Nombre).ToArray();
        Assert.Equal(new[] { $"Alfa {marca}", $"Zeta {marca}" }, personalizados);
        Assert.All(roles.Skip(6), r => Assert.False(r.EsDelSistema));
    }

    [Fact]
    public async Task Listar_cuenta_los_usuarios_de_cada_rol_y_ListarNombres_incluye_los_personalizados()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        await CrearRolAsync(servicio, actor, nombre);
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), nombre);
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), nombre);

        var roles = await servicio.ListarAsync();
        var nombres = await servicio.ListarNombresAsync();

        Assert.Equal(2, roles.Single(r => r.Nombre == nombre).Usuarios);
        Assert.Contains(nombre, nombres);
        Assert.Equal(Roles.Todos.ToArray(), nombres.Take(6).ToArray());
    }

    [Fact]
    public async Task Obtener_devuelve_el_rol_y_nulo_si_no_existe_o_no_hay_id()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var medico = await BuscarRolAsync(Roles.Medico);

        var encontrado = await servicio.ObtenerAsync(medico!.Id);

        Assert.Equal(Roles.Medico, encontrado!.Nombre);
        Assert.Equal("Médico", encontrado.NombreVisible);
        Assert.True(encontrado.EsDelSistema);
        Assert.Null(await servicio.ObtenerAsync("no-existe"));
        Assert.Null(await servicio.ObtenerAsync(null));
        Assert.Null(await servicio.ObtenerAsync("   "));
    }

    // ---------- Crear ----------

    [Fact]
    public async Task Crear_guarda_el_rol_con_el_nombre_limpio_y_lo_audita()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var marca = Guid.NewGuid().ToString("N")[..8];

        var resultado = await Servicio(alcance).CrearAsync($"   Trabajo   Social {marca}  ", actor);

        Assert.True(resultado.Exito, resultado.Error);
        var rol = await BuscarRolAsync($"Trabajo Social {marca}");
        Assert.NotNull(rol);
        var registro = Assert.Single(await AuditoriasAsync(actor));
        Assert.Equal(AccionesAuditoria.RolCreado, registro.Accion);
        Assert.Equal("Rol", registro.Entidad);
        Assert.Equal(rol.Id, registro.EntidadId);
        Assert.Equal($"Trabajo Social {marca}", registro.Detalle);
    }

    [Theory]
    [InlineData("", "Ingresa el nombre del rol.")]
    [InlineData("    ", "Ingresa el nombre del rol.")]
    [InlineData("Rol,Otro", "letras, números")]
    [InlineData("-Empieza con guion", "letras, números")]
    [InlineData("Rol<script>", "letras, números")]
    [InlineData("Rol/Admin", "letras, números")]
    public async Task Crear_rechaza_nombres_vacios_o_con_caracteres_no_permitidos(string nombre, string fragmentoDelError)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        var resultado = await Servicio(alcance).CrearAsync(nombre, actor);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelError, resultado.Error);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_demasiado_largo_y_acepta_uno_justo_en_el_limite()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var limite = $"R{Guid.NewGuid():N}{new string('x', 17)}"; // 1 + 32 + 17 = 50

        var rechazado = await Servicio(alcance).CrearAsync(new string('A', 51), actor);
        var aceptado = await Servicio(alcance).CrearAsync(limite, actor);

        Assert.Equal(50, limite.Length);
        Assert.False(rechazado.Exito);
        Assert.Contains("50 caracteres", rechazado.Error);
        Assert.True(aceptado.Exito, aceptado.Error);
    }

    [Theory]
    [InlineData("Médico")]
    [InlineData("MEDICO")]
    [InlineData("medico")]
    [InlineData("Enfermería")]
    [InlineData("  recepción ")]
    [InlineData("administrador")]
    [InlineData("Dirección")]
    public async Task Crear_rechaza_un_nombre_que_se_vea_igual_que_un_rol_del_sistema(string nombre)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        var resultado = await Servicio(alcance).CrearAsync(nombre, actor);

        Assert.False(resultado.Exito);
        Assert.Contains("Ya existe un rol con ese nombre", resultado.Error);
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_repetido_sin_distinguir_acentos_ni_mayusculas()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var marca = Guid.NewGuid().ToString("N")[..8];
        var servicio = Servicio(alcance);
        await CrearRolAsync(servicio, actor, $"Psicología {marca}");

        var repetido = await servicio.CrearAsync($"PSICOLOGIA {marca}", actor);

        Assert.False(repetido.Exito);
        Assert.Contains("Ya existe un rol con ese nombre", repetido.Error);
        Assert.Single(await AuditoriasAsync(actor)); // solo el primero
    }

    // ---------- Renombrar ----------

    [Fact]
    public async Task Renombrar_cambia_el_nombre_conserva_a_sus_usuarios_y_lo_audita()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var original = NombreUnico();
        var nuevo = NombreUnico();
        var id = await CrearRolAsync(servicio, actor, original);
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), original);

        var resultado = await servicio.RenombrarAsync(id, $"  {nuevo} ", actor);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Null(await BuscarRolAsync(original));
        Assert.Equal(id, (await BuscarRolAsync(nuevo))!.Id);

        // El usuario sigue teniendo el mismo rol (la relación es por Id), ahora con el nombre nuevo.
        await using var contexto = db.CrearContexto();
        var rolesDelUsuario = await (
                from ur in contexto.UserRoles
                join r in contexto.Roles on ur.RoleId equals r.Id
                where ur.UserId == usuario.Id
                select r.Name)
            .ToListAsync();
        Assert.Equal(new[] { nuevo }, rolesDelUsuario);

        var registros = await AuditoriasAsync(actor);
        var renombrado = Assert.Single(registros, a => a.Accion == AccionesAuditoria.RolRenombrado);
        Assert.Equal($"de {original} a {nuevo}", renombrado.Detalle);
    }

    [Fact]
    public async Task Renombrar_con_el_mismo_nombre_no_es_un_error_pero_no_ensucia_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        var id = await CrearRolAsync(servicio, actor, nombre);

        var resultado = await servicio.RenombrarAsync(id, $" {nombre} ", actor);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.DoesNotContain(await AuditoriasAsync(actor), a => a.Accion == AccionesAuditoria.RolRenombrado);
    }

    [Fact]
    public async Task Renombrar_permite_cambiar_solo_los_acentos_o_las_mayusculas_del_propio_rol()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var marca = Guid.NewGuid().ToString("N")[..8];
        var id = await CrearRolAsync(servicio, actor, $"Nutricion {marca}");

        var resultado = await servicio.RenombrarAsync(id, $"Nutrición {marca}", actor);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.NotNull(await BuscarRolAsync($"Nutrición {marca}"));
    }

    [Fact]
    public async Task Renombrar_rechaza_el_nombre_de_otro_rol_y_los_nombres_invalidos()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var uno = await CrearRolAsync(servicio, actor);
        var otro = NombreUnico();
        await CrearRolAsync(servicio, actor, otro);

        var repetido = await servicio.RenombrarAsync(uno, otro.ToUpperInvariant(), actor);
        var delSistema = await servicio.RenombrarAsync(uno, "Médico", actor);
        var vacio = await servicio.RenombrarAsync(uno, "  ", actor);
        var raro = await servicio.RenombrarAsync(uno, "a,b", actor);

        Assert.Contains("Ya existe un rol con ese nombre", repetido.Error);
        Assert.Contains("Ya existe un rol con ese nombre", delSistema.Error);
        Assert.Equal("Ingresa el nombre del rol.", vacio.Error);
        Assert.Contains("letras, números", raro.Error);
    }

    [Fact]
    public async Task Los_seis_roles_del_sistema_no_se_pueden_renombrar()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        foreach (var nombre in Roles.Todos)
        {
            var rol = await BuscarRolAsync(nombre);
            var resultado = await servicio.RenombrarAsync(rol!.Id, NombreUnico(), actor);

            Assert.False(resultado.Exito, nombre);
            Assert.Contains("RN-07", resultado.Error);
            Assert.NotNull(await BuscarRolAsync(nombre)); // el nombre original sigue ahí
        }

        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Renombrar_o_eliminar_un_rol_que_no_existe_lo_dice()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        Assert.Equal("El rol no existe.", (await servicio.RenombrarAsync("no-existe", "Algo", actor)).Error);
        Assert.Equal("El rol no existe.", (await servicio.RenombrarAsync(null, "Algo", actor)).Error);
        Assert.Equal("El rol no existe.", (await servicio.EliminarAsync("no-existe", actor)).Error);
        Assert.Equal("El rol no existe.", (await servicio.EliminarAsync(null, actor)).Error);
    }

    // ---------- Eliminar ----------

    [Fact]
    public async Task Eliminar_un_rol_sin_usuarios_lo_borra_y_lo_audita()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        var id = await CrearRolAsync(servicio, actor, nombre);

        var resultado = await servicio.EliminarAsync(id, actor);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Null(await BuscarRolAsync(nombre));
        var eliminado = Assert.Single(await AuditoriasAsync(actor), a => a.Accion == AccionesAuditoria.RolEliminado);
        Assert.Equal(id, eliminado.EntidadId);
        Assert.Equal(nombre, eliminado.Detalle);
    }

    [Fact]
    public async Task No_se_puede_eliminar_un_rol_que_tienen_usuarios()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        var id = await CrearRolAsync(servicio, actor, nombre);
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), nombre);
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), nombre);

        var resultado = await servicio.EliminarAsync(id, actor);

        Assert.False(resultado.Exito);
        Assert.Contains("lo tienen 2 usuarios", resultado.Error);
        Assert.NotNull(await BuscarRolAsync(nombre));
        Assert.DoesNotContain(await AuditoriasAsync(actor), a => a.Accion == AccionesAuditoria.RolEliminado);
    }

    [Fact]
    public async Task Los_seis_roles_del_sistema_no_se_pueden_eliminar()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var servicio = Servicio(alcance);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        foreach (var nombre in Roles.Todos)
        {
            var rol = await BuscarRolAsync(nombre);
            var resultado = await servicio.EliminarAsync(rol!.Id, actor);

            Assert.False(resultado.Exito, nombre);
            Assert.Contains("RN-07", resultado.Error);
            Assert.NotNull(await BuscarRolAsync(nombre));
        }
    }

    // ---------- Nada a medias (RNF-05) ----------

    [Fact]
    public async Task Si_la_auditoria_falla_al_crear_el_rol_no_se_guarda()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        var servicio = new RolService(
            alcance.ServiceProvider.GetRequiredService<AppDbContext>(),
            alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
            new AuditoriaQueFalla());

        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CrearAsync(nombre, actor));

        Assert.Null(await BuscarRolAsync(nombre));
    }

    [Fact]
    public async Task Si_la_auditoria_falla_al_renombrar_o_eliminar_el_rol_queda_como_estaba()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = await PrepararAsync(fabrica);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var nombre = NombreUnico();
        var id = await CrearRolAsync(Servicio(alcance), actor, nombre);

        // Cada intento usa su propio alcance: el contexto del intento anterior queda con cambios sin guardar que no importan aquí.
        foreach (var accion in new Func<RolService, Task>[]
                 {
                     s => s.RenombrarAsync(id, NombreUnico(), actor),
                     s => s.EliminarAsync(id, actor),
                 })
        {
            using var intento = fabrica.Services.CreateScope();
            var servicio = new RolService(
                intento.ServiceProvider.GetRequiredService<AppDbContext>(),
                intento.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
                new AuditoriaQueFalla());

            await Assert.ThrowsAsync<InvalidOperationException>(() => accion(servicio));
        }

        Assert.Equal(id, (await BuscarRolAsync(nombre))!.Id);
    }
}

/// <summary>
/// El tope de roles personalizados vive aparte, con su propia base de datos: llena la lista hasta el máximo y eso estorbaría a las demás
/// pruebas de roles si compartieran base. Ojo: xUnit crea una base por CLASE, no por prueba; por eso esta clase tiene una sola prueba
/// (la que llena la lista); la que necesita la lista sin roles personalizados está en <see cref="RolServiceTopeConSoloRolesDelSistemaTests"/>.
/// </summary>
public class RolServiceLimiteTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task No_se_pueden_crear_mas_de_veinte_roles_personalizados_hasta_eliminar_alguno()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        await IdentitySeeder.SembrarRolesAsync(alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());
        var servicio = alcance.ServiceProvider.GetRequiredService<IRolService>();
        var actor = await CitasDePrueba.CrearActorAsync(db);

        for (var i = 1; i <= RolService.MaximoDeRolesPersonalizados; i++)
        {
            var resultado = await servicio.CrearAsync($"Personalizado {i}", actor);
            Assert.True(resultado.Exito, $"el rol {i} debía poder crearse: {resultado.Error}");
        }

        var demasiados = await servicio.CrearAsync("Uno de más", actor);

        Assert.False(demasiados.Exito);
        Assert.Contains($"máximo de {RolService.MaximoDeRolesPersonalizados} roles personalizados", demasiados.Error);

        // Al eliminar uno, vuelve a haber lugar.
        var uno = (await servicio.ListarAsync()).First(r => r.Nombre == "Personalizado 1");
        Assert.True((await servicio.EliminarAsync(uno.Id, actor)).Exito);
        Assert.True((await servicio.CrearAsync("Uno de más", actor)).Exito);
    }
}

/// <summary>
/// Con solo los seis roles del sistema en la base, el primer rol personalizado debe poder crearse: esos seis no cuentan para el tope.
/// Va en su propia clase (y por tanto en su propia base de datos) para que no la afecte la prueba que llena la lista hasta el máximo.
/// </summary>
public class RolServiceTopeConSoloRolesDelSistemaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Los_seis_roles_del_sistema_no_cuentan_para_el_tope()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        await IdentitySeeder.SembrarRolesAsync(alcance.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());
        var servicio = alcance.ServiceProvider.GetRequiredService<IRolService>();
        var actor = await CitasDePrueba.CrearActorAsync(db);

        // Punto de partida: solo existen los seis del sistema.
        var inicial = await servicio.ListarAsync();
        Assert.Equal(Roles.Todos.Count, inicial.Count);
        Assert.All(inicial, r => Assert.True(r.EsDelSistema));

        var resultado = await servicio.CrearAsync("Primer personalizado", actor);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Contains(await servicio.ListarAsync(), r => r.Nombre == "Primer personalizado" && !r.EsDelSistema);
    }
}
