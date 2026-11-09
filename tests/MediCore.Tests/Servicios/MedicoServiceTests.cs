using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Medicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Servicios;

/// <summary>RF-05: registrar médicos con sus especialidades y vincularlos a un usuario (único), con baja lógica y auditoría.</summary>
public class MedicoServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static Task<ApplicationUser> CrearAdministradorAsync(MediCoreFactory fabrica) =>
        UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);

    private async Task<List<string>> AccionesDeAuditoriaAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria
            .Where(a => a.Entidad == "Medico" && a.EntidadId == medicoId.ToString())
            .OrderBy(a => a.Id)
            .Select(a => a.Accion)
            .ToListAsync();
    }

    private async Task<int[]> IdsDeEspecialidadesAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.MedicoEspecialidades
            .Where(me => me.MedicoId == medicoId)
            .OrderBy(me => me.EspecialidadId)
            .Select(me => me.EspecialidadId)
            .ToArrayAsync();
    }

    private async Task QuitarTodasLasEspecialidadesDirectoAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        await contexto.MedicoEspecialidades.Where(me => me.MedicoId == medicoId).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Crear_vincula_a_un_usuario_con_rol_Medico_con_varias_especialidades_y_lo_audita()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var marca = Guid.NewGuid().ToString("N");
        var cardiologia = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Cardio {marca}");
        var interna = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Interna {marca}");
        var usuario = await UsuariosDePrueba.CrearAsync(
            fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, nombre: "Dra. Prueba");

        var resultado = await servicio.CrearAsync(new NuevoMedico(usuario.Id, new[] { interna, cardiologia }), admin.Id);

        Assert.True(resultado.Exito);
        await using var lectura = db.CrearContexto();
        var medico = await lectura.Medicos.SingleAsync(m => m.UsuarioId == usuario.Id);
        Assert.True(medico.Activo);
        Assert.Equal(new[] { cardiologia, interna }.Order().ToArray(), await IdsDeEspecialidadesAsync(medico.Id));

        var registro = await lectura.RegistrosAuditoria.SingleAsync(
            a => a.Accion == AccionesAuditoria.MedicoCreado && a.EntidadId == medico.Id.ToString());
        Assert.Equal(admin.Id, registro.UsuarioId);
        Assert.Contains("Dra. Prueba", registro.Detalle);
        Assert.Contains($"Cardio {marca}", registro.Detalle);
        Assert.Contains($"Interna {marca}", registro.Detalle);
    }

    [Fact]
    public async Task Crear_ignora_especialidades_repetidas_en_la_seleccion()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        var resultado = await servicio.CrearAsync(
            new NuevoMedico(usuario.Id, new[] { especialidadId, especialidadId }), admin.Id);

        Assert.True(resultado.Exito);
        await using var lectura = db.CrearContexto();
        var medicoId = await lectura.Medicos.Where(m => m.UsuarioId == usuario.Id).Select(m => m.Id).SingleAsync();
        Assert.Equal(new[] { especialidadId }, await IdsDeEspecialidadesAsync(medicoId));
    }

    [Fact]
    public async Task Crear_rechaza_usuarios_que_no_pueden_ser_medicos()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidades = new[] { await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services) };
        var sinRolMedico = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Recepcion);
        var desactivado = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, activo: false);
        var (yaEsMedico, _) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidades[0]);

        var rolIncorrecto = await servicio.CrearAsync(new NuevoMedico(sinRolMedico.Id, especialidades), admin.Id);
        var cuentaDesactivada = await servicio.CrearAsync(new NuevoMedico(desactivado.Id, especialidades), admin.Id);
        var repetido = await servicio.CrearAsync(new NuevoMedico(yaEsMedico.Id, especialidades), admin.Id);
        var inexistente = await servicio.CrearAsync(new NuevoMedico(Guid.NewGuid().ToString(), especialidades), admin.Id);
        var sinUsuario = await servicio.CrearAsync(new NuevoMedico("  ", especialidades), admin.Id);

        Assert.Contains("rol de Médico", rolIncorrecto.Error);
        Assert.Contains("desactivado", cuentaDesactivada.Error);
        Assert.Contains("ya tiene un perfil", repetido.Error);
        Assert.Contains("no existe", inexistente.Error);
        Assert.Contains("no existe", sinUsuario.Error);
        Assert.False(rolIncorrecto.Exito || cuentaDesactivada.Exito || repetido.Exito || inexistente.Exito || sinUsuario.Exito);

        await using var lectura = db.CrearContexto();
        Assert.Equal(0, await lectura.Medicos.CountAsync(m => m.UsuarioId == sinRolMedico.Id || m.UsuarioId == desactivado.Id));
        Assert.Equal(1, await lectura.Medicos.CountAsync(m => m.UsuarioId == yaEsMedico.Id));
    }

    [Fact]
    public async Task Crear_rechaza_una_seleccion_vacia_y_especialidades_inexistentes_o_desactivadas_sin_crear_nada()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var activa = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var inactiva = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, activa: false);
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        var vacia = await servicio.CrearAsync(new NuevoMedico(usuario.Id, Array.Empty<int>()), admin.Id);
        var soloInactiva = await servicio.CrearAsync(new NuevoMedico(usuario.Id, new[] { inactiva }), admin.Id);
        var mezcla = await servicio.CrearAsync(new NuevoMedico(usuario.Id, new[] { activa, inactiva }), admin.Id);
        var inexistente = await servicio.CrearAsync(new NuevoMedico(usuario.Id, new[] { activa, int.MaxValue }), admin.Id);

        Assert.False(vacia.Exito);
        Assert.Contains("al menos una especialidad", vacia.Error);
        Assert.False(soloInactiva.Exito);
        Assert.Contains("desactivada", soloInactiva.Error);
        Assert.False(mezcla.Exito); // una sola especialidad inválida rechaza todo el registro
        Assert.Contains("desactivada", mezcla.Error);
        Assert.False(inexistente.Exito);
        Assert.Contains("no existe", inexistente.Error);
        await using var lectura = db.CrearContexto();
        Assert.False(await lectura.Medicos.AnyAsync(m => m.UsuarioId == usuario.Id));
    }

    [Fact]
    public async Task La_base_de_datos_impide_dos_perfiles_de_medico_para_el_mismo_usuario()
    {
        // Segunda línea de defensa: se guarda directo con el DbContext, sin pasar por el servicio.
        await using var fabrica = db.CrearFabrica();
        var usuario = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico);

        await using var contexto = db.CrearContexto();
        contexto.Medicos.Add(new Medico { UsuarioId = usuario.Id });
        contexto.Medicos.Add(new Medico { UsuarioId = usuario.Id });

        await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }

    [Fact]
    public async Task La_base_de_datos_impide_asignar_dos_veces_la_misma_especialidad_al_mismo_medico()
    {
        // Se usan dos contextos para que EF no lo detecte en memoria y sea la clave primaria de la tabla quien lo rechace.
        await using var fabrica = db.CrearFabrica();
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);

        await using var contexto = db.CrearContexto();
        contexto.MedicoEspecialidades.Add(new MedicoEspecialidad { MedicoId = medicoId, EspecialidadId = especialidadId });

        await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }

    [Fact]
    public async Task Los_usuarios_disponibles_son_los_activos_con_rol_Medico_que_todavia_no_tienen_perfil()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var marca = Guid.NewGuid().ToString("N");
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var disponible = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, nombre: $"Disponible {marca}");
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Medico, activo: false, nombre: $"Desactivado {marca}");
        await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Recepcion, nombre: $"Recepcion {marca}");
        // Un médico dado de baja sigue teniendo perfil, así que su usuario NO está disponible (se reactiva o se edita).
        await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre: $"Ya medico {marca}");
        await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, nombre: $"De baja {marca}", activo: false);

        var lista = await servicio.ListarUsuariosDisponiblesAsync();

        var delTest = lista.Where(u => u.Nombre.Contains(marca)).ToList();
        var unico = Assert.Single(delTest);
        Assert.Equal(disponible.Id, unico.Id);
        Assert.Equal(disponible.Email, unico.Correo);
    }

    [Fact]
    public async Task Cambiar_las_especialidades_agrega_y_quita_y_queda_en_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var marca = Guid.NewGuid().ToString("N");
        var cardiologia = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Cardio {marca}");
        var interna = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Interna {marca}");
        var pediatria = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Pedia {marca}");
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(
            fabrica.Services, cardiologia, otrasEspecialidades: new[] { interna });

        // Tenía Cardio e Interna; queda con Interna y Pedia.
        var resultado = await servicio.CambiarEspecialidadesAsync(
            new EdicionMedico(medicoId, new[] { interna, pediatria }), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Equal(new[] { interna, pediatria }.Order().ToArray(), await IdsDeEspecialidadesAsync(medicoId));
        await using var lectura = db.CrearContexto();
        var registro = await lectura.RegistrosAuditoria.SingleAsync(
            a => a.Accion == AccionesAuditoria.MedicoEspecialidadesCambiadas && a.EntidadId == medicoId.ToString());
        Assert.Equal(admin.Id, registro.UsuarioId);
        Assert.Contains($"agregó Pedia {marca}", registro.Detalle);
        Assert.Contains($"quitó Cardio {marca}", registro.Detalle);
        Assert.DoesNotContain($"Interna {marca}", registro.Detalle); // la que se conserva no es un cambio
    }

    [Fact]
    public async Task Un_medico_puede_ganar_una_segunda_especialidad_sin_perder_la_primera()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var primera = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var segunda = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, primera);

        var resultado = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { primera, segunda }), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Equal(new[] { primera, segunda }.Order().ToArray(), await IdsDeEspecialidadesAsync(medicoId));
        Assert.Equal(2, (await servicio.ObtenerAsync(medicoId))!.Especialidades.Count);
    }

    [Fact]
    public async Task Cambiar_las_especialidades_rechaza_dejar_al_medico_sin_ninguna_y_destinos_invalidos()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var original = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var inactiva = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, activa: false);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, original);

        var sinNinguna = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, Array.Empty<int>()), admin.Id);
        var agregaInactiva = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { original, inactiva }), admin.Id);
        var agregaInexistente = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { original, int.MaxValue }), admin.Id);
        var medicoInexistente = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(int.MaxValue, new[] { original }), admin.Id);

        Assert.False(sinNinguna.Exito);
        Assert.Contains("al menos una especialidad", sinNinguna.Error);
        Assert.False(agregaInactiva.Exito);
        Assert.Contains("desactivada", agregaInactiva.Error);
        Assert.False(agregaInexistente.Exito);
        Assert.Contains("no existe", agregaInexistente.Error);
        Assert.False(medicoInexistente.Exito);
        Assert.Contains("médico no existe", medicoInexistente.Error);
        // Ningún intento fallido deja cambios ni auditoría.
        Assert.Equal(new[] { original }, await IdsDeEspecialidadesAsync(medicoId));
        Assert.Empty(await AccionesDeAuditoriaAsync(medicoId));
    }

    [Fact]
    public async Task Elegir_exactamente_las_mismas_especialidades_no_es_un_error_ni_ensucia_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var a = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var b = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, a, otrasEspecialidades: new[] { b });

        var resultado = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { b, a }), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Empty(await AccionesDeAuditoriaAsync(medicoId));
    }

    [Fact]
    public async Task Al_editar_se_conserva_una_especialidad_desactivada_que_el_medico_ya_tenia()
    {
        // Un médico dado de baja puede conservar una especialidad que luego se desactivó. Al editarlo, esa no se revalida:
        // solo deben estar activas las que se AGREGAN.
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var desactivada = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, activa: false);
        var nueva = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, desactivada, activo: false);

        var resultado = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { desactivada, nueva }), admin.Id);

        Assert.True(resultado.Exito);
        Assert.Equal(new[] { desactivada, nueva }.Order().ToArray(), await IdsDeEspecialidadesAsync(medicoId));
    }

    [Fact]
    public async Task Dar_de_baja_y_reactivar_cambian_el_estado_y_repetir_el_cambio_no_duplica_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);

        Assert.True((await servicio.CambiarEstadoAsync(medicoId, false, admin.Id)).Exito);
        Assert.False((await servicio.ObtenerAsync(medicoId))!.Activo);
        Assert.True((await servicio.CambiarEstadoAsync(medicoId, false, admin.Id)).Exito); // repetido
        Assert.True((await servicio.CambiarEstadoAsync(medicoId, true, admin.Id)).Exito);
        Assert.True((await servicio.ObtenerAsync(medicoId))!.Activo);

        Assert.Equal(
            new[] { AccionesAuditoria.MedicoDesactivado, AccionesAuditoria.MedicoActivado },
            (await AccionesDeAuditoriaAsync(medicoId)).ToArray());
        Assert.False((await servicio.CambiarEstadoAsync(int.MaxValue, true, admin.Id)).Exito);
    }

    [Fact]
    public async Task Dar_de_baja_no_libera_al_usuario_su_perfil_sigue_existiendo()
    {
        // Es el caso que causó confusión: tras la baja, el usuario NO vuelve a la lista de "disponibles" porque
        // su perfil de médico sigue existiendo (solo está marcado como de baja).
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);

        await servicio.CambiarEstadoAsync(medicoId, false, admin.Id);

        Assert.DoesNotContain(await servicio.ListarUsuariosDisponiblesAsync(), u => u.Id == usuario.Id);
        var repetido = await servicio.CrearAsync(new NuevoMedico(usuario.Id, new[] { especialidadId }), admin.Id);
        Assert.False(repetido.Exito);
        Assert.Contains("ya tiene un perfil", repetido.Error);
        // La cuenta de usuario no se toca: sigue activa.
        Assert.True((await servicio.ObtenerAsync(medicoId))!.UsuarioActivo);
    }

    [Fact]
    public async Task No_se_reactiva_a_un_medico_con_una_especialidad_desactivada_hasta_quitarsela_o_reactivarla()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var especialidades = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var vigente = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var porDesactivar = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(
            fabrica.Services, vigente, otrasEspecialidades: new[] { porDesactivar });

        // Camino legal: primero la baja del médico, luego la de la especialidad.
        await servicio.CambiarEstadoAsync(medicoId, false, admin.Id);
        Assert.True((await especialidades.CambiarEstadoAsync(porDesactivar, false, admin.Id)).Exito);

        var bloqueada = await servicio.CambiarEstadoAsync(medicoId, true, admin.Id);

        Assert.False(bloqueada.Exito);
        Assert.Contains("desactivada", bloqueada.Error);
        Assert.False((await servicio.ObtenerAsync(medicoId))!.Activo);

        // Salida 1: quitarle la especialidad desactivada (el médico está de baja, pero se puede editar).
        var quitar = await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { vigente }), admin.Id);
        Assert.True(quitar.Exito);
        Assert.True((await servicio.CambiarEstadoAsync(medicoId, true, admin.Id)).Exito);
    }

    [Fact]
    public async Task Tambien_se_puede_reactivar_al_medico_reactivando_la_especialidad()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var especialidades = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        await servicio.CambiarEstadoAsync(medicoId, false, admin.Id);
        await especialidades.CambiarEstadoAsync(especialidadId, false, admin.Id);
        Assert.False((await servicio.CambiarEstadoAsync(medicoId, true, admin.Id)).Exito);

        await especialidades.CambiarEstadoAsync(especialidadId, true, admin.Id);

        Assert.True((await servicio.CambiarEstadoAsync(medicoId, true, admin.Id)).Exito);
    }

    [Fact]
    public async Task No_se_reactiva_a_un_medico_que_se_quedo_sin_especialidades()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId, activo: false);
        await QuitarTodasLasEspecialidadesDirectoAsync(medicoId); // situación anómala, por ejemplo tras migrar datos viejos

        var resultado = await servicio.CambiarEstadoAsync(medicoId, true, admin.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("no tiene especialidades", resultado.Error);

        // Se arregla asignándole una desde Editar.
        Assert.True((await servicio.CambiarEspecialidadesAsync(new EdicionMedico(medicoId, new[] { especialidadId }), admin.Id)).Exito);
        Assert.True((await servicio.CambiarEstadoAsync(medicoId, true, admin.Id)).Exito);
    }

    [Fact]
    public async Task Listar_oculta_a_los_dados_de_baja_y_busca_por_nombre_correo_o_cualquiera_de_sus_especialidades()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var marca = Guid.NewGuid().ToString("N");
        var cardiologia = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Cardio {marca}");
        var pediatria = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"Pedia {marca}");
        var (ana, _) = await MedicosDePrueba.CrearMedicoAsync(
            fabrica.Services, cardiologia, nombre: $"Ana {marca}", otrasEspecialidades: new[] { pediatria });
        await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, pediatria, nombre: $"Beto {marca}", activo: false);
        await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, pediatria, nombre: $"Carla {marca}", usuarioActivo: false);

        var activos = await servicio.ListarAsync(marca, incluirInactivos: false, pagina: 1);
        var todos = await servicio.ListarAsync(marca, incluirInactivos: true, pagina: 1);
        var porCardiologia = await servicio.ListarAsync($"Cardio {marca}", incluirInactivos: true, pagina: 1);
        var porPediatria = await servicio.ListarAsync($"Pedia {marca}", incluirInactivos: true, pagina: 1);
        var porCorreo = await servicio.ListarAsync(ana.Email!, incluirInactivos: true, pagina: 1);

        Assert.Equal(new[] { $"Ana {marca}", $"Carla {marca}" }, activos.Elementos.Select(m => m.Nombre).ToArray());
        Assert.Equal(new[] { $"Ana {marca}", $"Beto {marca}", $"Carla {marca}" }, todos.Elementos.Select(m => m.Nombre).ToArray());
        // Ana aparece al buscar por cualquiera de sus dos especialidades; Beto y Carla solo por Pedia.
        Assert.Equal($"Ana {marca}", Assert.Single(porCardiologia.Elementos).Nombre);
        Assert.Equal(3, porPediatria.Total);
        Assert.Equal(ana.Email, Assert.Single(porCorreo.Elementos).Correo);

        // Cada médico trae TODAS sus especialidades, ordenadas por nombre, aunque se buscara por una sola.
        var anaEnLista = porCardiologia.Elementos[0];
        Assert.Equal(new[] { $"Cardio {marca}", $"Pedia {marca}" }, anaEnLista.Especialidades.Select(e => e.Nombre).ToArray());
        Assert.Equal($"Cardio {marca}, Pedia {marca}", anaEnLista.EspecialidadesTexto);

        // El aviso de "cuenta desactivada" sale de la cuenta de usuario, no del perfil de médico.
        Assert.False(todos.Elementos.Single(m => m.Nombre.StartsWith("Carla")).UsuarioActivo);
        Assert.True(todos.Elementos.Single(m => m.Nombre.StartsWith("Ana")).UsuarioActivo);
        Assert.False(todos.Elementos.Single(m => m.Nombre.StartsWith("Beto")).Activo);
    }

    [Fact]
    public async Task Contar_dados_de_baja_cuenta_solo_los_perfiles_inactivos()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var admin = await CrearAdministradorAsync(fabrica);
        var especialidadId = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services);
        var (_, medicoId) = await MedicosDePrueba.CrearMedicoAsync(fabrica.Services, especialidadId);
        var antes = await servicio.ContarDadosDeBajaAsync();

        await servicio.CambiarEstadoAsync(medicoId, false, admin.Id);
        var despues = await servicio.ContarDadosDeBajaAsync();
        await servicio.CambiarEstadoAsync(medicoId, true, admin.Id);
        var alReactivar = await servicio.ContarDadosDeBajaAsync();

        Assert.Equal(antes + 1, despues);
        Assert.Equal(antes, alReactivar);
    }

    [Fact]
    public async Task Obtener_devuelve_el_resumen_del_medico_con_sus_especialidades_o_nulo_si_no_existe()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IMedicoService>();
        var marca = Guid.NewGuid().ToString("N");
        var primera = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"A {marca}");
        var segunda = await MedicosDePrueba.CrearEspecialidadAsync(fabrica.Services, $"B {marca}");
        var (usuario, medicoId) = await MedicosDePrueba.CrearMedicoAsync(
            fabrica.Services, segunda, nombre: "Doctor Exacto", otrasEspecialidades: new[] { primera });

        var resumen = await servicio.ObtenerAsync(medicoId);

        Assert.NotNull(resumen);
        Assert.Equal(usuario.Id, resumen.UsuarioId);
        Assert.Equal("Doctor Exacto", resumen.Nombre);
        Assert.Equal(usuario.Email, resumen.Correo);
        Assert.Equal(new[] { primera, segunda }, resumen.Especialidades.Select(e => e.Id).ToArray());
        Assert.All(resumen.Especialidades, e => Assert.True(e.Activa));
        Assert.True(resumen.Activo);
        Assert.True(resumen.UsuarioActivo);
        Assert.Null(await servicio.ObtenerAsync(int.MaxValue));
    }
}
