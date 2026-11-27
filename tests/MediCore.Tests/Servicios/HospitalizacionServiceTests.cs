using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Pacientes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-18, RF-19, RF-20, RF-21, CU-07, CU-08 y RN-03: ingresar y egresar pacientes y ver el tablero de camas. Se prueba el servicio con la
/// base de datos real: que cada ingreso y egreso se guarde junto con su auditoría o no se guarde nada (RNF-05), que una cama no tenga dos
/// hospitalizaciones activas (en el servicio, en la base de datos y con varios intentos simultáneos), que el egreso libere la cama y
/// que no se pueda dar de baja a un paciente hospitalizado.
///
/// Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00. Las pruebas de una clase corren una tras otra sobre la misma base
/// de datos; por eso las cifras globales de ocupación se comparan como diferencia entre "antes" y "después".
/// </summary>
public class HospitalizacionServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime Ahora = new(2026, 11, 11, 10, 0, 0);
    private static readonly DateTime IngresoAyer = new(2026, 11, 10, 8, 0, 0);

    private static HospitalizacionService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

    private static HabitacionService ServicioDeHabitaciones(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj));

    private static PacienteService ServicioDePacientes(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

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

    private sealed record Escenario(string ActorId, HabitacionDePrueba Habitacion, Paciente Paciente)
    {
        public CamaDePrueba Cama => Habitacion.Cama;
    }

    /// <summary>Quien hace las acciones, una habitación en servicio (con una cama "A", salvo que se indiquen otras) y un paciente activo.</summary>
    private async Task<Escenario> PrepararAsync(string[]? camas = null)
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, camas: camas);
        var paciente = await NuevoPacienteAsync();
        return new Escenario(actor, habitacion, paciente);
    }

    private Task<Paciente> NuevoPacienteAsync(bool activo = true) =>
        PacientesDePrueba.CrearAsync(db, PacientesDePrueba.MarcaUnica(), activo: activo);

    private static string NombreDe(Paciente paciente) => $"{paciente.Nombre} {paciente.Apellidos}";

    private async Task<Resultado> IngresarAsync(string actorId, int pacienteId, int camaId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).IngresarAsync(new NuevoIngreso(pacienteId, camaId), actorId);
    }

    private async Task<Resultado> EgresarAsync(string actorId, int hospitalizacionId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).EgresarAsync(hospitalizacionId, actorId);
    }

    private async Task<List<Hospitalizacion>> HospitalizacionesDeCamaAsync(int camaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Hospitalizaciones.AsNoTracking().Where(h => h.CamaId == camaId).OrderBy(h => h.Id).ToListAsync();
    }

    private async Task<Hospitalizacion> HospitalizacionPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Hospitalizaciones.AsNoTracking().SingleAsync(h => h.Id == id);
    }

    private async Task<int> ActivasDelPacienteAsync(int pacienteId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Hospitalizaciones.CountAsync(h => h.PacienteId == pacienteId && h.FechaEgreso == null);
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string actorId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == actorId && a.Accion == accion).ToListAsync();
    }

    private async Task<Cama> CamaPorIdAsync(int id)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Camas.AsNoTracking().SingleAsync(c => c.Id == id);
    }

    private async Task PonerFueraDeServicioAsync(string actorId, int camaId)
    {
        await using var contexto = db.CrearContexto();
        var resultado = await ServicioDeHabitaciones(contexto).CambiarEstadoDeCamaAsync(camaId, activa: false, actorId);
        Assert.True(resultado.Exito, resultado.Error);
    }

    /// <summary>Comprueba que un intento rechazado no dejó rastro: ni hospitalización ni auditoría.</summary>
    private async Task AfirmarQueNoSeIngresoNadaAsync(Escenario e, string accion = AccionesAuditoria.IngresoRegistrado)
    {
        Assert.Empty(await HospitalizacionesDeCamaAsync(e.Cama.Id));
        Assert.Empty(await AuditoriasAsync(e.ActorId, accion));
    }

    // ---------- Ingresar: lo que se guarda ----------

    [Fact]
    public async Task Ingresar_guarda_la_hospitalizacion_con_la_hora_actual_y_la_deja_en_la_auditoria()
    {
        var e = await PrepararAsync();

        var resultado = await IngresarAsync(e.ActorId, e.Paciente.Id, e.Cama.Id);

        Assert.True(resultado.Exito, resultado.Error);
        var hospitalizacion = Assert.Single(await HospitalizacionesDeCamaAsync(e.Cama.Id));
        Assert.Equal(e.Paciente.Id, hospitalizacion.PacienteId);
        Assert.Equal(Ahora, hospitalizacion.FechaIngreso);
        Assert.Null(hospitalizacion.FechaEgreso);

        var registro = Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.IngresoRegistrado));
        Assert.Equal("Hospitalizacion", registro.Entidad);
        Assert.Equal(hospitalizacion.Id.ToString(), registro.EntidadId);
        Assert.Contains(NombreDe(e.Paciente), registro.Detalle);
        Assert.Contains(e.Cama.Nombre, registro.Detalle);
    }

    [Fact]
    public async Task Despues_de_ingresar_la_cama_se_ve_ocupada_con_su_paciente()
    {
        var e = await PrepararAsync();
        await IngresarAsync(e.ActorId, e.Paciente.Id, e.Cama.Id);

        await using var contexto = db.CrearContexto();
        var tablero = await Servicio(contexto).ObtenerTableroAsync();

        var cama = tablero.Habitaciones.Single(h => h.Id == e.Habitacion.Id).Camas.Single();
        Assert.Equal(EstadoDeCama.Ocupada, cama.Estado);
        Assert.Equal(NombreDe(e.Paciente), cama.Paciente?.Paciente);
        Assert.Equal(Ahora, cama.Paciente?.FechaIngreso);
    }

    // ---------- Ingresar: reglas (RN-03, RF-19) ----------

    [Fact]
    public async Task Una_cama_ocupada_no_se_asigna_a_otro_paciente()
    {
        var e = await PrepararAsync();
        var otro = await NuevoPacienteAsync();
        Assert.True((await IngresarAsync(e.ActorId, e.Paciente.Id, e.Cama.Id)).Exito);

        var segundo = await IngresarAsync(e.ActorId, otro.Id, e.Cama.Id);

        Assert.False(segundo.Exito);
        Assert.Contains(e.Cama.Nombre, segundo.Error);
        Assert.Contains("ya está ocupada", segundo.Error);

        // Queda solo la primera hospitalización, y una sola auditoría.
        Assert.Equal(e.Paciente.Id, Assert.Single(await HospitalizacionesDeCamaAsync(e.Cama.Id)).PacienteId);
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.IngresoRegistrado));
    }

    [Fact]
    public async Task Un_paciente_hospitalizado_no_puede_ingresar_en_otra_cama()
    {
        var e = await PrepararAsync(camas: new[] { "A", "B" });
        Assert.True((await IngresarAsync(e.ActorId, e.Paciente.Id, e.Habitacion.Camas[0].Id)).Exito);

        var segunda = await IngresarAsync(e.ActorId, e.Paciente.Id, e.Habitacion.Camas[1].Id);

        Assert.False(segunda.Exito);
        Assert.Contains("ya está hospitalizado", segunda.Error);
        Assert.Contains(e.Habitacion.Camas[0].Nombre, segunda.Error);
        Assert.Empty(await HospitalizacionesDeCamaAsync(e.Habitacion.Camas[1].Id));
        Assert.Equal(1, await ActivasDelPacienteAsync(e.Paciente.Id));
    }

    [Fact]
    public async Task No_se_ingresa_a_un_paciente_dado_de_baja()
    {
        var e = await PrepararAsync();
        var deBaja = await NuevoPacienteAsync(activo: false);

        var resultado = await IngresarAsync(e.ActorId, deBaja.Id, e.Cama.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        await AfirmarQueNoSeIngresoNadaAsync(e);
    }

    [Fact]
    public async Task No_se_ingresa_a_un_paciente_ni_en_una_cama_que_no_existen()
    {
        var e = await PrepararAsync();

        var sinPaciente = await IngresarAsync(e.ActorId, int.MaxValue, e.Cama.Id);
        var sinCama = await IngresarAsync(e.ActorId, e.Paciente.Id, int.MaxValue);

        Assert.Equal("El paciente no existe.", sinPaciente.Error);
        Assert.Equal("La cama no existe.", sinCama.Error);
        await AfirmarQueNoSeIngresoNadaAsync(e);
        Assert.Equal(0, await ActivasDelPacienteAsync(e.Paciente.Id));
    }

    [Fact]
    public async Task No_se_ingresa_en_una_cama_fuera_de_servicio()
    {
        var e = await PrepararAsync();
        await PonerFueraDeServicioAsync(e.ActorId, e.Cama.Id);

        var resultado = await IngresarAsync(e.ActorId, e.Paciente.Id, e.Cama.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("fuera de servicio", resultado.Error);
        await AfirmarQueNoSeIngresoNadaAsync(e);
    }

    [Fact]
    public async Task No_se_ingresa_en_una_cama_de_una_habitacion_de_baja()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var habitacion = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, activa: false);
        var paciente = await NuevoPacienteAsync();

        var resultado = await IngresarAsync(actor, paciente.Id, habitacion.Cama.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("fuera de servicio", resultado.Error);
        Assert.Empty(await HospitalizacionesDeCamaAsync(habitacion.Cama.Id));
    }

    // ---------- La base de datos como segunda defensa ----------

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_hospitalizaciones_activas_en_la_misma_cama()
    {
        var e = await PrepararAsync();
        var otro = await NuevoPacienteAsync();
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => HospitalizacionesDePrueba.HospitalizarAsync(db, otro.Id, e.Cama.Id, IngresoAyer));

        Assert.Contains("UX_Hospitalizaciones_CamaId_Activa", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_hospitalizaciones_activas_del_mismo_paciente()
    {
        var e = await PrepararAsync(camas: new[] { "A", "B" });
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Habitacion.Camas[0].Id, IngresoAyer);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Habitacion.Camas[1].Id, IngresoAyer));

        Assert.Contains("UX_Hospitalizaciones_PacienteId_Activa", ErrorDeSql(error)?.Message);
    }

    [Fact]
    public async Task La_base_de_datos_permite_una_hospitalizacion_nueva_si_la_anterior_ya_tiene_egreso()
    {
        var e = await PrepararAsync();
        var otro = await NuevoPacienteAsync();
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer, egreso: IngresoAyer.AddHours(4));

        // La misma cama con otro paciente, y el primer paciente otra vez en la misma cama: el egreso cerró la anterior.
        await HospitalizacionesDePrueba.HospitalizarAsync(db, otro.Id, e.Cama.Id, IngresoAyer.AddHours(5), egreso: IngresoAyer.AddHours(6));
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer.AddHours(7));

        Assert.Equal(3, (await HospitalizacionesDeCamaAsync(e.Cama.Id)).Count);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_un_egreso_anterior_al_ingreso()
    {
        var e = await PrepararAsync();

        var error = await Assert.ThrowsAsync<DbUpdateException>(() =>
            HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer, egreso: IngresoAyer.AddHours(-1)));

        Assert.Contains("CK_Hospitalizaciones_Egreso_Despues_Ingreso", ErrorDeSql(error)?.Message);
    }

    // ---------- Todo o nada (RNF-05) ----------

    [Fact]
    public async Task Si_la_auditoria_falla_no_queda_el_ingreso()
    {
        var e = await PrepararAsync();

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new HospitalizacionService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.IngresarAsync(new NuevoIngreso(e.Paciente.Id, e.Cama.Id), e.ActorId));
        }

        await AfirmarQueNoSeIngresoNadaAsync(e);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_el_egreso_no_se_guarda_y_el_paciente_sigue_hospitalizado()
    {
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new HospitalizacionService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.EgresarAsync(hospitalizacion.Id, e.ActorId));
        }

        Assert.Null((await HospitalizacionPorIdAsync(hospitalizacion.Id)).FechaEgreso);
        Assert.Empty(await AuditoriasAsync(e.ActorId, AccionesAuditoria.EgresoRegistrado));
    }

    // ---------- Varios intentos a la vez (RN-03, RNF-05) ----------

    [Fact]
    public async Task Si_varias_personas_ocupan_la_misma_cama_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 5;
        var e = await PrepararAsync();
        var pacientes = new List<Paciente>();
        for (var i = 0; i < Intentos; i++)
        {
            pacientes.Add(await NuevoPacienteAsync());
        }

        // Todos esperan en la misma "línea de salida" y arrancan juntos, cada uno con su propia conexión (como pestañas distintas).
        var salida = new TaskCompletionSource();
        var intentos = pacientes.Select(p => Task.Run(async () =>
        {
            await salida.Task;
            return await IngresarAsync(e.ActorId, p.Id, e.Cama.Id);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));

        // Quedó exactamente UNA hospitalización en la cama y una sola auditoría.
        Assert.Single(await HospitalizacionesDeCamaAsync(e.Cama.Id));
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.IngresoRegistrado));
    }

    [Fact]
    public async Task Si_el_mismo_paciente_se_ingresa_en_varias_camas_a_la_vez_solo_queda_en_una()
    {
        var e = await PrepararAsync(camas: new[] { "A", "B", "C", "D", "E" });

        var salida = new TaskCompletionSource();
        var intentos = e.Habitacion.Camas.Select(cama => Task.Run(async () =>
        {
            await salida.Task;
            return await IngresarAsync(e.ActorId, e.Paciente.Id, cama.Id);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.Equal(1, await ActivasDelPacienteAsync(e.Paciente.Id));
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.IngresoRegistrado));
    }

    [Fact]
    public async Task Si_se_ingresa_a_un_paciente_y_se_saca_la_cama_de_servicio_a_la_vez_solo_una_de_las_dos_gana()
    {
        var e = await PrepararAsync();

        var salida = new TaskCompletionSource();
        var ingresar = Task.Run(async () =>
        {
            await salida.Task;
            return await IngresarAsync(e.ActorId, e.Paciente.Id, e.Cama.Id);
        });
        var sacarDeServicio = Task.Run(async () =>
        {
            await salida.Task;
            await using var contexto = db.CrearContexto();
            return await ServicioDeHabitaciones(contexto).CambiarEstadoDeCamaAsync(e.Cama.Id, activa: false, e.ActorId);
        });
        salida.SetResult();
        var resultados = await Task.WhenAll(ingresar, sacarDeServicio);

        Assert.Single(resultados, r => r.Exito);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(resultados, r => !r.Exito).Error));

        // La cama quedó en UNO de los dos estados posibles, nunca mezclado: en servicio con su paciente, o fuera de servicio y vacía.
        var cama = await CamaPorIdAsync(e.Cama.Id);
        var hospitalizaciones = await HospitalizacionesDeCamaAsync(e.Cama.Id);
        if (cama.Activa)
        {
            Assert.Single(hospitalizaciones);
        }
        else
        {
            Assert.Empty(hospitalizaciones);
        }
    }

    // ---------- Egresar (RF-20) ----------

    [Fact]
    public async Task Egresar_cierra_la_hospitalizacion_libera_la_cama_y_lo_deja_en_la_auditoria()
    {
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        var resultado = await EgresarAsync(e.ActorId, hospitalizacion.Id);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(Ahora, (await HospitalizacionPorIdAsync(hospitalizacion.Id)).FechaEgreso);

        // La cama quedó libre en la misma operación: el tablero ya la ve libre y la ocupación la cuenta como libre.
        await using var contexto = db.CrearContexto();
        var cama = (await Servicio(contexto).ObtenerTableroAsync()).Habitaciones.Single(h => h.Id == e.Habitacion.Id).Camas.Single();
        Assert.Equal(EstadoDeCama.Libre, cama.Estado);
        Assert.Null(cama.Paciente);

        var registro = Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.EgresoRegistrado));
        Assert.Equal("Hospitalizacion", registro.Entidad);
        Assert.Equal(hospitalizacion.Id.ToString(), registro.EntidadId);
        Assert.Contains(NombreDe(e.Paciente), registro.Detalle);
        Assert.Contains(e.Cama.Nombre, registro.Detalle);
        Assert.Contains("10/11/2026 08:00", registro.Detalle); // cuándo había ingresado
    }

    [Fact]
    public async Task Despues_del_egreso_la_cama_y_el_paciente_se_pueden_usar_de_nuevo()
    {
        var e = await PrepararAsync(camas: new[] { "A", "B" });
        var otro = await NuevoPacienteAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Habitacion.Camas[0].Id, IngresoAyer);
        await EgresarAsync(e.ActorId, hospitalizacion.Id);

        // Otro paciente ocupa la cama que se liberó, y el primero puede ingresar en otra.
        var otroEnLaMisma = await IngresarAsync(e.ActorId, otro.Id, e.Habitacion.Camas[0].Id);
        var primeroEnOtra = await IngresarAsync(e.ActorId, e.Paciente.Id, e.Habitacion.Camas[1].Id);

        Assert.True(otroEnLaMisma.Exito, otroEnLaMisma.Error);
        Assert.True(primeroEnOtra.Exito, primeroEnOtra.Error);

        // La historia se conserva: la hospitalización cerrada sigue ahí, junto a la nueva.
        Assert.Equal(2, (await HospitalizacionesDeCamaAsync(e.Habitacion.Camas[0].Id)).Count);
    }

    [Fact]
    public async Task Registrar_dos_veces_el_mismo_egreso_se_rechaza_y_no_se_audita_de_nuevo()
    {
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);
        Assert.True((await EgresarAsync(e.ActorId, hospitalizacion.Id)).Exito);

        var segundo = await EgresarAsync(e.ActorId, hospitalizacion.Id);

        Assert.False(segundo.Exito);
        Assert.Contains("ya estaba registrado", segundo.Error);
        Assert.Contains(NombreDe(e.Paciente), segundo.Error);
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.EgresoRegistrado));
    }

    [Fact]
    public async Task Egresar_una_hospitalizacion_que_no_existe_lo_dice()
    {
        var resultado = await EgresarAsync("nadie", int.MaxValue);

        Assert.Equal("La hospitalización no existe.", resultado.Error);
    }

    [Fact]
    public async Task El_egreso_no_puede_ser_anterior_al_ingreso()
    {
        var e = await PrepararAsync();
        var enElFuturo = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, Ahora.AddDays(1));

        var resultado = await EgresarAsync(e.ActorId, enElFuturo.Id);

        Assert.False(resultado.Exito);
        Assert.Contains("anterior a la del ingreso", resultado.Error);
        Assert.Null((await HospitalizacionPorIdAsync(enElFuturo.Id)).FechaEgreso);
    }

    [Fact]
    public async Task Un_egreso_inmediato_no_se_rechaza_por_el_redondeo_de_los_segundos()
    {
        // 10:00:00.9: si la hora se guardara redondeada (10:00:01) y se comparara sin redondear, el egreso parecería "anterior".
        var reloj = new RelojFijo(new DateTime(2026, 11, 11, 10, 0, 0).AddMilliseconds(900));
        var e = await PrepararAsync();

        await using var contexto = db.CrearContexto();
        var servicio = new HospitalizacionService(contexto, new AuditService(contexto, reloj), reloj);
        var ingreso = await servicio.IngresarAsync(new NuevoIngreso(e.Paciente.Id, e.Cama.Id), e.ActorId);
        Assert.True(ingreso.Exito, ingreso.Error);

        var hospitalizacion = Assert.Single(await HospitalizacionesDeCamaAsync(e.Cama.Id));
        Assert.Equal(Ahora, hospitalizacion.FechaIngreso);

        await using var otroContexto = db.CrearContexto();
        var otroServicio = new HospitalizacionService(otroContexto, new AuditService(otroContexto, reloj), reloj);
        var egreso = await otroServicio.EgresarAsync(hospitalizacion.Id, e.ActorId);

        Assert.True(egreso.Exito, egreso.Error);
        Assert.Equal(Ahora, (await HospitalizacionPorIdAsync(hospitalizacion.Id)).FechaEgreso);
    }

    [Fact]
    public async Task Si_varias_personas_registran_el_mismo_egreso_a_la_vez_solo_una_lo_logra()
    {
        const int Intentos = 5;
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(_ => Task.Run(async () =>
        {
            await salida.Task;
            return await EgresarAsync(e.ActorId, hospitalizacion.Id);
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));
        Assert.Equal(Ahora, (await HospitalizacionPorIdAsync(hospitalizacion.Id)).FechaEgreso);
        Assert.Single(await AuditoriasAsync(e.ActorId, AccionesAuditoria.EgresoRegistrado));
    }

    // ---------- Dar de baja a un paciente hospitalizado ----------

    [Fact]
    public async Task No_se_puede_dar_de_baja_a_un_paciente_hospitalizado_pero_si_despues_del_egreso()
    {
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        await using (var contexto = db.CrearContexto())
        {
            var bloqueada = await ServicioDePacientes(contexto).CambiarEstadoAsync(e.Paciente.Id, activo: false, e.ActorId);

            Assert.False(bloqueada.Exito);
            Assert.Contains($"está hospitalizado en la cama {e.Cama.Nombre}", bloqueada.Error);
            Assert.Contains("Registra primero su egreso", bloqueada.Error);
        }

        await using (var contexto = db.CrearContexto())
        {
            Assert.True((await contexto.Pacientes.AsNoTracking().SingleAsync(p => p.Id == e.Paciente.Id)).Activo);
            Assert.Empty(await contexto.RegistrosAuditoria.Where(a => a.UsuarioId == e.ActorId && a.Accion == AccionesAuditoria.PacienteDesactivado).ToListAsync());
        }

        Assert.True((await EgresarAsync(e.ActorId, hospitalizacion.Id)).Exito);

        await using var despues = db.CrearContexto();
        var permitida = await ServicioDePacientes(despues).CambiarEstadoAsync(e.Paciente.Id, activo: false, e.ActorId);
        Assert.True(permitida.Exito, permitida.Error);
    }

    // ---------- Tablero y ocupación (RF-21) ----------

    [Fact]
    public async Task El_tablero_muestra_cada_cama_con_su_estado_y_la_ocupacion_cuadra()
    {
        var marca = HospitalizacionesDePrueba.CodigoUnico();
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var paciente = await NuevoPacienteAsync();

        OcupacionDeCamas antes;
        await using (var contexto = db.CrearContexto())
        {
            antes = await Servicio(contexto).ObtenerOcupacionAsync();
        }

        // Dos habitaciones: una en servicio con tres camas (ocupada, libre y fuera de servicio) y una de baja con una cama.
        var uno = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-1", TipoHabitacion.Individual, camas: new[] { "A", "B", "C" });
        var dos = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-2", activa: false, camas: new[] { "A" });
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, paciente.Id, uno.Camas[0].Id, IngresoAyer);
        await PonerFueraDeServicioAsync(actor, uno.Camas[2].Id);

        await using var consulta = db.CrearContexto();
        var tablero = await Servicio(consulta).ObtenerTableroAsync();

        var propias = tablero.Habitaciones.Where(h => h.Codigo.StartsWith(marca)).ToList();
        Assert.Equal(new[] { $"{marca}-1", $"{marca}-2" }, propias.Select(h => h.Codigo).ToArray());

        var habitacionUno = propias[0];
        Assert.Equal("Individual", habitacionUno.TipoTexto);
        Assert.True(habitacionUno.Activa);
        Assert.Equal(new[] { "A", "B", "C" }, habitacionUno.Camas.Select(c => c.Codigo).ToArray());
        Assert.Equal(
            new[] { EstadoDeCama.Ocupada, EstadoDeCama.Libre, EstadoDeCama.FueraDeServicio },
            habitacionUno.Camas.Select(c => c.Estado).ToArray());
        Assert.Equal(hospitalizacion.Id, habitacionUno.Camas[0].Paciente?.HospitalizacionId);
        Assert.Equal(paciente.Id, habitacionUno.Camas[0].Paciente?.PacienteId);
        Assert.Equal(NombreDe(paciente), habitacionUno.Camas[0].Paciente?.Paciente);
        Assert.Equal(IngresoAyer, habitacionUno.Camas[0].Paciente?.FechaIngreso);
        Assert.Null(habitacionUno.Camas[1].Paciente);

        // Las camas de una habitación de baja se ven fuera de servicio.
        var habitacionDos = propias[1];
        Assert.False(habitacionDos.Activa);
        Assert.Equal(EstadoDeCama.FueraDeServicio, Assert.Single(habitacionDos.Camas).Estado);

        // Cifras: 4 camas nuevas = 1 ocupada + 1 libre + 2 fuera de servicio; solo 2 están en servicio.
        var despues = tablero.Ocupacion;
        Assert.Equal(
            (4, 2, 1, 1, 2),
            (despues.Total - antes.Total,
             despues.EnServicio - antes.EnServicio,
             despues.Ocupadas - antes.Ocupadas,
             despues.Libres - antes.Libres,
             despues.FueraDeServicio - antes.FueraDeServicio));

        // El resumen suelto (el que usará el dashboard) da exactamente lo mismo que el del tablero.
        Assert.Equal(despues, await Servicio(consulta).ObtenerOcupacionAsync());
        Assert.Equal(despues.Total, despues.Libres + despues.Ocupadas + despues.FueraDeServicio);
        Assert.Equal(despues.EnServicio, despues.Libres + despues.Ocupadas);
    }

    [Fact]
    public async Task Una_hospitalizacion_con_egreso_ya_no_cuenta_como_ocupada()
    {
        var e = await PrepararAsync();
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer, egreso: IngresoAyer.AddHours(3));

        await using var contexto = db.CrearContexto();
        var cama = (await Servicio(contexto).ObtenerTableroAsync()).Habitaciones.Single(h => h.Id == e.Habitacion.Id).Camas.Single();

        Assert.Equal(EstadoDeCama.Libre, cama.Estado);
        Assert.Null(cama.Paciente);
    }

    // ---------- Preparar el ingreso y el egreso ----------

    [Fact]
    public async Task ObtenerCamaParaIngresar_dice_si_la_cama_sirve_o_por_que_no()
    {
        var e = await PrepararAsync(camas: new[] { "A", "B", "C" });
        var (libre, ocupada, fuera) = (e.Habitacion.Camas[0], e.Habitacion.Camas[1], e.Habitacion.Camas[2]);
        await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, ocupada.Id, IngresoAyer);
        await PonerFueraDeServicioAsync(e.ActorId, fuera.Id);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);
        var camaLibre = await servicio.ObtenerCamaParaIngresarAsync(libre.Id);
        var camaOcupada = await servicio.ObtenerCamaParaIngresarAsync(ocupada.Id);
        var camaFuera = await servicio.ObtenerCamaParaIngresarAsync(fuera.Id);

        Assert.NotNull(camaLibre);
        Assert.True(camaLibre.SePuedeIngresar);
        Assert.Null(camaLibre.MotivoNoDisponible);
        Assert.Equal(libre.Nombre, camaLibre.Nombre);
        Assert.Equal(e.Habitacion.Codigo, camaLibre.HabitacionCodigo);

        Assert.NotNull(camaOcupada);
        Assert.False(camaOcupada.SePuedeIngresar);
        Assert.Contains("ya está ocupada", camaOcupada.MotivoNoDisponible);
        Assert.Contains(ocupada.Nombre, camaOcupada.MotivoNoDisponible);

        Assert.NotNull(camaFuera);
        Assert.False(camaFuera.SePuedeIngresar);
        Assert.Contains("fuera de servicio", camaFuera.MotivoNoDisponible);

        Assert.Null(await servicio.ObtenerCamaParaIngresarAsync(int.MaxValue));
    }

    [Fact]
    public async Task ObtenerAsync_devuelve_los_datos_de_la_hospitalizacion_o_nulo()
    {
        var e = await PrepararAsync();
        var hospitalizacion = await HospitalizacionesDePrueba.HospitalizarAsync(db, e.Paciente.Id, e.Cama.Id, IngresoAyer);

        await using var contexto = db.CrearContexto();
        var detalle = await Servicio(contexto).ObtenerAsync(hospitalizacion.Id);

        Assert.NotNull(detalle);
        Assert.Equal(e.Cama.Nombre, detalle.CamaNombre);
        Assert.Equal(e.Cama.Id, detalle.CamaId);
        Assert.Equal(e.Paciente.Id, detalle.PacienteId);
        Assert.Equal(NombreDe(e.Paciente), detalle.Paciente);
        Assert.Equal(IngresoAyer, detalle.FechaIngreso);
        Assert.True(detalle.Activa);

        Assert.Null(await Servicio(contexto).ObtenerAsync(int.MaxValue));

        await EgresarAsync(e.ActorId, hospitalizacion.Id);
        await using var otro = db.CrearContexto();
        Assert.False((await Servicio(otro).ObtenerAsync(hospitalizacion.Id))!.Activa);
    }
}
