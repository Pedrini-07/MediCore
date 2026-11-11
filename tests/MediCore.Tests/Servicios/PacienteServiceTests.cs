using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Pacientes;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-04: registrar, consultar, editar y dar de baja pacientes. Las reglas viven en el servicio y la base de datos
/// las respalda con restricciones (por eso se prueban las dos capas).
/// Reloj fijo: "hoy" es el 6 de noviembre de 2026, así las pruebas de fechas y edades no dependen del día en que se corran.
/// Los pacientes de cada prueba llevan una marca única en los apellidos para encontrarlos sin confundirlos con los de otras pruebas.
/// </summary>
public class PacienteServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 6, 9, 30, 0));
    private static readonly DateOnly Hoy = new(2026, 11, 6);

    private static PacienteService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

    private static DatosPaciente Datos(
        string nombre = "Ana",
        string apellidos = "Torres Ruiz",
        DateOnly? nacimiento = null,
        string telefono = "662 123 4567",
        string? correo = null) =>
        new(nombre, apellidos, nacimiento ?? new DateOnly(1990, 5, 17), telefono, correo);

    // La auditoría guarda quién hizo la acción con una llave foránea: hace falta un usuario real.
    private async Task<string> CrearActorAsync()
    {
        await using var contexto = db.CrearContexto();
        var usuario = new ApplicationUser
        {
            UserName = $"actor-{Guid.NewGuid():N}@medicore.test",
            NombreCompleto = "Recepción de prueba",
        };
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();
        return usuario.Id;
    }

    private async Task<List<RegistroAuditoria>> AuditoriaDeAsync(int pacienteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria
            .Where(a => a.Entidad == "Paciente" && a.EntidadId == pacienteId.ToString())
            .OrderBy(a => a.Id)
            .ToListAsync();
    }

    private async Task<Paciente> LeerAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Pacientes.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    // ---------- Registrar ----------

    [Fact]
    public async Task Crear_guarda_al_paciente_activo_con_los_datos_limpios_y_audita_el_alta()
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CrearAsync(
            Datos(
                nombre: "  Ana   María ",
                apellidos: $"  Torres   {marca} ",
                nacimiento: new DateOnly(1990, 5, 17),
                telefono: "  662 123 4567  ",
                correo: "  ana@ejemplo.com "),
            actorId);

        Assert.True(resultado.Exito);
        await using var lectura = db.CrearContexto();
        var paciente = await lectura.Pacientes.SingleAsync(p => p.Apellidos == $"Torres {marca}");
        Assert.Equal("Ana María", paciente.Nombre);
        Assert.Equal(new DateOnly(1990, 5, 17), paciente.FechaNacimiento);
        Assert.Equal("662 123 4567", paciente.Telefono);
        Assert.Equal("ana@ejemplo.com", paciente.Correo);
        Assert.True(paciente.Activo);

        var auditoria = Assert.Single(await AuditoriaDeAsync(paciente.Id));
        Assert.Equal(AccionesAuditoria.PacienteCreado, auditoria.Accion);
        Assert.Equal(actorId, auditoria.UsuarioId);
        Assert.Equal($"Ana María Torres {marca}", auditoria.Detalle);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task El_correo_es_opcional_y_vacio_se_guarda_como_nulo(string? correo)
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CrearAsync(Datos(apellidos: $"Sin correo {marca}", correo: correo), actorId);

        Assert.True(resultado.Exito);
        await using var lectura = db.CrearContexto();
        Assert.Null((await lectura.Pacientes.SingleAsync(p => p.Apellidos == $"Sin correo {marca}")).Correo);
    }

    [Fact]
    public async Task Dos_pacientes_con_el_mismo_nombre_y_fecha_de_nacimiento_se_permiten()
    {
        // Decisión de Pedro (docs/decisiones.md): el documento no pide impedir homónimos.
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        var primero = await servicio.CrearAsync(Datos(apellidos: $"Homonimo {marca}"), actorId);
        var segundo = await servicio.CrearAsync(Datos(apellidos: $"Homonimo {marca}"), actorId);

        Assert.True(primero.Exito);
        Assert.True(segundo.Exito);
        await using var lectura = db.CrearContexto();
        Assert.Equal(2, await lectura.Pacientes.CountAsync(p => p.Apellidos == $"Homonimo {marca}"));
    }

    [Theory]
    [InlineData("", "Torres", "662 123 4567", null, "Ingresa el nombre.")]
    [InlineData("   ", "Torres", "662 123 4567", null, "Ingresa el nombre.")]
    [InlineData("Ana", "", "662 123 4567", null, "Ingresa los apellidos.")]
    [InlineData("Ana", "   ", "662 123 4567", null, "Ingresa los apellidos.")]
    [InlineData("Ana", "Torres", "", null, "Ingresa el teléfono.")]
    [InlineData("Ana", "Torres", "   ", null, "Ingresa el teléfono.")]
    [InlineData("Ana", "Torres", "111111111111111111111", null, "El teléfono no puede pasar de 20 caracteres.")] // 21
    [InlineData("Ana", "Torres", "66212A4567", null, "solo puede llevar números")]
    [InlineData("Ana", "Torres", "662.123.4567", null, "solo puede llevar números")]
    [InlineData("Ana", "Torres", "66+21234567", null, "solo puede llevar números")] // el + solo va al inicio
    [InlineData("Ana", "Torres", "123456", null, "entre 7 y 15 dígitos")]
    [InlineData("Ana", "Torres", "1234567890123456", null, "entre 7 y 15 dígitos")] // 16 dígitos
    [InlineData("Ana", "Torres", "662 123 4567", "no-es-un-correo", "El correo no tiene un formato válido.")]
    [InlineData("Ana", "Torres", "662 123 4567", "ana@", "El correo no tiene un formato válido.")]
    public async Task Crear_rechaza_datos_invalidos_con_su_mensaje_y_no_guarda_ni_audita(
        string nombre, string apellidos, string telefono, string? correo, string mensajeEsperado)
    {
        var actorId = await CrearActorAsync();
        await using var contexto = db.CrearContexto();
        var pacientesAntes = await contexto.Pacientes.CountAsync();
        var auditoriasAntes = await contexto.RegistrosAuditoria.CountAsync();

        var resultado = await Servicio(contexto).CrearAsync(Datos(nombre, apellidos, telefono: telefono, correo: correo), actorId);

        Assert.False(resultado.Exito);
        Assert.Contains(mensajeEsperado, resultado.Error);
        await using var lectura = db.CrearContexto();
        Assert.Equal(pacientesAntes, await lectura.Pacientes.CountAsync());
        Assert.Equal(auditoriasAntes, await lectura.RegistrosAuditoria.CountAsync());
    }

    [Fact]
    public async Task Crear_rechaza_textos_demasiado_largos()
    {
        var actorId = await CrearActorAsync();
        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var nombre = await servicio.CrearAsync(Datos(nombre: new string('A', 81)), actorId);
        var apellidos = await servicio.CrearAsync(Datos(apellidos: new string('B', 101)), actorId);
        var correo = await servicio.CrearAsync(Datos(correo: new string('a', 251) + "@x.com"), actorId); // 257 caracteres

        Assert.Equal("El nombre no puede pasar de 80 caracteres.", nombre.Error);
        Assert.Equal("Los apellidos no pueden pasar de 100 caracteres.", apellidos.Error);
        Assert.Equal("El correo es demasiado largo.", correo.Error);
    }

    [Theory]
    [InlineData("6621234567")]
    [InlineData("662 123 4567")]
    [InlineData("(662) 123-4567")]
    [InlineData("+52 662 123 4567")]
    [InlineData("123-4567")]          // 7 dígitos: el mínimo
    [InlineData("+521234567890123")]  // 15 dígitos: el máximo
    public async Task Crear_acepta_los_formatos_de_telefono_permitidos(string telefono)
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CrearAsync(Datos(apellidos: $"Tel {marca}", telefono: telefono), actorId);

        Assert.True(resultado.Exito, resultado.Error);
        await using var lectura = db.CrearContexto();
        Assert.Equal(telefono, (await lectura.Pacientes.SingleAsync(p => p.Apellidos == $"Tel {marca}")).Telefono);
    }

    [Fact]
    public async Task La_fecha_de_nacimiento_no_puede_ser_futura_pero_hoy_si_vale()
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        var manana = await servicio.CrearAsync(Datos(apellidos: $"Futuro {marca}", nacimiento: Hoy.AddDays(1)), actorId);
        var hoy = await servicio.CrearAsync(Datos(apellidos: $"Recien nacido {marca}", nacimiento: Hoy), actorId);

        Assert.False(manana.Exito);
        Assert.Equal("La fecha de nacimiento no puede ser futura.", manana.Error);
        Assert.True(hoy.Exito, hoy.Error);
        await using var lectura = db.CrearContexto();
        Assert.False(await lectura.Pacientes.AnyAsync(p => p.Apellidos == $"Futuro {marca}"));
        Assert.True(await lectura.Pacientes.AnyAsync(p => p.Apellidos == $"Recien nacido {marca}"));
    }

    [Fact]
    public async Task La_fecha_de_nacimiento_no_puede_ser_anterior_a_1900_pero_el_1_de_enero_de_1900_si_vale()
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        var antes = await servicio.CrearAsync(Datos(apellidos: $"Antes {marca}", nacimiento: new DateOnly(1899, 12, 31)), actorId);
        var limite = await servicio.CrearAsync(Datos(apellidos: $"Limite {marca}", nacimiento: new DateOnly(1900, 1, 1)), actorId);

        Assert.False(antes.Exito);
        Assert.Equal("La fecha de nacimiento no puede ser anterior al 1 de enero de 1900.", antes.Error);
        Assert.True(limite.Exito, limite.Error);
    }

    // ---------- Editar ----------

    [Fact]
    public async Task Actualizar_corrige_los_datos_sin_cambiar_el_estado_y_sin_auditar()
    {
        var marca = PacientesDePrueba.MarcaUnica();
        var original = await PacientesDePrueba.CrearAsync(
            db, $"Viejo {marca}", "Pedro", activo: true);

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ActualizarAsync(
            original.Id,
            Datos("  Luisa ", $"Nuevo   {marca}", new DateOnly(1985, 3, 2), "(662) 999-8888", " luisa@ejemplo.com "));

        Assert.True(resultado.Exito, resultado.Error);
        var paciente = await LeerAsync(original.Id);
        Assert.Equal("Luisa", paciente.Nombre);
        Assert.Equal($"Nuevo {marca}", paciente.Apellidos);
        Assert.Equal(new DateOnly(1985, 3, 2), paciente.FechaNacimiento);
        Assert.Equal("(662) 999-8888", paciente.Telefono);
        Assert.Equal("luisa@ejemplo.com", paciente.Correo);
        Assert.True(paciente.Activo);
        Assert.Empty(await AuditoriaDeAsync(original.Id)); // editar no es una acción crítica (docs/decisiones.md)
    }

    [Fact]
    public async Task Actualizar_tambien_corrige_a_un_paciente_dado_de_baja_y_no_lo_reactiva()
    {
        var marca = PacientesDePrueba.MarcaUnica();
        var baja = await PacientesDePrueba.CrearAsync(db, $"De baja {marca}", activo: false);

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ActualizarAsync(baja.Id, Datos(apellidos: $"Corregido {marca}"));

        Assert.True(resultado.Exito, resultado.Error);
        var paciente = await LeerAsync(baja.Id);
        Assert.Equal($"Corregido {marca}", paciente.Apellidos);
        Assert.False(paciente.Activo);
    }

    [Fact]
    public async Task Actualizar_con_datos_invalidos_no_cambia_nada()
    {
        var marca = PacientesDePrueba.MarcaUnica();
        var original = await PacientesDePrueba.CrearAsync(db, $"Intacto {marca}", "Pedro");

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).ActualizarAsync(
            original.Id, Datos(nombre: "Otro", apellidos: $"Cambiado {marca}", nacimiento: Hoy.AddDays(1)));

        Assert.False(resultado.Exito);
        Assert.Equal("La fecha de nacimiento no puede ser futura.", resultado.Error);
        var paciente = await LeerAsync(original.Id);
        Assert.Equal("Pedro", paciente.Nombre);
        Assert.Equal($"Intacto {marca}", paciente.Apellidos);
    }

    [Fact]
    public async Task Actualizar_un_paciente_que_no_existe_da_un_error_claro()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).ActualizarAsync(int.MaxValue, Datos());

        Assert.False(resultado.Exito);
        Assert.Equal("El paciente no existe.", resultado.Error);
    }

    // ---------- Dar de baja y reactivar ----------

    [Fact]
    public async Task Dar_de_baja_y_reactivar_cambian_el_estado_y_quedan_en_la_auditoria()
    {
        var actorId = await CrearActorAsync();
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(db, $"Estado {marca}");

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        Assert.True((await servicio.CambiarEstadoAsync(paciente.Id, false, actorId)).Exito);
        Assert.False((await LeerAsync(paciente.Id)).Activo);

        Assert.True((await servicio.CambiarEstadoAsync(paciente.Id, true, actorId)).Exito);
        Assert.True((await LeerAsync(paciente.Id)).Activo);

        var auditoria = await AuditoriaDeAsync(paciente.Id);
        Assert.Equal(
            new[] { AccionesAuditoria.PacienteDesactivado, AccionesAuditoria.PacienteActivado },
            auditoria.Select(a => a.Accion).ToArray());
        Assert.All(auditoria, a => Assert.Equal(actorId, a.UsuarioId));
        Assert.All(auditoria, a => Assert.Equal($"Ana Estado {marca}", a.Detalle));
    }

    [Fact]
    public async Task Repetir_la_misma_operacion_no_falla_ni_ensucia_la_auditoria()
    {
        var actorId = await CrearActorAsync();
        var activo = await PacientesDePrueba.CrearAsync(db, $"Ya activo {PacientesDePrueba.MarcaUnica()}");
        var baja = await PacientesDePrueba.CrearAsync(db, $"Ya de baja {PacientesDePrueba.MarcaUnica()}", activo: false);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        Assert.True((await servicio.CambiarEstadoAsync(activo.Id, true, actorId)).Exito);
        Assert.True((await servicio.CambiarEstadoAsync(baja.Id, false, actorId)).Exito);

        Assert.Empty(await AuditoriaDeAsync(activo.Id));
        Assert.Empty(await AuditoriaDeAsync(baja.Id));
    }

    [Fact]
    public async Task Cambiar_el_estado_de_un_paciente_que_no_existe_da_un_error_claro()
    {
        var actorId = await CrearActorAsync();
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CambiarEstadoAsync(int.MaxValue, false, actorId);

        Assert.False(resultado.Exito);
        Assert.Equal("El paciente no existe.", resultado.Error);
    }

    // ---------- Consultar ----------

    [Fact]
    public async Task Obtener_devuelve_la_edad_calculada_con_la_fecha_de_hoy_y_nulo_si_no_existe()
    {
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(
            db, $"Edad {marca}", nacimiento: new DateOnly(1990, 11, 7)); // cumple mañana

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        var encontrado = await servicio.ObtenerAsync(paciente.Id);

        Assert.NotNull(encontrado);
        Assert.Equal(35, encontrado.Edad); // hoy 6-nov-2026: todavía le falta un día para los 36
        Assert.Equal($"Ana Edad {marca}", encontrado.NombreCompleto);
        Assert.Null(await servicio.ObtenerAsync(int.MaxValue));
    }

    [Fact]
    public async Task Listar_ordena_por_apellidos_y_nombre_y_por_omision_oculta_a_los_dados_de_baja()
    {
        var marca = PacientesDePrueba.MarcaUnica();
                await PacientesDePrueba.CrearAsync(db, $"{marca} Zamora", "Luis");
        await PacientesDePrueba.CrearAsync(db, $"{marca} Aguirre", "Zoe");
        await PacientesDePrueba.CrearAsync(db, $"{marca} Aguirre", "Alma");
        await PacientesDePrueba.CrearAsync(db, $"{marca} Baja", "Pepe", activo: false);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var activos = await servicio.ListarAsync(marca, incluirInactivos: false, pagina: 1);
        var todos = await servicio.ListarAsync(marca, incluirInactivos: true, pagina: 1);

        Assert.Equal(
            new[] { "Alma", "Zoe", "Luis" },
            activos.Elementos.Select(p => p.Nombre).ToArray());
        Assert.DoesNotContain(activos.Elementos, p => !p.Activo);
        Assert.Equal(4, todos.Total);
        Assert.Equal(
            new[] { "Alma", "Zoe", "Pepe", "Luis" }, // Aguirre (Alma, Zoe), Baja, Zamora
            todos.Elementos.Select(p => p.Nombre).ToArray());
        Assert.Equal(new[] { true, true, false, true }, todos.Elementos.Select(p => p.Activo).ToArray());
    }

    [Fact]
    public async Task Listar_busca_por_nombre_completo_apellidos_telefono_y_correo_sin_importar_mayusculas()
    {
        var marca = PacientesDePrueba.MarcaUnica();
        var telefono = PacientesDePrueba.TelefonoUnico();
                var paciente = await PacientesDePrueba.CrearAsync(
            db, $"Torres {marca}", "Ana", telefono: telefono, correo: $"ana-{marca}@ejemplo.com");
        await PacientesDePrueba.CrearAsync(db, $"Otro {marca}", "Beto");

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        async Task<int[]> IdsAsync(string busqueda) =>
            (await servicio.ListarAsync(busqueda, incluirInactivos: false, pagina: 1)).Elementos.Select(p => p.Id).ToArray();

        Assert.Equal(new[] { paciente.Id }, await IdsAsync($"Ana Torres {marca}")); // nombre + apellidos, como se dice en voz alta
        Assert.Equal(new[] { paciente.Id }, await IdsAsync($"TORRES {marca}"));     // mayúsculas
        Assert.Equal(new[] { paciente.Id }, await IdsAsync(telefono));              // teléfono
        Assert.Equal(new[] { paciente.Id }, await IdsAsync($"ana-{marca}@"));       // correo
        Assert.Equal(new[] { paciente.Id }, await IdsAsync($"  Ana   Torres  {marca}  ")); // espacios sobrantes
        Assert.Empty(await IdsAsync($"no-existe-{marca}"));
        Assert.Equal(2, (await servicio.ListarAsync(marca, false, 1)).Total); // la marca sola encuentra a ambos
    }

    [Fact]
    public async Task Listar_pagina_de_diez_en_diez_y_ajusta_una_pagina_fuera_de_rango()
    {
        var marca = PacientesDePrueba.MarcaUnica();
                for (var i = 1; i <= 12; i++)
        {
            await PacientesDePrueba.CrearAsync(db, $"{marca} P{i:D2}");
        }

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var primera = await servicio.ListarAsync(marca, false, 1);
        var segunda = await servicio.ListarAsync(marca, false, 2);
        var fuera = await servicio.ListarAsync(marca, false, 99);

        Assert.Equal(12, primera.Total);
        Assert.Equal(2, primera.TotalPaginas);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal(2, segunda.Elementos.Count);
        Assert.Equal(2, fuera.Pagina); // 99 se ajusta a la última
        Assert.Equal(segunda.Elementos.Select(p => p.Id), fuera.Elementos.Select(p => p.Id));
    }

    [Fact]
    public async Task Contar_dados_de_baja_respeta_la_busqueda()
    {
        var marca = PacientesDePrueba.MarcaUnica();
                await PacientesDePrueba.CrearAsync(db, $"{marca} Uno", activo: false);
        await PacientesDePrueba.CrearAsync(db, $"{marca} Dos", activo: false);
        await PacientesDePrueba.CrearAsync(db, $"{marca} Tres", activo: true);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        Assert.Equal(2, await servicio.ContarDadosDeBajaAsync(marca));       // solo cuenta bajas, no el activo
        Assert.Equal(1, await servicio.ContarDadosDeBajaAsync($"{marca} Uno"));
        Assert.Equal(0, await servicio.ContarDadosDeBajaAsync($"{marca} Tres")); // ese está activo
    }

    // ---------- Restricciones de la base de datos (segunda capa de defensa) ----------

    [Theory]
    [InlineData("nombre")]
    [InlineData("apellidos")]
    [InlineData("telefono")]
    [InlineData("fecha")]
    public async Task La_base_de_datos_rechaza_pacientes_invalidos_aunque_se_salte_el_servicio(string campo)
    {
        var paciente = PacientesDePrueba.Nuevo($"Directo {PacientesDePrueba.MarcaUnica()}");
        switch (campo)
        {
            case "nombre": paciente.Nombre = "   "; break;       // CK_Pacientes_Nombre_NoVacio
            case "apellidos": paciente.Apellidos = string.Empty; break; // CK_Pacientes_Apellidos_NoVacio
            case "telefono": paciente.Telefono = "  "; break;    // CK_Pacientes_Telefono_NoVacio
            case "fecha": paciente.FechaNacimiento = new DateOnly(1899, 12, 31); break; // CK_Pacientes_FechaNacimiento_Minima
        }

        await using var contexto = db.CrearContexto();
        contexto.Pacientes.Add(paciente);

        await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
    }

    [Fact]
    public async Task La_base_de_datos_guarda_la_fecha_de_nacimiento_sin_hora_y_sin_correr_un_dia()
    {
        var paciente = await PacientesDePrueba.CrearAsync(
            db, $"Fecha {PacientesDePrueba.MarcaUnica()}", nacimiento: new DateOnly(2000, 2, 29));

        Assert.Equal(new DateOnly(2000, 2, 29), (await LeerAsync(paciente.Id)).FechaNacimiento);
    }
}
