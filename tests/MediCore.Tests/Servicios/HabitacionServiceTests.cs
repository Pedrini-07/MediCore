using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-17: administrar habitaciones y camas. Se prueba el servicio con la base de datos real: códigos limpios y sin repetir (también
/// contra la base de datos), cómo se calcula el estado de una cama, y que no se pueda dar de baja una habitación ni sacar de servicio una
/// cama con un paciente hospitalizado. Las bajas y reactivaciones se auditan y no dejan nada a medias.
/// </summary>
public class HabitacionServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime IngresoAyer = new(2026, 11, 10, 8, 0, 0);

    private static HabitacionService Servicio(AppDbContext contexto) => new(contexto, new AuditService(contexto, Reloj));

    private Task<int> TipoIdAsync(string nombre) => TiposDePrueba.IdAsync(db, nombre);

    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    private static SqlException? ErrorDeSql(Exception? error)
    {
        while (error is not null)
        {
            if (error is SqlException sql)
            {
                return sql;
            }

            error = error.InnerException;
        }

        return null;
    }

    private async Task<Resultado> CrearAsync(string codigo, string tipo = TiposDePrueba.General) =>
        await CrearConTipoIdAsync(codigo, await TipoIdAsync(tipo));

    private async Task<Resultado> CrearConTipoIdAsync(string codigo, int tipoId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).CrearAsync(new DatosHabitacion(codigo, tipoId));
    }

    private async Task<Resultado> AgregarCamaAsync(int habitacionId, string codigo)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).AgregarCamaAsync(habitacionId, codigo);
    }

    private async Task<Habitacion?> HabitacionAsync(string codigo)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Habitaciones.AsNoTracking().Include(h => h.Camas).FirstOrDefaultAsync(h => h.Codigo == codigo);
    }

    private async Task<Habitacion> HabitacionPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Habitaciones.AsNoTracking().Include(h => h.Camas).SingleAsync(h => h.Id == id);
    }

    private async Task<Cama> CamaPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Camas.AsNoTracking().SingleAsync(c => c.Id == id);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId).ToListAsync();
    }

    private async Task HospitalizarAsync(int camaId, DateTime? egreso = null)
    {
        var paciente = await PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica());
        await HospitalizacionesDePrueba.HospitalizarAsync(db, paciente.Id, camaId, IngresoAyer, egreso);
    }

    // ---------- Crear habitaciones ----------

    [Fact]
    public async Task Crear_guarda_la_habitacion_activa_sin_camas_y_con_el_codigo_limpio()
    {
        var marca = HospitalizacionesDePrueba.CodigoUnico();

        var resultado = await CrearAsync($"  {marca}   UCI  ", TiposDePrueba.CuidadosIntensivos);

        Assert.True(resultado.Exito, resultado.Error);
        var habitacion = await HabitacionAsync($"{marca} UCI");
        Assert.NotNull(habitacion);
        Assert.Equal(await TipoIdAsync(TiposDePrueba.CuidadosIntensivos), habitacion.TipoHabitacionId);
        Assert.True(habitacion.Activa);
        Assert.Empty(habitacion.Camas);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Crear_rechaza_un_codigo_vacio(string codigo)
    {
        var resultado = await CrearAsync(codigo);

        Assert.False(resultado.Exito);
        Assert.Contains("Ingresa el código de la habitación", resultado.Error);
    }

    [Fact]
    public async Task El_codigo_admite_hasta_20_caracteres_y_21_se_rechazan()
    {
        var marca = HospitalizacionesDePrueba.CodigoUnico(); // 9 caracteres
        var justo = marca + new string('x', 11);              // 20
        var largo = marca + new string('y', 12);              // 21

        var resultadoJusto = await CrearAsync(justo);
        var resultadoLargo = await CrearAsync(largo);

        Assert.True(resultadoJusto.Exito, resultadoJusto.Error);
        Assert.False(resultadoLargo.Exito);
        Assert.Contains("20 caracteres", resultadoLargo.Error);
        Assert.Null(await HabitacionAsync(largo));
    }

    [Fact]
    public async Task Crear_rechaza_un_codigo_repetido_aunque_cambien_las_mayusculas_o_los_espacios()
    {
        var codigo = HospitalizacionesDePrueba.CodigoUnico();
        Assert.True((await CrearAsync(codigo)).Exito);

        var igual = await CrearAsync(codigo.ToUpperInvariant());
        var conEspacios = await CrearAsync($"  {codigo}  ");

        Assert.False(igual.Exito);
        Assert.Contains("Ya existe una habitación con ese código", igual.Error);
        Assert.False(conEspacios.Exito);
    }

    [Fact]
    public async Task Crear_rechaza_un_tipo_que_no_existe()
    {
        var codigo = HospitalizacionesDePrueba.CodigoUnico();

        var resultado = await CrearConTipoIdAsync(codigo, int.MaxValue);

        Assert.False(resultado.Exito);
        Assert.Contains("tipo de habitación válido", resultado.Error);
        Assert.Null(await HabitacionAsync(codigo));
    }

    [Fact]
    public async Task El_tipo_se_guarda_como_llave_foranea_y_se_lee_con_su_nombre()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, tipo: TiposDePrueba.CuidadosIntensivos);

        await using var contexto = db.CrearContexto();
        var nombre = await contexto.Database
            .SqlQuery<string>($@"SELECT t.[Nombre] AS [Value] FROM [Habitaciones] AS h
                                 INNER JOIN [TiposHabitacion] AS t ON t.[Id] = h.[TipoHabitacionId]
                                 WHERE h.[Id] = {habitacion.Id}")
            .SingleAsync();

        Assert.Equal("Cuidados intensivos", nombre);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_habitaciones_con_el_mismo_codigo()
    {
        var codigo = HospitalizacionesDePrueba.CodigoUnico();
        await HospitalizacionesDePrueba.CrearHabitacionAsync(db, codigo);

        // Aunque cambien las mayúsculas: SQL Server compara sin distinguirlas.
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => HospitalizacionesDePrueba.CrearHabitacionAsync(db, codigo.ToUpperInvariant()));

        Assert.Contains("IX_Habitaciones_Codigo", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_un_tipo_que_no_existe_y_un_codigo_vacio()
    {
        await using var contexto = db.CrearContexto();
        var codigo = HospitalizacionesDePrueba.CodigoUnico();
        var general = await TipoIdAsync(TiposDePrueba.General);

        var tipoInvalido = await Record.ExceptionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [Habitaciones] ([Codigo], [TipoHabitacionId], [Activa]) VALUES ({codigo}, {int.MaxValue}, 1)"));
        Assert.Contains("FK_Habitaciones_TiposHabitacion_TipoHabitacionId", ErrorDeSql(tipoInvalido)?.Message);

        var sinCodigo = await Record.ExceptionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [Habitaciones] ([Codigo], [TipoHabitacionId], [Activa]) VALUES ({"   "}, {general}, 1)"));
        Assert.Contains("CK_Habitaciones_Codigo_NoVacio", ErrorDeSql(sinCodigo)?.Message);
    }

    // ---------- Editar habitaciones ----------

    [Fact]
    public async Task Actualizar_cambia_el_codigo_y_el_tipo()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, tipo: TiposDePrueba.General);
        var nuevo = HospitalizacionesDePrueba.CodigoUnico();
        var individual = await TipoIdAsync(TiposDePrueba.Individual);

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).ActualizarAsync(habitacion.Id, new DatosHabitacion($" {nuevo} ", individual));
            Assert.True(resultado.Exito, resultado.Error);
        }

        var guardada = await HabitacionPorIdAsync(habitacion.Id);
        Assert.Equal(nuevo, guardada.Codigo);
        Assert.Equal(individual, guardada.TipoHabitacionId);
    }

    [Fact]
    public async Task Actualizar_permite_conservar_el_propio_codigo_y_rechaza_el_de_otra_habitacion()
    {
        var una = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);
        var otra = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);

        var individual = await TipoIdAsync(TiposDePrueba.Individual);
        await using var contexto = db.CrearContexto();
        var propio = await Servicio(contexto).ActualizarAsync(una.Id, new DatosHabitacion(una.Codigo, individual));
        var ajeno = await Servicio(contexto).ActualizarAsync(una.Id, new DatosHabitacion(otra.Codigo, individual));

        Assert.True(propio.Exito, propio.Error);
        Assert.False(ajeno.Exito);
        Assert.Contains("Ya existe una habitación con ese código", ajeno.Error);
        Assert.Equal(una.Codigo, (await HabitacionPorIdAsync(una.Id)).Codigo);
    }

    [Fact]
    public async Task Actualizar_una_habitacion_que_no_existe_lo_dice()
    {
        await using var contexto = db.CrearContexto();

        var general = await TipoIdAsync(TiposDePrueba.General);
        var resultado = await Servicio(contexto).ActualizarAsync(int.MaxValue, new DatosHabitacion("X1", general));

        Assert.Equal("La habitación no existe.", resultado.Error);
    }

    // ---------- Camas ----------

    [Fact]
    public async Task Agregar_cama_la_deja_en_servicio_con_el_codigo_limpio()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: Array.Empty<string>());

        var resultado = await AgregarCamaAsync(habitacion.Id, "   A   1 ");

        Assert.True(resultado.Exito, resultado.Error);
        var cama = Assert.Single((await HabitacionPorIdAsync(habitacion.Id)).Camas);
        Assert.Equal("A 1", cama.Codigo);
        Assert.True(cama.Activa);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Agregar_cama_rechaza_un_codigo_vacio(string codigo)
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: Array.Empty<string>());

        var resultado = await AgregarCamaAsync(habitacion.Id, codigo);

        Assert.False(resultado.Exito);
        Assert.Contains("Ingresa el código de la cama", resultado.Error);
        Assert.Empty((await HabitacionPorIdAsync(habitacion.Id)).Camas);
    }

    [Fact]
    public async Task Agregar_cama_rechaza_un_codigo_de_mas_de_20_caracteres()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: Array.Empty<string>());

        var resultado = await AgregarCamaAsync(habitacion.Id, new string('c', 21));

        Assert.False(resultado.Exito);
        Assert.Contains("20 caracteres", resultado.Error);
    }

    [Fact]
    public async Task Una_habitacion_no_repite_el_codigo_de_cama_pero_otra_habitacion_si_puede_usarlo()
    {
        var una = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A" });
        var otra = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: Array.Empty<string>());

        var repetida = await AgregarCamaAsync(una.Id, "a"); // sin distinguir mayúsculas
        var enOtra = await AgregarCamaAsync(otra.Id, "A");

        Assert.False(repetida.Exito);
        Assert.Contains("ya tiene una cama con ese código", repetida.Error);
        Assert.True(enOtra.Exito, enOtra.Error);
        Assert.Single((await HabitacionPorIdAsync(una.Id)).Camas);
    }

    [Fact]
    public async Task Agregar_cama_a_una_habitacion_que_no_existe_lo_dice()
    {
        var resultado = await AgregarCamaAsync(int.MaxValue, "A");

        Assert.Equal("La habitación no existe.", resultado.Error);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_camas_con_el_mismo_codigo_en_una_habitacion_y_los_codigos_vacios()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A" });

        await using var contexto = db.CrearContexto();
        contexto.Camas.Add(new Cama { HabitacionId = habitacion.Id, Codigo = "A" });
        var duplicada = await Assert.ThrowsAsync<DbUpdateException>(() => contexto.SaveChangesAsync());
        Assert.Contains("UX_Camas_HabitacionId_Codigo", ErrorDeSql(duplicada)?.Message);

        await using var otroContexto = db.CrearContexto();
        var sinCodigo = await Record.ExceptionAsync(() => otroContexto.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [Camas] ([HabitacionId], [Codigo], [Activa]) VALUES ({habitacion.Id}, {"  "}, 1)"));
        Assert.Contains("CK_Camas_Codigo_NoVacio", ErrorDeSql(sinCodigo)?.Message);
    }

    [Fact]
    public async Task Renombrar_cama_cambia_el_codigo_y_respeta_las_otras_camas_de_la_habitacion()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });
        var (a, b) = (habitacion.Camas[0], habitacion.Camas[1]);

        await using var contexto = db.CrearContexto();
        var cambio = await Servicio(contexto).RenombrarCamaAsync(a.Id, " 1 ");
        var choque = await Servicio(contexto).RenombrarCamaAsync(a.Id, b.Codigo);
        var mismo = await Servicio(contexto).RenombrarCamaAsync(b.Id, b.Codigo);

        Assert.True(cambio.Exito, cambio.Error);
        Assert.Equal("1", (await CamaPorIdAsync(a.Id)).Codigo);
        Assert.False(choque.Exito);
        Assert.Contains("ya tiene una cama con ese código", choque.Error);
        Assert.True(mismo.Exito, mismo.Error);
    }

    [Fact]
    public async Task Renombrar_una_cama_que_no_existe_lo_dice()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).RenombrarCamaAsync(int.MaxValue, "A");

        Assert.Equal("La cama no existe.", resultado.Error);
    }

    [Fact]
    public async Task ObtenerCama_devuelve_su_habitacion_y_nulo_si_no_existe()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "Z" });

        await using var contexto = db.CrearContexto();
        var cama = await Servicio(contexto).ObtenerCamaAsync(habitacion.Cama.Id);
        var inexistente = await Servicio(contexto).ObtenerCamaAsync(int.MaxValue);

        Assert.NotNull(cama);
        Assert.Equal(habitacion.Id, cama.HabitacionId);
        Assert.Equal(habitacion.Codigo, cama.HabitacionCodigo);
        Assert.Equal("Z", cama.Codigo);
        Assert.Null(inexistente);
    }

    // ---------- Dar de baja habitaciones ----------

    [Fact]
    public async Task Dar_de_baja_una_habitacion_la_desactiva_y_lo_deja_en_la_auditoria()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).CambiarEstadoAsync(habitacion.Id, activa: false, actor);
            Assert.True(resultado.Exito, resultado.Error);
        }

        Assert.False((await HabitacionPorIdAsync(habitacion.Id)).Activa);

        var registro = Assert.Single(await AuditoriasAsync(actor));
        Assert.Equal(AccionesAuditoria.HabitacionDesactivada, registro.Accion);
        Assert.Equal("Habitacion", registro.Entidad);
        Assert.Equal(habitacion.Id.ToString(), registro.EntidadId);
        Assert.Contains(habitacion.Codigo, registro.Detalle);
    }

    [Fact]
    public async Task Una_habitacion_de_baja_deja_todas_sus_camas_fuera_de_servicio_y_al_activarla_vuelven()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });

        await using var contexto = db.CrearContexto();
        await Servicio(contexto).CambiarEstadoAsync(habitacion.Id, activa: false, actor);

        var deBaja = await Servicio(contexto).ObtenerAsync(habitacion.Id);
        Assert.NotNull(deBaja);
        Assert.All(deBaja.Camas, c => Assert.Equal(EstadoDeCama.FueraDeServicio, deBaja.EstadoDe(c)));

        await Servicio(contexto).CambiarEstadoAsync(habitacion.Id, activa: true, actor);

        var activa = await Servicio(contexto).ObtenerAsync(habitacion.Id);
        Assert.NotNull(activa);
        Assert.All(activa.Camas, c => Assert.Equal(EstadoDeCama.Libre, activa.EstadoDe(c)));
        Assert.Equal(
            new[] { AccionesAuditoria.HabitacionDesactivada, AccionesAuditoria.HabitacionActivada },
            (await AuditoriasAsync(actor)).OrderBy(a => a.Id).Select(a => a.Accion).ToArray());
    }

    [Fact]
    public async Task No_se_puede_dar_de_baja_una_habitacion_con_pacientes_hospitalizados()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var conUno = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });
        var conDos = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });
        await HospitalizarAsync(conUno.Camas[0].Id);
        await HospitalizarAsync(conDos.Camas[0].Id);
        await HospitalizarAsync(conDos.Camas[1].Id);

        await using var contexto = db.CrearContexto();
        var unPaciente = await Servicio(contexto).CambiarEstadoAsync(conUno.Id, activa: false, actor);
        var dosPacientes = await Servicio(contexto).CambiarEstadoAsync(conDos.Id, activa: false, actor);

        Assert.False(unPaciente.Exito);
        Assert.Contains("1 paciente hospitalizado", unPaciente.Error);
        Assert.Contains("Registra primero su egreso", unPaciente.Error);
        Assert.False(dosPacientes.Exito);
        Assert.Contains("2 pacientes hospitalizados", dosPacientes.Error);

        // No cambió nada y no quedó en la auditoría.
        Assert.True((await HabitacionPorIdAsync(conUno.Id)).Activa);
        Assert.True((await HabitacionPorIdAsync(conDos.Id)).Activa);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Una_hospitalizacion_que_ya_tuvo_egreso_no_impide_la_baja()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);
        await HospitalizarAsync(habitacion.Cama.Id, egreso: IngresoAyer.AddHours(5));

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CambiarEstadoAsync(habitacion.Id, activa: false, actor);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Fact]
    public async Task Repetir_el_mismo_cambio_de_estado_no_es_error_ni_ensucia_la_auditoria()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);

        await using var contexto = db.CrearContexto();
        var yaActiva = await Servicio(contexto).CambiarEstadoAsync(habitacion.Id, activa: true, actor);

        Assert.True(yaActiva.Exito);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Cambiar_el_estado_de_una_habitacion_que_no_existe_lo_dice()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CambiarEstadoAsync(int.MaxValue, activa: false, "nadie");

        Assert.Equal("La habitación no existe.", resultado.Error);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_la_habitacion_no_queda_de_baja()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new HabitacionService(contexto, new AuditoriaQueFalla());
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CambiarEstadoAsync(habitacion.Id, activa: false, actor));
        }

        Assert.True((await HabitacionPorIdAsync(habitacion.Id)).Activa);
    }

    // ---------- Sacar camas de servicio ----------

    [Fact]
    public async Task Sacar_una_cama_de_servicio_la_deja_fuera_y_lo_deja_en_la_auditoria()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: new[] { "A", "B" });
        var cama = habitacion.Camas[0];

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).CambiarEstadoDeCamaAsync(cama.Id, activa: false, actor);
            Assert.True(resultado.Exito, resultado.Error);
        }

        Assert.False((await CamaPorIdAsync(cama.Id)).Activa);
        Assert.True((await CamaPorIdAsync(habitacion.Camas[1].Id)).Activa); // la otra cama no cambia

        var registro = Assert.Single(await AuditoriasAsync(actor));
        Assert.Equal(AccionesAuditoria.CamaFueraDeServicio, registro.Accion);
        Assert.Equal("Cama", registro.Entidad);
        Assert.Equal(cama.Id.ToString(), registro.EntidadId);
        Assert.Contains(cama.Nombre, registro.Detalle);
    }

    [Fact]
    public async Task Una_cama_fuera_de_servicio_se_puede_volver_a_poner_en_servicio()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camasEnServicio: false);

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).CambiarEstadoDeCamaAsync(habitacion.Cama.Id, activa: true, actor);
            Assert.True(resultado.Exito, resultado.Error);
        }

        Assert.True((await CamaPorIdAsync(habitacion.Cama.Id)).Activa);
        Assert.Equal(AccionesAuditoria.CamaEnServicio, Assert.Single(await AuditoriasAsync(actor)).Accion);
    }

    [Fact]
    public async Task No_se_puede_sacar_de_servicio_una_cama_con_un_paciente_hospitalizado()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);
        await HospitalizarAsync(habitacion.Cama.Id);

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CambiarEstadoDeCamaAsync(habitacion.Cama.Id, activa: false, actor);

        Assert.False(resultado.Exito);
        Assert.Contains(habitacion.Cama.Nombre, resultado.Error);
        Assert.Contains("tiene un paciente hospitalizado", resultado.Error);
        Assert.True((await CamaPorIdAsync(habitacion.Cama.Id)).Activa);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Repetir_el_cambio_de_estado_de_una_cama_no_ensucia_la_auditoria()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);

        await using var contexto = db.CrearContexto();
        var resultado = await Servicio(contexto).CambiarEstadoDeCamaAsync(habitacion.Cama.Id, activa: true, actor);

        Assert.True(resultado.Exito);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Cambiar_el_estado_de_una_cama_que_no_existe_lo_dice()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CambiarEstadoDeCamaAsync(int.MaxValue, activa: false, "nadie");

        Assert.Equal("La cama no existe.", resultado.Error);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_la_cama_no_queda_fuera_de_servicio()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new HabitacionService(contexto, new AuditoriaQueFalla());
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.CambiarEstadoDeCamaAsync(habitacion.Cama.Id, activa: false, actor));
        }

        Assert.True((await CamaPorIdAsync(habitacion.Cama.Id)).Activa);
    }

    // ---------- Consultar ----------

    [Fact]
    public async Task ObtenerAsync_devuelve_las_camas_ordenadas_con_su_estado()
    {
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(
            db, tipo: TiposDePrueba.Individual, camas: new[] { "C", "A", "B" });
        var (c, a) = (habitacion.Camas[0], habitacion.Camas[1]);
        await HospitalizarAsync(a.Id);

        var actor = await CitasDePrueba.CrearActorAsync(db);
        await using var contexto = db.CrearContexto();
        await Servicio(contexto).CambiarEstadoDeCamaAsync(c.Id, activa: false, actor);

        var detalle = await Servicio(contexto).ObtenerAsync(habitacion.Id);

        Assert.NotNull(detalle);
        Assert.Equal(habitacion.Codigo, detalle.Codigo);
        Assert.Equal("Individual", detalle.TipoTexto);
        Assert.Equal(new[] { "A", "B", "C" }, detalle.Camas.Select(x => x.Codigo).ToArray());
        Assert.Equal(EstadoDeCama.Ocupada, detalle.EstadoDe(detalle.Camas[0]));
        Assert.Equal(EstadoDeCama.Libre, detalle.EstadoDe(detalle.Camas[1]));
        Assert.Equal(EstadoDeCama.FueraDeServicio, detalle.EstadoDe(detalle.Camas[2]));
    }

    [Fact]
    public async Task ObtenerAsync_de_una_habitacion_que_no_existe_devuelve_nulo()
    {
        await using var contexto = db.CrearContexto();

        Assert.Null(await Servicio(contexto).ObtenerAsync(int.MaxValue));
    }

    [Fact]
    public async Task Listar_solo_muestra_las_activas_ordenadas_por_codigo_y_cuenta_sus_camas()
    {
        var marca = HospitalizacionesDePrueba.CodigoUnico();
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var segunda = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-B", camas: new[] { "A", "B", "C" });
        await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-A", tipo: TiposDePrueba.Individual, camas: Array.Empty<string>());
        await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-Z", activa: false, camas: new[] { "A", "B" });

        await using var contexto = db.CrearContexto();
        await Servicio(contexto).CambiarEstadoDeCamaAsync(segunda.Camas[1].Id, activa: false, actor);

        var activas = await Servicio(contexto).ListarAsync(marca, incluirInactivas: false, pagina: 1);

        Assert.Equal(new[] { $"{marca}-A", $"{marca}-B" }, activas.Elementos.Select(h => h.Codigo).ToArray());
        var sinCamas = activas.Elementos[0];
        Assert.Equal(("Individual", 0, 0), (sinCamas.TipoTexto, sinCamas.TotalCamas, sinCamas.CamasEnServicio));
        var conCamas = activas.Elementos[1];
        Assert.Equal((3, 2), (conCamas.TotalCamas, conCamas.CamasEnServicio)); // una de las tres está fuera de servicio

        var todas = await Servicio(contexto).ListarAsync(marca, incluirInactivas: true, pagina: 1);

        Assert.Equal(3, todas.Total);
        var deBaja = todas.Elementos.Single(h => h.Codigo == $"{marca}-Z");
        Assert.False(deBaja.Activa);
        Assert.Equal((2, 0), (deBaja.TotalCamas, deBaja.CamasEnServicio)); // una habitación de baja no tiene camas en servicio
    }

    [Fact]
    public async Task Listar_pagina_de_diez_en_diez_y_busca_por_parte_del_codigo()
    {
        var marca = HospitalizacionesDePrueba.CodigoUnico();
        for (var i = 1; i <= 12; i++)
        {
            await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-{i:00}", camas: Array.Empty<string>());
        }

        await using var contexto = db.CrearContexto();
        var primera = await Servicio(contexto).ListarAsync(marca, false, 1);
        var segunda = await Servicio(contexto).ListarAsync(marca, false, 2);
        var buscada = await Servicio(contexto).ListarAsync($"{marca}-07", false, 1);
        var vacia = await Servicio(contexto).ListarAsync("no-existe-" + marca, false, 1);

        Assert.Equal(12, primera.Total);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal(2, segunda.Elementos.Count);
        Assert.Equal($"{marca}-11", segunda.Elementos[0].Codigo);
        Assert.Equal($"{marca}-07", Assert.Single(buscada.Elementos).Codigo);
        Assert.Empty(vacia.Elementos);
    }
}
