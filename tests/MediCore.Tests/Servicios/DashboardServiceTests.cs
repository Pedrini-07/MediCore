using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Dashboard;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Inventario;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediCore.Tests.Servicios;

/// <summary>
/// OE7 y riesgo R4: las cifras del dashboard (RF-31, RF-32, CU-11) deben coincidir con consultas directas a la base de datos. Aquí se prueba
/// con datos conocidos en la base de datos real: cuántas citas hay de cada estado en un periodo (incluyendo los bordes: primer y último
/// instante del periodo), cuáles cuentan como "vencidas", y que las camas y las existencias críticas sean las mismas que calculan las
/// pantallas de Hospitalización y de Alertas.
///
/// Las pruebas de una clase corren una tras otra sobre la misma base de datos. Por eso cada prueba de citas usa su propio periodo, en un año
/// distinto, y revisa solo lo suyo; las camas y las existencias se comparan como diferencia entre "antes" y "después" o contra una consulta
/// directa a las tablas. Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00.
/// </summary>
public class DashboardServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateOnly Hoy = new(2026, 11, 11);

    private static DashboardService Servicio(AppDbContext contexto, TimeProvider? reloj = null)
    {
        var relojUsado = reloj ?? Reloj;
        var hospitalizaciones = new HospitalizacionService(contexto, new AuditService(contexto, relojUsado), relojUsado);
        var alertas = new AlertaInventarioService(
            contexto, new NotificacionService(contexto, relojUsado), relojUsado, Options.Create(new InventarioOpciones()));
        return new DashboardService(contexto, hospitalizaciones, alertas, relojUsado);
    }

    private async Task<ResumenDelDashboard> ObtenerAsync(PeriodoDeCitas periodo, TimeProvider? reloj = null)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto, reloj).ObtenerAsync(periodo);
    }

    private static PeriodoDeCitas Entre(DateOnly desde, DateOnly hasta) => new(desde, hasta);

    // ---------- Citas ----------

    /// <summary>Quien registra las citas, un paciente y un médico: lo mínimo para poder crear citas.</summary>
    private sealed record Escenario(string ActorId, int PacienteId, int MedicoId);

    private async Task<Escenario> CrearEscenarioAsync()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var paciente = await PacientesDePrueba.CrearAsync(db, "Dashboard " + PacientesDePrueba.MarcaUnica());
        var (_, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db);
        return new Escenario(actor, paciente.Id, medicoId);
    }

    private Task<Cita> CitaAsync(Escenario escenario, DateTime inicio, EstadoCita estado) =>
        CitasDePrueba.CrearAsync(db, escenario.ActorId, escenario.PacienteId, escenario.MedicoId, inicio, estado);

    [Fact]
    public async Task Cuenta_las_citas_del_periodo_por_estado_segun_el_dia_en_que_empiezan()
    {
        var e = await CrearEscenarioAsync();

        // Dentro del periodo del 10 al 12 de marzo de 2031 (los dos días de los extremos cuentan completos):
        await CitaAsync(e, new DateTime(2031, 3, 10, 0, 0, 0), EstadoCita.Atendida);      // primer instante del periodo
        await CitaAsync(e, new DateTime(2031, 3, 10, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2031, 3, 11, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2031, 3, 12, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2031, 3, 11, 10, 0, 0), EstadoCita.Atendida);
        await CitaAsync(e, new DateTime(2031, 3, 12, 23, 45, 0), EstadoCita.Atendida);    // empieza el 12 y termina el 13: cuenta el 12
        await CitaAsync(e, new DateTime(2031, 3, 11, 12, 0, 0), EstadoCita.Cancelada);
        await CitaAsync(e, new DateTime(2031, 3, 12, 23, 59, 59), EstadoCita.Cancelada);  // último instante del periodo

        // Fuera del periodo, un instante antes y un instante después, y de todos los estados: no deben contarse.
        await CitaAsync(e, new DateTime(2031, 3, 9, 23, 59, 59), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2031, 3, 9, 8, 0, 0), EstadoCita.Atendida);
        await CitaAsync(e, new DateTime(2031, 3, 13, 0, 0, 0), EstadoCita.Atendida);
        await CitaAsync(e, new DateTime(2031, 3, 13, 8, 0, 0), EstadoCita.Cancelada);

        var periodo = Entre(new DateOnly(2031, 3, 10), new DateOnly(2031, 3, 12));
        var citas = (await ObtenerAsync(periodo)).Citas;

        Assert.Equal((3, 3, 2), (citas.Programadas, citas.Atendidas, citas.Canceladas));
        Assert.Equal(8, citas.Total);
        Assert.Equal(0, citas.ProgramadasVencidas);
        Assert.Equal(periodo, citas.Periodo);
    }

    [Fact]
    public async Task Cuenta_como_vencidas_solo_las_programadas_cuya_hora_de_inicio_ya_paso()
    {
        // "Ahora" es el 15 de mayo de 2029 a las 10:00.
        var reloj = new RelojFijo(new DateTime(2029, 5, 15, 10, 0, 0));
        var e = await CrearEscenarioAsync();

        await CitaAsync(e, new DateTime(2029, 5, 14, 9, 0, 0), EstadoCita.Programada);   // ayer: vencida
        await CitaAsync(e, new DateTime(2029, 5, 15, 9, 59, 0), EstadoCita.Programada);  // hace un minuto: vencida
        await CitaAsync(e, new DateTime(2029, 5, 15, 10, 0, 0), EstadoCita.Programada);  // justo ahora: todavía no
        await CitaAsync(e, new DateTime(2029, 5, 15, 11, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2029, 5, 31, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2029, 5, 14, 8, 0, 0), EstadoCita.Atendida);     // pasada, pero ya se atendió: no es vencida
        await CitaAsync(e, new DateTime(2029, 5, 10, 8, 0, 0), EstadoCita.Cancelada);    // pasada, pero cancelada: no es vencida
        await CitaAsync(e, new DateTime(2029, 4, 30, 9, 0, 0), EstadoCita.Programada);   // vencida, pero de otro mes

        var citas = (await ObtenerAsync(Entre(new DateOnly(2029, 5, 1), new DateOnly(2029, 5, 31)), reloj)).Citas;

        // Las vencidas SIGUEN dentro de "Programadas": no son un estado nuevo (T-45).
        Assert.Equal((5, 1, 1), (citas.Programadas, citas.Atendidas, citas.Canceladas));
        Assert.Equal(2, citas.ProgramadasVencidas);
        Assert.True(citas.ProgramadasVencidas <= citas.Programadas);
    }

    [Fact]
    public async Task Un_periodo_con_un_solo_limite_o_sin_limites_coincide_con_una_consulta_directa_a_las_tablas()
    {
        var e = await CrearEscenarioAsync();
        await CitaAsync(e, new DateTime(2032, 7, 9, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2032, 7, 10, 9, 0, 0), EstadoCita.Programada);
        await CitaAsync(e, new DateTime(2032, 7, 10, 18, 30, 0), EstadoCita.Atendida);
        await CitaAsync(e, new DateTime(2032, 7, 11, 9, 0, 0), EstadoCita.Cancelada);
        await CitaAsync(e, new DateTime(2032, 7, 12, 9, 0, 0), EstadoCita.Atendida);

        var corte = new DateOnly(2032, 7, 10);
        var desdeElCorte = new DateTime(2032, 7, 10);
        var despuesDelCorte = new DateTime(2032, 7, 11);

        // Todo: sin límites. Desde: sin límite superior. Hasta: sin límite inferior. En cada caso la respuesta debe ser
        // exactamente lo que cuenta una consulta directa (sin pasar por el servicio) con el mismo criterio.
        var casos = new (PeriodoDeCitas Periodo, System.Linq.Expressions.Expression<Func<Cita, bool>> Criterio)[]
        {
            (PeriodoDeCitas.Todo, c => true),
            (new PeriodoDeCitas(corte, null), c => c.Inicio >= desdeElCorte),
            (new PeriodoDeCitas(null, corte), c => c.Inicio < despuesDelCorte),
        };

        var ahora = Reloj.GetLocalNow().DateTime;

        foreach (var (periodo, criterio) in casos)
        {
            var citas = (await ObtenerAsync(periodo)).Citas;

            await using var contexto = db.CrearContexto();
            var consulta = contexto.Citas.Where(criterio);
            Assert.Equal(await consulta.CountAsync(c => c.Estado == EstadoCita.Programada), citas.Programadas);
            Assert.Equal(await consulta.CountAsync(c => c.Estado == EstadoCita.Atendida), citas.Atendidas);
            Assert.Equal(await consulta.CountAsync(c => c.Estado == EstadoCita.Cancelada), citas.Canceladas);
            Assert.Equal(
                await consulta.CountAsync(c => c.Estado == EstadoCita.Programada && c.Inicio < ahora),
                citas.ProgramadasVencidas);
        }

        // Y no solo "igual a la consulta": las citas de las demás pruebas son de años anteriores, así que desde el 10 de julio de 2032 quedan
        // exactamente las 4 de esta prueba (la del día 9 queda fuera): 1 programada, 2 atendidas y 1 cancelada.
        var desde = (await ObtenerAsync(new PeriodoDeCitas(corte, null))).Citas;
        Assert.Equal((1, 2, 1), (desde.Programadas, desde.Atendidas, desde.Canceladas));
    }

    [Fact]
    public async Task Un_periodo_al_reves_se_rechaza_y_el_ultimo_dia_posible_no_desborda()
    {
        await using (var contexto = db.CrearContexto())
        {
            var alReves = Entre(new DateOnly(2030, 5, 10), new DateOnly(2030, 5, 1));
            await Assert.ThrowsAsync<ArgumentException>(() => Servicio(contexto).ObtenerAsync(alReves));
        }

        // "Hasta" = el último día que existe: sumar un día desbordaría, así que se trata como "sin límite superior".
        var e = await CrearEscenarioAsync();
        await CitaAsync(e, new DateTime(2028, 1, 1, 9, 0, 0), EstadoCita.Programada);

        var sinTope = (await ObtenerAsync(new PeriodoDeCitas(new DateOnly(2028, 1, 1), DateOnly.MaxValue))).Citas;
        var abierto = (await ObtenerAsync(new PeriodoDeCitas(new DateOnly(2028, 1, 1), null))).Citas;
        Assert.Equal(abierto, sinTope with { Periodo = abierto.Periodo });
        Assert.True(sinTope.Programadas >= 1);

        // Lo mismo por el lado inferior: "Desde" = el primer día que existe equivale a no tener límite inferior.
        var desdeElPrincipio = (await ObtenerAsync(new PeriodoDeCitas(DateOnly.MinValue, new DateOnly(2028, 1, 1)))).Citas;
        var sinPiso = (await ObtenerAsync(new PeriodoDeCitas(null, new DateOnly(2028, 1, 1)))).Citas;
        Assert.Equal(sinPiso, desdeElPrincipio with { Periodo = sinPiso.Periodo });
    }

    // ---------- Camas ----------

    [Fact]
    public async Task La_ocupacion_de_camas_es_la_del_tablero_y_coincide_con_una_consulta_directa_a_las_tablas()
    {
        var paciente = await PacientesDePrueba.CrearAsync(db, "Dashboard " + PacientesDePrueba.MarcaUnica());
        var marca = HospitalizacionesDePrueba.CodigoUnico();

        var antes = (await ObtenerAsync(PeriodoDeCitas.Todo)).Camas;

        // Cuatro camas nuevas: una ocupada, una libre (con una hospitalización ya terminada, que no cuenta), una fuera de servicio
        // por tener la cama apagada y otra fuera de servicio porque su habitación está de baja.
        var activa = await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-1", camas: new[] { "A", "B" });
        await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-2", camas: new[] { "A" }, camasEnServicio: false);
        await HospitalizacionesDePrueba.CrearHabitacionAsync(db, $"{marca}-3", activa: false, camas: new[] { "A" });
        await HospitalizacionesDePrueba.HospitalizarAsync(db, paciente.Id, activa.Camas[0].Id, new DateTime(2026, 11, 10, 8, 0, 0));
        await HospitalizacionesDePrueba.HospitalizarAsync(
            db, paciente.Id, activa.Camas[1].Id, new DateTime(2026, 11, 1, 8, 0, 0), egreso: new DateTime(2026, 11, 5, 8, 0, 0));

        var despues = (await ObtenerAsync(PeriodoDeCitas.Todo)).Camas;

        Assert.Equal(
            (4, 2, 1, 1, 2),
            (despues.Total - antes.Total,
             despues.EnServicio - antes.EnServicio,
             despues.Ocupadas - antes.Ocupadas,
             despues.Libres - antes.Libres,
             despues.FueraDeServicio - antes.FueraDeServicio));

        // Es exactamente lo que da el servicio de hospitalización (la misma cifra que ve Enfermería en el tablero)...
        await using var contexto = db.CrearContexto();
        var servicioDeHospitalizacion = new HospitalizacionService(contexto, new AuditService(contexto, Reloj), Reloj);
        Assert.Equal(await servicioDeHospitalizacion.ObtenerOcupacionAsync(), despues);

        // ...y es lo que cuenta una consulta directa a las tablas, escrita aparte.
        var total = await contexto.Camas.CountAsync();
        var ocupadas = await contexto.Camas.CountAsync(c => c.Hospitalizaciones.Any(h => h.FechaEgreso == null));
        var fuera = await contexto.Camas.CountAsync(
            c => !(c.Activa && c.Habitacion.Activa) && !c.Hospitalizaciones.Any(h => h.FechaEgreso == null));
        Assert.Equal(new OcupacionDeCamas(total, total - fuera, ocupadas, total - fuera - ocupadas, fuera), despues);
    }

    // ---------- Existencias críticas ----------

    [Fact]
    public async Task Las_existencias_criticas_son_los_medicamentos_activos_en_el_minimo_o_sin_existencias()
    {
        var actor = await CitasDePrueba.CrearActorAsync(db);
        var vigente = Hoy.AddDays(365);
        var vencida = Hoy.AddDays(-5);

        var antes = (await ObtenerAsync(PeriodoDeCitas.Todo)).Existencias;

        // A: stock de sobra. B: justo en el mínimo. C: nada. D: inactivo y sin nada. E: lote vencido (no cuenta) y 5 vigentes con mínimo 20.
        var a = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(db, a.Id, actor, vigente, 25);
        var b = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        await InventarioDePrueba.CrearLoteAsync(db, b.Id, actor, vigente, 10);
        var c = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        var d = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10, activo: false);
        var e = await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 20);
        await InventarioDePrueba.CrearLoteAsync(db, e.Id, actor, vencida, 50);
        await InventarioDePrueba.CrearLoteAsync(db, e.Id, actor, vigente, 5);

        var existencias = (await ObtenerAsync(PeriodoDeCitas.Todo)).Existencias;
        var propias = existencias.Medicamentos.Where(m => new[] { a.Id, b.Id, c.Id, d.Id, e.Id }.Contains(m.MedicamentoId)).ToList();

        // Entran B, C y E; no entran A (de sobra) ni D (dado de baja).
        Assert.Equal(
            new[] { c.Id, b.Id, e.Id }.OrderBy(i => i).ToArray(),
            propias.Select(m => m.MedicamentoId).OrderBy(i => i).ToArray());

        var criticoB = propias.Single(m => m.MedicamentoId == b.Id);
        Assert.Equal((10, 10, NivelDeStock.Bajo), (criticoB.Disponible, criticoB.StockMinimo, criticoB.Nivel));

        var criticoC = propias.Single(m => m.MedicamentoId == c.Id);
        Assert.Equal((0, NivelDeStock.SinExistencias), (criticoC.Disponible, criticoC.Nivel));

        var criticoE = propias.Single(m => m.MedicamentoId == e.Id);
        Assert.Equal((5, 50, NivelDeStock.Bajo), (criticoE.Disponible, criticoE.Vencidas, criticoE.Nivel));

        // Lo más grave va primero: el que no tiene nada sale antes que los que solo están bajos.
        var orden = existencias.Medicamentos.Select(m => m.MedicamentoId).ToList();
        Assert.True(orden.IndexOf(c.Id) < orden.IndexOf(b.Id));
        Assert.True(orden.IndexOf(c.Id) < orden.IndexOf(e.Id));

        // Los totales suman bien y subieron justo lo esperado: 1 sin existencias (C) y 2 bajos (B y E).
        Assert.Equal(existencias.Total, existencias.SinExistencias + existencias.StockBajo);
        Assert.Equal((3, 1, 2), (existencias.Total - antes.Total, existencias.SinExistencias - antes.SinExistencias, existencias.StockBajo - antes.StockBajo));

        // Y son los mismos que muestra la pantalla de Alertas: una sola definición de "existencia crítica".
        await using var contexto = db.CrearContexto();
        var delDashboard = await Servicio(contexto).ObtenerAsync(PeriodoDeCitas.Todo);
        var deLaPantallaDeAlertas = (await new AlertaInventarioService(
                contexto, new NotificacionService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()))
            .ObtenerAsync()).Stock;
        Assert.Equal(
            deLaPantallaDeAlertas.Select(m => (m.MedicamentoId, m.Disponible, m.Nivel)).ToArray(),
            delDashboard.Existencias.Medicamentos.Select(m => (m.MedicamentoId, m.Disponible, m.Nivel)).ToArray());
    }

    // ---------- Lo demás ----------

    [Fact]
    public async Task El_resumen_trae_el_dia_de_hoy_y_solo_lee_sin_crear_avisos_ni_citas()
    {
        int citasAntes, avisosAntes;
        await using (var contexto = db.CrearContexto())
        {
            citasAntes = await contexto.Citas.CountAsync();
            avisosAntes = await contexto.Notificaciones.CountAsync();
        }

        // Aunque haya existencias críticas, consultar el dashboard no manda avisos a nadie (eso lo hace el proceso de alertas).
        await InventarioDePrueba.CrearMedicamentoAsync(db, stockMinimo: 10);
        var resumen = await ObtenerAsync(PeriodoDeCitas.Todo);

        Assert.Equal(Hoy, resumen.Hoy);
        Assert.True(resumen.Existencias.Total > 0);

        await using var despues = db.CrearContexto();
        Assert.Equal(citasAntes, await despues.Citas.CountAsync());
        Assert.Equal(avisosAntes, await despues.Notificaciones.CountAsync());
    }
}

