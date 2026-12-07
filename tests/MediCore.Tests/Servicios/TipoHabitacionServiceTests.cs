using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Habitaciones;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-49: el catálogo de tipos de habitación (tabla normalizada). Crear, renombrar y dar de baja con las mismas reglas que las demás bajas
/// lógicas: nombres limpios y sin repetir (también contra la base de datos), no se da de baja un tipo que usan habitaciones activas, la baja
/// se audita sin dejar nada a medias, y una habitación solo recibe tipos activos (aunque conserva el suyo si después se da de baja).
/// </summary>
public class TipoHabitacionServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 12, 5, 10, 0, 0));

    private static TipoHabitacionService Servicio(AppDbContext contexto) => new(contexto, new AuditService(contexto, Reloj));

    private static HabitacionService ServicioDeHabitaciones(AppDbContext contexto) => new(contexto, new AuditService(contexto, Reloj));

    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    /// <summary>Un nombre distinto en cada llamada ("T" y 32 caracteres): cabe en los 50 y permite buscar solo lo de una prueba.</summary>
    private static string NombreUnico() => $"T{Guid.NewGuid():N}";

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

    private async Task<int> CrearTipoAsync(string? nombre = null, bool activo = true)
    {
        await using var contexto = db.CrearContexto();
        var tipo = new TipoHabitacion { Nombre = nombre ?? NombreUnico(), Activo = activo };
        contexto.TiposHabitacion.Add(tipo);
        await contexto.SaveChangesAsync();
        return tipo.Id;
    }

    private async Task<TipoHabitacion> TipoPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.TiposHabitacion.AsNoTracking().SingleAsync(t => t.Id == id);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId).OrderBy(a => a.Id).ToListAsync();
    }

    /// <summary>Crea una habitación con ese tipo directo en la base de datos (sin pasar por las reglas del servicio).</summary>
    private async Task<int> CrearHabitacionAsync(int tipoId, bool activa = true)
    {
        await using var contexto = db.CrearContexto();
        var habitacion = new Habitacion { Codigo = HospitalizacionesDePrueba.CodigoUnico(), TipoHabitacionId = tipoId, Activa = activa };
        contexto.Habitaciones.Add(habitacion);
        await contexto.SaveChangesAsync();
        return habitacion.Id;
    }

    // ---------- Los tipos que crea la migración ----------

    [Fact]
    public async Task La_migracion_deja_los_tres_tipos_de_siempre_activos()
    {
        await using var contexto = db.CrearContexto();

        var tipos = await contexto.TiposHabitacion
            .AsNoTracking()
            .Where(t => new[] { "General", "Individual", "Cuidados intensivos" }.Contains(t.Nombre))
            .ToListAsync();

        Assert.Equal(3, tipos.Count);
        Assert.All(tipos, t => Assert.True(t.Activo));
    }

    // ---------- Crear ----------

    [Fact]
    public async Task Crear_guarda_un_tipo_activo_con_el_nombre_limpio()
    {
        var marca = NombreUnico();
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CrearAsync($"  {marca}   Aislamiento  ");

        Assert.True(resultado.Exito, resultado.Error);
        await using var lectura = db.CrearContexto();
        var guardado = await lectura.TiposHabitacion.AsNoTracking().SingleAsync(t => t.Nombre == $"{marca} Aislamiento");
        Assert.True(guardado.Activo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Crear_rechaza_un_nombre_vacio(string nombre)
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CrearAsync(nombre);

        Assert.False(resultado.Exito);
        Assert.Contains("nombre del tipo", resultado.Error);
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_demasiado_largo_y_acepta_uno_justo_en_el_limite()
    {
        await using var contexto = db.CrearContexto();
        var largo = new string('A', 51);
        var limite = $"L{Guid.NewGuid():N}{new string('x', 17)}"; // 1 + 32 + 17 = 50

        var rechazado = await Servicio(contexto).CrearAsync(largo);
        var aceptado = await Servicio(contexto).CrearAsync(limite);

        Assert.Equal(50, limite.Length);
        Assert.False(rechazado.Exito);
        Assert.Contains("50 caracteres", rechazado.Error);
        Assert.True(aceptado.Exito, aceptado.Error);
    }

    [Fact]
    public async Task Crear_rechaza_un_nombre_repetido_sin_distinguir_mayusculas_ni_espacios_de_mas()
    {
        var nombre = NombreUnico();
        await CrearTipoAsync(nombre);
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CrearAsync($"  {nombre.ToLowerInvariant()}  ");

        Assert.False(resultado.Exito);
        Assert.Contains("Ya existe un tipo de habitación con ese nombre", resultado.Error);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_tipos_con_el_mismo_nombre_y_un_nombre_vacio()
    {
        var nombre = NombreUnico();
        await CrearTipoAsync(nombre);

        // Aunque cambien las mayúsculas: SQL Server compara sin distinguirlas.
        var repetido = await Assert.ThrowsAsync<DbUpdateException>(() => CrearTipoAsync(nombre.ToUpperInvariant()));
        Assert.Contains("IX_TiposHabitacion_Nombre", ErrorDeSql(repetido)?.Message);

        await using var contexto = db.CrearContexto();
        var vacio = await Record.ExceptionAsync(() => contexto.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [TiposHabitacion] ([Nombre], [Activo]) VALUES ({"   "}, 1)"));
        Assert.Contains("CK_TiposHabitacion_Nombre_NoVacio", ErrorDeSql(vacio)?.Message);
    }

    // ---------- Renombrar ----------

    [Fact]
    public async Task Renombrar_cambia_el_nombre_y_las_habitaciones_lo_muestran()
    {
        var tipoId = await CrearTipoAsync();
        var habitacionId = await CrearHabitacionAsync(tipoId);
        var nuevo = NombreUnico();

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).RenombrarAsync(tipoId, $" {nuevo} ");
            Assert.True(resultado.Exito, resultado.Error);
        }

        Assert.Equal(nuevo, (await TipoPorIdAsync(tipoId)).Nombre);
        await using var lectura = db.CrearContexto();
        var detalle = await ServicioDeHabitaciones(lectura).ObtenerAsync(habitacionId);
        Assert.Equal(nuevo, detalle!.TipoTexto);
    }

    [Fact]
    public async Task Renombrar_permite_conservar_el_propio_nombre_y_rechaza_el_de_otro_tipo()
    {
        var uno = await CrearTipoAsync();
        var otro = await CrearTipoAsync();
        var nombreDeUno = (await TipoPorIdAsync(uno)).Nombre;
        var nombreDelOtro = (await TipoPorIdAsync(otro)).Nombre;
        await using var contexto = db.CrearContexto();

        var propio = await Servicio(contexto).RenombrarAsync(uno, nombreDeUno.ToUpperInvariant());
        var ajeno = await Servicio(contexto).RenombrarAsync(uno, nombreDelOtro);

        Assert.True(propio.Exito, propio.Error);
        Assert.False(ajeno.Exito);
        Assert.Contains("Ya existe un tipo de habitación con ese nombre", ajeno.Error);
    }

    [Fact]
    public async Task Renombrar_un_tipo_que_no_existe_lo_dice()
    {
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).RenombrarAsync(int.MaxValue, "Algo");

        Assert.Equal("El tipo de habitación no existe.", resultado.Error);
    }

    // ---------- Baja lógica ----------

    [Fact]
    public async Task Dar_de_baja_un_tipo_sin_habitaciones_activas_lo_desactiva_y_lo_audita()
    {
        var tipoId = await CrearTipoAsync();
        await CrearHabitacionAsync(tipoId, activa: false); // una habitación de baja no impide la baja del tipo
        var actor = await CitasDePrueba.CrearActorAsync(db);

        await using (var contexto = db.CrearContexto())
        {
            var resultado = await Servicio(contexto).CambiarEstadoAsync(tipoId, activo: false, actor);
            Assert.True(resultado.Exito, resultado.Error);
        }

        Assert.False((await TipoPorIdAsync(tipoId)).Activo);
        var registro = Assert.Single(await AuditoriasAsync(actor));
        Assert.Equal(AccionesAuditoria.TipoHabitacionDesactivado, registro.Accion);
        Assert.Equal("TipoHabitacion", registro.Entidad);
        Assert.Equal(tipoId.ToString(), registro.EntidadId);
    }

    [Fact]
    public async Task No_se_puede_dar_de_baja_un_tipo_que_usan_habitaciones_activas()
    {
        var tipoId = await CrearTipoAsync();
        await CrearHabitacionAsync(tipoId);
        await CrearHabitacionAsync(tipoId);
        var actor = await CitasDePrueba.CrearActorAsync(db);
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CambiarEstadoAsync(tipoId, activo: false, actor);

        Assert.False(resultado.Exito);
        Assert.Contains("2 habitaciones activas", resultado.Error);
        Assert.True((await TipoPorIdAsync(tipoId)).Activo);
        Assert.Empty(await AuditoriasAsync(actor));
    }

    [Fact]
    public async Task Reactivar_un_tipo_lo_audita_y_repetir_la_operacion_no_ensucia_la_auditoria()
    {
        var tipoId = await CrearTipoAsync(activo: false);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        await using var contexto = db.CrearContexto();
        Assert.True((await Servicio(contexto).CambiarEstadoAsync(tipoId, activo: true, actor)).Exito);
        Assert.True((await Servicio(contexto).CambiarEstadoAsync(tipoId, activo: true, actor)).Exito); // ya estaba activo

        Assert.True((await TipoPorIdAsync(tipoId)).Activo);
        var registro = Assert.Single(await AuditoriasAsync(actor));
        Assert.Equal(AccionesAuditoria.TipoHabitacionActivado, registro.Accion);
    }

    [Fact]
    public async Task Cambiar_el_estado_de_un_tipo_que_no_existe_lo_dice()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        await using var contexto = db.CrearContexto();

        var resultado = await Servicio(contexto).CambiarEstadoAsync(int.MaxValue, activo: false, actor);

        Assert.Equal("El tipo de habitación no existe.", resultado.Error);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_la_baja_del_tipo_se_deshace()
    {
        var tipoId = await CrearTipoAsync();
        var actor = await CitasDePrueba.CrearActorAsync(db);
        await using var contexto = db.CrearContexto();
        var servicio = new TipoHabitacionService(contexto, new AuditoriaQueFalla());

        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CambiarEstadoAsync(tipoId, activo: false, actor));

        Assert.True((await TipoPorIdAsync(tipoId)).Activo);
    }

    // ---------- Consultar ----------

    [Fact]
    public async Task Listar_solo_muestra_los_activos_ordenados_por_nombre_y_cuenta_sus_habitaciones_activas()
    {
        var marca = NombreUnico();
        var b = await CrearTipoAsync($"{marca}-B");
        await CrearTipoAsync($"{marca}-A");
        await CrearTipoAsync($"{marca}-Z", activo: false);
        await CrearHabitacionAsync(b);
        await CrearHabitacionAsync(b);
        await CrearHabitacionAsync(b, activa: false); // no cuenta

        await using var contexto = db.CrearContexto();
        var activos = await Servicio(contexto).ListarAsync(marca, incluirInactivos: false, pagina: 1);
        var todos = await Servicio(contexto).ListarAsync(marca, incluirInactivos: true, pagina: 1);

        Assert.Equal(new[] { $"{marca}-A", $"{marca}-B" }, activos.Elementos.Select(t => t.Nombre).ToArray());
        Assert.Equal(new[] { 0, 2 }, activos.Elementos.Select(t => t.HabitacionesActivas).ToArray());
        Assert.Equal(3, todos.Total);
        Assert.False(todos.Elementos.Single(t => t.Nombre == $"{marca}-Z").Activo);
    }

    [Fact]
    public async Task ListarActivos_agrega_los_tipos_pedidos_aunque_esten_de_baja()
    {
        var activo = await CrearTipoAsync();
        var deBaja = await CrearTipoAsync(activo: false);
        var otroDeBaja = await CrearTipoAsync(activo: false);
        await using var contexto = db.CrearContexto();

        var sinExtra = (await Servicio(contexto).ListarActivosAsync()).Select(t => t.Id).ToList();
        var conExtra = (await Servicio(contexto).ListarActivosAsync([deBaja])).Select(t => t.Id).ToList();

        Assert.Contains(activo, sinExtra);
        Assert.DoesNotContain(deBaja, sinExtra);
        Assert.Contains(deBaja, conExtra);
        Assert.DoesNotContain(otroDeBaja, conExtra);
    }

    [Fact]
    public async Task Obtener_un_tipo_que_no_existe_devuelve_nulo()
    {
        await using var contexto = db.CrearContexto();

        Assert.Null(await Servicio(contexto).ObtenerAsync(int.MaxValue));
    }

    // ---------- Habitaciones: solo tipos activos ----------

    [Fact]
    public async Task Crear_una_habitacion_con_un_tipo_de_baja_se_rechaza()
    {
        var deBaja = await CrearTipoAsync(activo: false);
        var codigo = HospitalizacionesDePrueba.CodigoUnico();
        await using var contexto = db.CrearContexto();

        var resultado = await ServicioDeHabitaciones(contexto).CrearAsync(new DatosHabitacion(codigo, deBaja));

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.False(await contexto.Habitaciones.AnyAsync(h => h.Codigo == codigo));
    }

    [Fact]
    public async Task Una_habitacion_conserva_su_tipo_aunque_despues_se_de_de_baja_pero_no_puede_cambiar_a_otro_de_baja()
    {
        var tipoId = await CrearTipoAsync();
        var otroDeBaja = await CrearTipoAsync(activo: false);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db);
        var actor = await CitasDePrueba.CrearActorAsync(db);

        await using var contexto = db.CrearContexto();
        var servicio = ServicioDeHabitaciones(contexto);

        // Se le asigna el tipo (todavía activo). Para poder dar de baja el tipo, la habitación debe estar de baja también: un tipo no se
        // da de baja mientras lo usen habitaciones activas.
        Assert.True((await servicio.ActualizarAsync(habitacion.Id, new DatosHabitacion(habitacion.Codigo, tipoId))).Exito);
        Assert.True((await servicio.CambiarEstadoAsync(habitacion.Id, activa: false, actor)).Exito);
        Assert.True((await Servicio(contexto).CambiarEstadoAsync(tipoId, activo: false, actor)).Exito);

        var conservar = await servicio.ActualizarAsync(habitacion.Id, new DatosHabitacion(habitacion.Codigo, tipoId));
        var cambiarADeBaja = await servicio.ActualizarAsync(habitacion.Id, new DatosHabitacion(habitacion.Codigo, otroDeBaja));

        Assert.True(conservar.Exito, conservar.Error);
        Assert.False(cambiarADeBaja.Exito);
        Assert.Contains("dado de baja", cambiarADeBaja.Error);
    }
}
