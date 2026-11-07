using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Comunes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Servicios;

/// <summary>RF-06: catálogo de especialidades (nombre único, baja lógica, auditoría de activar y desactivar).</summary>
public class EspecialidadServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    // Todas las pruebas de esta clase comparten una base de datos, así que cada una usa nombres únicos
    // y nunca asume que la tabla está vacía.
    private static string NombreUnico() => $"Esp {Guid.NewGuid():N}";

    private static string[] NombresDe(Paginado<EspecialidadResumen> pagina) =>
        pagina.Elementos.Select(e => e.Nombre).ToArray();

    private async Task<int> ObtenerIdAsync(string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Especialidades.Where(e => e.Nombre == nombre).Select(e => e.Id).SingleAsync();
    }

    [Fact]
    public async Task Crear_guarda_la_especialidad_activa_y_con_el_nombre_normalizado()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var sufijo = Guid.NewGuid().ToString("N");

        var resultado = await servicio.CrearAsync($"   Cardio    {sufijo}  ");

        Assert.True(resultado.Exito);
        await using var lectura = db.CrearContexto();
        var guardada = await lectura.Especialidades.SingleAsync(e => e.Nombre == $"Cardio {sufijo}");
        Assert.True(guardada.Activa);
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_repetido_sin_importar_mayusculas_ni_espacios_sobrantes()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var nombre = NombreUnico();
        Assert.True((await servicio.CrearAsync(nombre)).Exito);

        var repetida = await servicio.CrearAsync($"  {nombre.ToUpperInvariant()}  ");

        Assert.False(repetida.Exito);
        Assert.Contains("Ya existe", repetida.Error);
        await using var lectura = db.CrearContexto();
        Assert.Equal(1, await lectura.Especialidades.CountAsync(e => e.Nombre == nombre));
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    public async Task Crear_rechaza_un_nombre_vacio(string nombre)
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();

        var resultado = await servicio.CrearAsync(nombre);

        Assert.False(resultado.Exito);
        Assert.Contains("Ingresa el nombre", resultado.Error);
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_de_mas_de_100_caracteres()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();

        var resultado = await servicio.CrearAsync(new string('x', 101));

        Assert.False(resultado.Exito);
        Assert.Contains("100", resultado.Error);
    }

    [Fact]
    public async Task Renombrar_cambia_el_nombre()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var nombre = NombreUnico();
        var nuevoNombre = NombreUnico();
        await servicio.CrearAsync(nombre);
        var id = await ObtenerIdAsync(nombre);

        var resultado = await servicio.RenombrarAsync(id, nuevoNombre);

        Assert.True(resultado.Exito);
        var actual = await servicio.ObtenerAsync(id);
        Assert.Equal(nuevoNombre, actual!.Nombre);
    }

    [Fact]
    public async Task Renombrar_rechaza_el_nombre_de_otra_especialidad()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var primera = NombreUnico();
        var segunda = NombreUnico();
        await servicio.CrearAsync(primera);
        await servicio.CrearAsync(segunda);
        var idSegunda = await ObtenerIdAsync(segunda);

        var resultado = await servicio.RenombrarAsync(idSegunda, primera);

        Assert.False(resultado.Exito);
        Assert.Contains("Ya existe", resultado.Error);
        Assert.Equal(segunda, (await servicio.ObtenerAsync(idSegunda))!.Nombre);
    }

    [Fact]
    public async Task Renombrar_permite_cambiar_solo_las_mayusculas_de_la_misma_especialidad()
    {
        // Una especialidad no debe compararse consigo misma al revisar si el nombre está repetido.
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var nombre = NombreUnico();
        await servicio.CrearAsync(nombre);
        var id = await ObtenerIdAsync(nombre);

        var resultado = await servicio.RenombrarAsync(id, nombre.ToUpperInvariant());

        Assert.True(resultado.Exito);
        Assert.Equal(nombre.ToUpperInvariant(), (await servicio.ObtenerAsync(id))!.Nombre);
    }

    [Fact]
    public async Task Renombrar_y_cambiar_estado_de_una_especialidad_inexistente_fallan_con_mensaje()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);

        var renombrar = await servicio.RenombrarAsync(int.MaxValue, NombreUnico());
        var estado = await servicio.CambiarEstadoAsync(int.MaxValue, false, admin.Id);

        Assert.False(renombrar.Exito);
        Assert.False(estado.Exito);
        Assert.Contains("no existe", estado.Error);
        Assert.Null(await servicio.ObtenerAsync(int.MaxValue));
    }

    [Fact]
    public async Task Desactivar_y_reactivar_cambian_el_estado_y_quedan_en_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);
        var nombre = NombreUnico();
        await servicio.CrearAsync(nombre);
        var id = await ObtenerIdAsync(nombre);

        Assert.True((await servicio.CambiarEstadoAsync(id, false, admin.Id)).Exito);
        Assert.False((await servicio.ObtenerAsync(id))!.Activa);

        Assert.True((await servicio.CambiarEstadoAsync(id, true, admin.Id)).Exito);
        Assert.True((await servicio.ObtenerAsync(id))!.Activa);

        await using var lectura = db.CrearContexto();
        var acciones = await lectura.RegistrosAuditoria
            .Where(a => a.Entidad == "Especialidad" && a.EntidadId == id.ToString())
            .OrderBy(a => a.Id)
            .Select(a => new { a.Accion, a.UsuarioId, a.Detalle })
            .ToListAsync();

        Assert.Equal(2, acciones.Count);
        Assert.Equal(AccionesAuditoria.EspecialidadDesactivada, acciones[0].Accion);
        Assert.Equal(AccionesAuditoria.EspecialidadActivada, acciones[1].Accion);
        Assert.All(acciones, a => Assert.Equal(admin.Id, a.UsuarioId));
        Assert.All(acciones, a => Assert.Equal(nombre, a.Detalle));
    }

    [Fact]
    public async Task Repetir_el_mismo_cambio_de_estado_no_duplica_la_auditoria()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);
        var nombre = NombreUnico();
        await servicio.CrearAsync(nombre);
        var id = await ObtenerIdAsync(nombre);

        await servicio.CambiarEstadoAsync(id, false, admin.Id);
        var segunda = await servicio.CambiarEstadoAsync(id, false, admin.Id);

        Assert.True(segunda.Exito);
        await using var lectura = db.CrearContexto();
        Assert.Equal(1, await lectura.RegistrosAuditoria.CountAsync(a => a.Entidad == "Especialidad" && a.EntidadId == id.ToString()));
    }

    [Fact]
    public async Task Listar_oculta_las_inactivas_salvo_que_se_pidan_y_filtra_por_parte_del_nombre()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var admin = await UsuariosDePrueba.CrearAsync(fabrica.Services, UsuariosDePrueba.CorreoUnico(), Roles.Administrador);
        var prefijo = Guid.NewGuid().ToString("N");
        await servicio.CrearAsync($"{prefijo} Activa");
        await servicio.CrearAsync($"{prefijo} Inactiva");
        await servicio.CambiarEstadoAsync(await ObtenerIdAsync($"{prefijo} Inactiva"), false, admin.Id);

        var soloActivas = await servicio.ListarAsync(prefijo, incluirInactivas: false, pagina: 1);
        var todas = await servicio.ListarAsync(prefijo, incluirInactivas: true, pagina: 1);
        var porParteDelNombre = await servicio.ListarAsync($"{prefijo} inac", incluirInactivas: true, pagina: 1);

        Assert.Equal(new[] { $"{prefijo} Activa" }, NombresDe(soloActivas));
        Assert.Equal(new[] { $"{prefijo} Activa", $"{prefijo} Inactiva" }, NombresDe(todas));
        Assert.Equal(new[] { $"{prefijo} Inactiva" }, NombresDe(porParteDelNombre));
    }

    [Fact]
    public async Task Listar_pagina_de_10_en_10_ordenado_por_nombre_y_ajusta_paginas_fuera_de_rango()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<IEspecialidadService>();
        var prefijo = Guid.NewGuid().ToString("N");
        for (var i = 12; i >= 1; i--) // se crean al revés para comprobar que el orden lo pone la consulta
        {
            await servicio.CrearAsync($"{prefijo} {i:00}");
        }

        var primera = await servicio.ListarAsync(prefijo, false, 1);
        var segunda = await servicio.ListarAsync(prefijo, false, 2);
        var fueraDeRango = await servicio.ListarAsync(prefijo, false, 99);
        var negativa = await servicio.ListarAsync(prefijo, false, -5);

        Assert.Equal(12, primera.Total);
        Assert.Equal(2, primera.TotalPaginas);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal($"{prefijo} 01", primera.Elementos[0].Nombre);
        Assert.Equal($"{prefijo} 10", primera.Elementos[9].Nombre);
        Assert.Equal(new[] { $"{prefijo} 11", $"{prefijo} 12" }, NombresDe(segunda));
        Assert.Equal(2, fueraDeRango.Pagina);
        Assert.Equal(2, fueraDeRango.Elementos.Count);
        Assert.Equal(1, negativa.Pagina);
    }

    [Fact]
    public async Task La_base_de_datos_impide_nombres_repetidos_aunque_se_salte_el_servicio()
    {
        // Tercera línea de defensa: el índice único. Aquí se guarda directo con el DbContext, sin pasar por el servicio.
        var nombre = NombreUnico();
        await using var contexto = db.CrearContexto();
        contexto.Especialidades.Add(new Especialidad { Nombre = nombre });
        contexto.Especialidades.Add(new Especialidad { Nombre = nombre.ToUpperInvariant() });

        await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }
}