/// <summary>
/// Esta clase tiene UNA sola prueba a propósito: necesita una base de datos sin citas, camas ni medicamentos, y las pruebas de una clase
/// comparten la base de datos. Un hospital recién instalado debe mostrar ceros, no fallar ni dividir entre cero.
/// </summary>
public class DashboardSinDatosTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));

    [Fact]
    public async Task Sin_datos_todo_es_cero()
    {
        await using var contexto = db.CrearContexto();
        var hospitalizaciones = new HospitalizacionService(contexto, new AuditService(contexto, Reloj), Reloj);
        var alertas = new AlertaInventarioService(
            contexto, new NotificacionService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()));
        var servicio = new DashboardService(contexto, hospitalizaciones, alertas, Reloj);

        var resumen = await servicio.ObtenerAsync(PeriodoDeCitas.Todo);

        Assert.Equal(new IndicadoresDeCitas(PeriodoDeCitas.Todo, 0, 0, 0, 0), resumen.Citas);
        Assert.Equal(0, resumen.Citas.Total);
        Assert.Equal(new OcupacionDeCamas(0, 0, 0, 0, 0), resumen.Camas);
        Assert.Equal(0m, resumen.Camas.Porcentaje);
        Assert.Empty(resumen.Existencias.Medicamentos);
        Assert.Equal((0, 0, 0), (resumen.Existencias.Total, resumen.Existencias.SinExistencias, resumen.Existencias.StockBajo));
    }
}
