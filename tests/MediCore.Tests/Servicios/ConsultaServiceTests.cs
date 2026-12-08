using System.Globalization;
using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Consultas;
using MediCore.Web.Services.Notificaciones;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// RF-14, RF-15, RF-16, CU-06 y RN-02: registrar la consulta de una cita con sus diagnósticos y consultarla. Se prueba el servicio con la
/// base de datos real: que todo se guarde junto (consulta, diagnósticos, cita Atendida y auditoría), que se respeten las reglas de
/// cuándo se puede registrar, que una cita tenga UNA sola consulta (también contra la base de datos y con dos intentos simultáneos),
/// y que cada médico solo vea lo suyo.
///
/// Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00. El lunes 9 ya pasó; el jueves 12 todavía no llega.
/// </summary>
public class ConsultaServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime LunesPasado = new(2026, 11, 9);
    private static readonly DateTime Hoy = new(2026, 11, 11);
    private static readonly DateTime Manana = new(2026, 11, 12);

    private const string Notas = "Paciente con dolor de cabeza desde hace dos días.";
    private const string DxPrueba = "Cefalea tensional";

    private static DateTime PasadoA(int hora, int minuto = 0) => LunesPasado.AddHours(hora).AddMinutes(minuto);

    private static DateTime HoyA(int hora, int minuto = 0) => Hoy.AddHours(hora).AddMinutes(minuto);

    private static DateTime MananaA(int hora, int minuto = 0) => Manana.AddHours(hora).AddMinutes(minuto);

    private static ConsultaService Servicio(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), Reloj);

    private static CitaService ServicioDeCitas(AppDbContext contexto) =>
        new(contexto, new AuditService(contexto, Reloj), new NotificacionService(contexto, Reloj), Reloj);

    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    private sealed record Escenario(string ActorId, int PacienteId, string MarcaPaciente, string MedicoUsuarioId, int MedicoId);

    /// <summary>Quien programa, una paciente nacida el 17/05/1990 y un médico (con usuario), activo salvo que se indique.</summary>
    private async Task<Escenario> PrepararAsync(bool medicoActivo = true)
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(db, marca, nacimiento: new DateOnly(1990, 5, 17));
        var (usuarioId, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db, "Dr. Consultas", medicoActivo);
        return new Escenario(actorId, paciente.Id, marca, usuarioId, medicoId);
    }

    /// <summary>Inserta una cita tal cual (sin pasar por las reglas de programación) y devuelve su id.</summary>
    private async Task<int> CitaAsync(Escenario e, DateTime inicio, EstadoCita estado = EstadoCita.Programada) =>
        (await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, e.MedicoId, inicio, estado)).Id;

    private async Task<Resultado> RegistrarAsync(string usuarioId, int citaId, string? notas, params string?[] diagnosticos)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).RegistrarAsync(new NuevaConsulta(citaId, notas, diagnosticos), usuarioId);
    }

    private async Task<Cita> CitaPorIdAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Citas.AsNoTracking().SingleAsync(c => c.Id == citaId);
    }

    private async Task<List<Consulta>> ConsultasDeAsync(int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Consultas.AsNoTracking().Include(c => c.Diagnosticos).Where(c => c.CitaId == citaId).ToListAsync();
    }

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string usuarioId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria
            .AsNoTracking()
            .Where(a => a.UsuarioId == usuarioId && a.Accion == AccionesAuditoria.ConsultaRegistrada)
            .ToListAsync();
    }

    /// <summary>Comprueba que un intento rechazado no dejó rastro: ni consulta, ni cambio en la cita, ni auditoría.</summary>
    private async Task AfirmarQueNoSeRegistroNadaAsync(Escenario e, int citaId, EstadoCita estadoDeLaCita = EstadoCita.Programada)
    {
        Assert.Empty(await ConsultasDeAsync(citaId));
        Assert.Equal(estadoDeLaCita, (await CitaPorIdAsync(citaId)).Estado);
        Assert.Empty(await AuditoriasAsync(e.MedicoUsuarioId));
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

    // ---------- Registrar: lo que se guarda ----------

    [Fact]
    public async Task Registrar_guarda_la_consulta_con_sus_diagnosticos_y_deja_la_cita_atendida()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(
            e.MedicoUsuarioId, citaId, "  Dolor de cabeza\nSin fiebre  ", "  Migraña   sin aura ", "", null, "Deshidratación");

        Assert.True(resultado.Exito, resultado.Error);

        var consulta = Assert.Single(await ConsultasDeAsync(citaId));
        Assert.Equal("Dolor de cabeza\nSin fiebre", consulta.Notas);
        Assert.Equal(new DateTime(2026, 11, 11, 10, 0, 0), consulta.FechaRegistro);

        // Se quitan espacios sobrantes, se ignoran las cajas vacías y se conserva el orden en que se escribieron.
        var diagnosticos = consulta.Diagnosticos.OrderBy(d => d.Id).Select(d => d.Descripcion).ToArray();
        Assert.Equal(new[] { "Migraña sin aura", "Deshidratación" }, diagnosticos);

        Assert.Equal(EstadoCita.Atendida, (await CitaPorIdAsync(citaId)).Estado);
    }

    [Fact]
    public async Task Las_notas_conservan_los_saltos_de_linea_y_los_unifican()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, "Línea 1\r\nLínea 2\rLínea 3", DxPrueba);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal("Línea 1\nLínea 2\nLínea 3", Assert.Single(await ConsultasDeAsync(citaId)).Notas);
    }

    [Fact]
    public async Task Registrar_audita_quien_a_quien_y_cuando_pero_no_copia_el_contenido_clinico()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        await RegistrarAsync(e.MedicoUsuarioId, citaId, "Notas-clinicas-confidenciales", "Dx-confidencial-uno", "Dx-confidencial-dos");

        var consulta = Assert.Single(await ConsultasDeAsync(citaId));
        var registro = Assert.Single(await AuditoriasAsync(e.MedicoUsuarioId));
        Assert.Equal("Consulta", registro.Entidad);
        Assert.Equal(consulta.Id.ToString(CultureInfo.InvariantCulture), registro.EntidadId);
        Assert.Contains("Ana " + e.MarcaPaciente, registro.Detalle);
        Assert.Contains("Dr. Consultas", registro.Detalle);
        Assert.Contains("09/11/2026 09:00", registro.Detalle);
        Assert.Contains("2 diagnósticos", registro.Detalle);

        // RNF-03: la auditoría no guarda lo que el médico escribió.
        Assert.DoesNotContain("confidenciales", registro.Detalle);
        Assert.DoesNotContain("confidencial-uno", registro.Detalle);
        Assert.DoesNotContain("confidencial-dos", registro.Detalle);
    }

    [Fact]
    public async Task La_auditoria_dice_un_diagnostico_en_singular()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.Contains("1 diagnóstico", Assert.Single(await AuditoriasAsync(e.MedicoUsuarioId)).Detalle);
    }

    // ---------- Registrar: desde qué día se puede ----------

    [Fact]
    public async Task Se_puede_registrar_el_mismo_dia_aunque_la_hora_de_la_cita_ya_paso()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, HoyA(8)); // ahora son las 10:00

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(EstadoCita.Atendida, (await CitaPorIdAsync(citaId)).Estado);
    }

    [Fact]
    public async Task Se_puede_registrar_el_mismo_dia_aunque_la_hora_de_la_cita_todavia_no_llega()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, HoyA(15)); // ahora son las 10:00: el día de la cita ya llegó

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.True(resultado.Exito, resultado.Error);
    }

    [Fact]
    public async Task No_se_puede_registrar_antes_del_dia_de_la_cita()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, MananaA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Contains("a partir del día de la cita", resultado.Error);
        Assert.Contains("12/11/2026", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    [Theory]
    [InlineData("2026-11-10T23:59:00", true)]  // ayer: ya pasó
    [InlineData("2026-11-11T00:00:00", true)]  // el primer minuto de hoy
    [InlineData("2026-11-11T23:30:00", true)]  // el último hueco de hoy, aunque falten muchas horas
    [InlineData("2026-11-12T00:00:00", false)] // el primer minuto de mañana
    [InlineData("2026-11-12T08:00:00", false)]
    public async Task El_limite_es_el_dia_de_la_cita_no_su_hora(string inicioTexto, bool seDebePoder)
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, DateTime.Parse(inicioTexto, CultureInfo.InvariantCulture));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.Equal(seDebePoder, resultado.Exito);
    }

    // ---------- RN-02: una cita, una consulta ----------

    [Fact]
    public async Task Una_cita_no_puede_tener_dos_consultas()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var primera = await RegistrarAsync(e.MedicoUsuarioId, citaId, "Primera consulta", "Dx uno");
        var segunda = await RegistrarAsync(e.MedicoUsuarioId, citaId, "Segunda consulta", "Dx dos");

        Assert.True(primera.Exito, primera.Error);
        Assert.False(segunda.Exito);
        Assert.Contains("ya tiene su consulta", segunda.Error);

        // Queda la primera, intacta, y una sola auditoría.
        var consulta = Assert.Single(await ConsultasDeAsync(citaId));
        Assert.Equal("Primera consulta", consulta.Notas);
        Assert.Single(await AuditoriasAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_dos_consultas_de_la_misma_cita()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));
        await InsertarConsultaAsync(citaId);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => InsertarConsultaAsync(citaId));

        var sql = ErrorDeSql(error);
        Assert.NotNull(sql);
        Assert.Contains("UX_Consultas_CitaId", sql.Message);
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_notas_y_diagnosticos_vacios()
    {
        var e = await PrepararAsync();
        var citaSinNotas = await CitaAsync(e, PasadoA(9));
        var citaSinDiagnostico = await CitaAsync(e, PasadoA(10));

        var sinNotas = await Assert.ThrowsAsync<DbUpdateException>(() => InsertarConsultaAsync(citaSinNotas, notas: "   "));
        Assert.Contains("CK_Consultas_Notas_NoVacias", ErrorDeSql(sinNotas)?.Message);

        var sinTexto = await Assert.ThrowsAsync<DbUpdateException>(() => InsertarConsultaAsync(citaSinDiagnostico, diagnostico: "  "));
        Assert.Contains("CK_Diagnosticos_Descripcion_NoVacia", ErrorDeSql(sinTexto)?.Message);
    }

    private async Task InsertarConsultaAsync(int citaId, string notas = "Notas", string diagnostico = "Dx")
    {
        await using var contexto = db.CrearContexto();
        contexto.Consultas.Add(new Consulta
        {
            CitaId = citaId,
            Notas = notas,
            FechaRegistro = Reloj.GetLocalNow().DateTime,
            Diagnosticos = [new Diagnostico { Descripcion = diagnostico }],
        });
        await contexto.SaveChangesAsync();
    }

    // ---------- Registrar: quién y qué cita ----------

    [Fact]
    public async Task Una_cita_de_otro_medico_se_trata_como_si_no_existiera()
    {
        var e = await PrepararAsync();
        var (otroUsuarioId, _) = await MedicosDePrueba.CrearDirectoAsync(db, "Dra. Ajena");
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(otroUsuarioId, citaId, Notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Equal("La cita no existe.", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
        Assert.Empty(await AuditoriasAsync(otroUsuarioId));
    }

    [Fact]
    public async Task Una_cita_que_no_existe_da_el_mismo_mensaje_que_una_ajena()
    {
        var e = await PrepararAsync();

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId: int.MaxValue, Notas, DxPrueba);

        Assert.Equal("La cita no existe.", resultado.Error);
    }

    [Fact]
    public async Task Un_usuario_que_no_es_medico_no_puede_registrar_consultas()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        // El actor (Recepción) tiene usuario pero no perfil de médico: no es dueño de ninguna cita.
        var resultado = await RegistrarAsync(e.ActorId, citaId, Notas, DxPrueba);

        Assert.Equal("La cita no existe.", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    [Fact]
    public async Task Una_cita_cancelada_no_admite_consulta()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9), EstadoCita.Cancelada);

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Contains("cancelada", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId, EstadoCita.Cancelada);
    }

    [Fact]
    public async Task Una_cita_ya_atendida_sin_consulta_registrada_tampoco_admite_otra()
    {
        // Situación irregular (por ejemplo, datos viejos): la cita figura como atendida. Se rechaza igual: ya "tiene su consulta".
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9), EstadoCita.Atendida);

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Contains("ya tiene su consulta", resultado.Error);
        Assert.Empty(await ConsultasDeAsync(citaId));
    }

    [Fact]
    public async Task Un_medico_dado_de_baja_no_puede_registrar_consultas()
    {
        var e = await PrepararAsync(medicoActivo: false);
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    // ---------- Registrar: validaciones del formulario ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t  \r\n")]
    public async Task Las_notas_son_obligatorias(string? notas)
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, notas, DxPrueba);

        Assert.False(resultado.Exito);
        Assert.Contains("notas", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    [Fact]
    public async Task Las_notas_no_pueden_pasar_de_2000_caracteres_pero_2000_si_caben()
    {
        var e = await PrepararAsync();
        var citaLarga = await CitaAsync(e, PasadoA(9));
        var citaJusta = await CitaAsync(e, PasadoA(10));

        var demasiado = await RegistrarAsync(e.MedicoUsuarioId, citaLarga, new string('n', 2001), DxPrueba);
        var justo = await RegistrarAsync(e.MedicoUsuarioId, citaJusta, new string('n', 2000), DxPrueba);

        Assert.False(demasiado.Exito);
        Assert.Contains("2000", demasiado.Error);
        Assert.Empty(await ConsultasDeAsync(citaLarga));

        Assert.True(justo.Exito, justo.Error);
        Assert.Equal(2000, Assert.Single(await ConsultasDeAsync(citaJusta)).Notas.Length);
    }

    [Fact]
    public async Task Un_salto_de_linea_cuenta_como_un_solo_caracter_en_el_limite_de_las_notas()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        // El navegador envía el salto de línea como dos caracteres (\r\n) aunque en pantalla cuenta como uno: 999 + 1 + 1000 = 2000.
        var notas = new string('a', 999) + "\r\n" + new string('b', 1000);

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, notas, DxPrueba);

        Assert.True(resultado.Exito, resultado.Error);
    }

    public static TheoryData<string[]> ListasSinDiagnosticos => new()
    {
        Array.Empty<string>(),
        new[] { "", "   ", "\t" },
    };

    [Theory]
    [MemberData(nameof(ListasSinDiagnosticos))]
    public async Task Se_necesita_al_menos_un_diagnostico(string[] diagnosticos)
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, diagnosticos);

        Assert.False(resultado.Exito);
        Assert.Contains("al menos un diagnóstico", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    [Fact]
    public async Task Una_consulta_admite_hasta_diez_diagnosticos_y_once_se_rechazan()
    {
        var e = await PrepararAsync();
        var citaDiez = await CitaAsync(e, PasadoA(9));
        var citaOnce = await CitaAsync(e, PasadoA(10));

        var diez = await RegistrarAsync(e.MedicoUsuarioId, citaDiez, Notas, Enumerable.Range(1, 10).Select(i => $"Diagnóstico {i}").ToArray());
        var once = await RegistrarAsync(e.MedicoUsuarioId, citaOnce, Notas, Enumerable.Range(1, 11).Select(i => $"Diagnóstico {i}").ToArray());

        Assert.True(diez.Exito, diez.Error);
        Assert.Equal(10, Assert.Single(await ConsultasDeAsync(citaDiez)).Diagnosticos.Count);

        Assert.False(once.Exito);
        Assert.Contains("máximo 10", once.Error);
        Assert.Empty(await ConsultasDeAsync(citaOnce));
    }

    [Fact]
    public async Task Cada_diagnostico_admite_hasta_200_caracteres()
    {
        var e = await PrepararAsync();
        var citaLarga = await CitaAsync(e, PasadoA(9));
        var citaJusta = await CitaAsync(e, PasadoA(10));

        var demasiado = await RegistrarAsync(e.MedicoUsuarioId, citaLarga, Notas, new string('d', 201));
        var justo = await RegistrarAsync(e.MedicoUsuarioId, citaJusta, Notas, new string('d', 200));

        Assert.False(demasiado.Exito);
        Assert.Contains("200", demasiado.Error);
        Assert.Empty(await ConsultasDeAsync(citaLarga));
        Assert.True(justo.Exito, justo.Error);
    }

    [Fact]
    public async Task No_se_aceptan_diagnosticos_repetidos_aunque_cambien_mayusculas_o_espacios()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, "Gripe común", "  GRIPE   COMÚN ");

        Assert.False(resultado.Exito);
        Assert.Contains("repetido", resultado.Error);
        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    // ---------- Todo o nada (RNF-05) ----------

    [Fact]
    public async Task Si_la_auditoria_falla_no_queda_ni_la_consulta_ni_la_cita_atendida()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new ConsultaService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                servicio.RegistrarAsync(new NuevaConsulta(citaId, Notas, new[] { DxPrueba }), e.MedicoUsuarioId));
        }

        await AfirmarQueNoSeRegistroNadaAsync(e, citaId);
    }

    // ---------- Dos intentos a la vez (RN-02, RNF-05) ----------

    [Fact]
    public async Task Si_varios_intentos_registran_la_misma_cita_a_la_vez_solo_uno_lo_logra()
    {
        const int Intentos = 5;
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9));

        // Todos esperan en la misma "línea de salida" y arrancan juntos, cada uno con su propia conexión (como pestañas distintas).
        var salida = new TaskCompletionSource();
        var intentos = Enumerable.Range(0, Intentos).Select(i => Task.Run(async () =>
        {
            await salida.Task;
            return await RegistrarAsync(e.MedicoUsuarioId, citaId, $"Notas del intento {i}", $"Dx {i}");
        })).ToList();
        salida.SetResult();
        var resultados = await Task.WhenAll(intentos);

        Assert.Single(resultados, r => r.Exito);
        Assert.All(resultados.Where(r => !r.Exito), r => Assert.False(string.IsNullOrWhiteSpace(r.Error)));

        // Quedó exactamente una consulta, con sus diagnósticos, la cita atendida y una sola auditoría.
        var consulta = Assert.Single(await ConsultasDeAsync(citaId));
        Assert.Single(consulta.Diagnosticos);
        Assert.Equal(EstadoCita.Atendida, (await CitaPorIdAsync(citaId)).Estado);
        Assert.Single(await AuditoriasAsync(e.MedicoUsuarioId));
    }

    [Fact]
    public async Task Si_recepcion_cancela_y_el_medico_registra_a_la_vez_solo_una_de_las_dos_gana()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, HoyA(15)); // hoy más tarde: todavía se puede cancelar y ya se puede atender

        string version;
        await using (var contexto = db.CrearContexto())
        {
            version = (await ServicioDeCitas(contexto).ObtenerAsync(citaId))!.Version;
        }

        var salida = new TaskCompletionSource();
        var registrar = Task.Run(async () =>
        {
            await salida.Task;
            return await RegistrarAsync(e.MedicoUsuarioId, citaId, Notas, DxPrueba);
        });
        var cancelar = Task.Run(async () =>
        {
            await salida.Task;
            await using var contexto = db.CrearContexto();
            return await ServicioDeCitas(contexto).CancelarAsync(citaId, version, e.ActorId);
        });
        salida.SetResult();
        var resultados = await Task.WhenAll(registrar, cancelar);

        Assert.Single(resultados, r => r.Exito);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(resultados, r => !r.Exito).Error));

        // La cita quedó en UNO de los dos estados posibles, nunca mezclado: atendida con su consulta, o cancelada sin ella.
        var cita = await CitaPorIdAsync(citaId);
        var consultas = await ConsultasDeAsync(citaId);
        if (cita.Estado == EstadoCita.Atendida)
        {
            Assert.Single(consultas);
            Assert.Single(await AuditoriasAsync(e.MedicoUsuarioId));
        }
        else
        {
            Assert.Equal(EstadoCita.Cancelada, cita.Estado);
            Assert.Empty(consultas);
            Assert.Empty(await AuditoriasAsync(e.MedicoUsuarioId));
        }
    }

    // ---------- Preparar el formulario ----------

    private async Task<CitaParaConsulta?> ObtenerParaRegistrarAsync(string usuarioId, int citaId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ObtenerParaRegistrarAsync(citaId, usuarioId);
    }

    [Fact]
    public async Task ObtenerParaRegistrar_trae_los_datos_de_la_cita_y_la_edad_del_paciente_ese_dia()
    {
        var e = await PrepararAsync();
        var citaId = await CitaAsync(e, PasadoA(9)); // el paciente nació el 17/05/1990: el 09/11/2026 tiene 36 años

        var cita = await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, citaId);

        Assert.NotNull(cita);
        Assert.Equal(citaId, cita.CitaId);
        Assert.Equal(e.PacienteId, cita.PacienteId);
        Assert.Equal("Ana " + e.MarcaPaciente, cita.Paciente);
        Assert.Equal(36, cita.Edad);
        Assert.Equal(PasadoA(9), cita.Inicio);
        Assert.Equal(EstadoCita.Programada, cita.Estado);
        Assert.True(cita.SePuedeRegistrar);
        Assert.Null(cita.MotivoNoRegistrable);
    }

    [Fact]
    public async Task ObtenerParaRegistrar_no_muestra_la_cita_de_otro_medico()
    {
        var e = await PrepararAsync();
        var (otroUsuarioId, _) = await MedicosDePrueba.CrearDirectoAsync(db, "Dra. Ajena");
        var citaId = await CitaAsync(e, PasadoA(9));

        Assert.Null(await ObtenerParaRegistrarAsync(otroUsuarioId, citaId));
        Assert.Null(await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, int.MaxValue));
    }

    [Fact]
    public async Task ObtenerParaRegistrar_explica_por_que_todavia_no_se_puede()
    {
        var e = await PrepararAsync();
        var futura = await CitaAsync(e, MananaA(9));
        var cancelada = await CitaAsync(e, PasadoA(9), EstadoCita.Cancelada);
        var atendida = await CitaAsync(e, PasadoA(10), EstadoCita.Atendida);

        var deFutura = await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, futura);
        var deCancelada = await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, cancelada);
        var deAtendida = await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, atendida);

        Assert.False(deFutura!.SePuedeRegistrar);
        Assert.Contains("12/11/2026", deFutura.MotivoNoRegistrable);
        Assert.Contains("cancelada", deCancelada!.MotivoNoRegistrable);
        Assert.Contains("ya tiene su consulta", deAtendida!.MotivoNoRegistrable);
    }

    [Fact]
    public async Task ObtenerParaRegistrar_avisa_si_el_medico_esta_dado_de_baja()
    {
        var e = await PrepararAsync(medicoActivo: false);
        var citaId = await CitaAsync(e, PasadoA(9));

        var cita = await ObtenerParaRegistrarAsync(e.MedicoUsuarioId, citaId);

        Assert.False(cita!.SePuedeRegistrar);
        Assert.Contains("dado de baja", cita.MotivoNoRegistrable);
    }

    // ---------- Ver una consulta (RF-16) ----------

    private async Task<DetalleDeConsulta?> ObtenerAsync(string usuarioId, int consultaId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ObtenerAsync(consultaId, usuarioId);
    }

    private async Task<int> RegistrarYObtenerIdAsync(Escenario e, DateTime inicio, string notas, params string[] diagnosticos)
    {
        var citaId = await CitaAsync(e, inicio);
        var resultado = await RegistrarAsync(e.MedicoUsuarioId, citaId, notas, diagnosticos);
        Assert.True(resultado.Exito, resultado.Error);
        return Assert.Single(await ConsultasDeAsync(citaId)).Id;
    }

    [Fact]
    public async Task Ver_trae_las_notas_los_diagnosticos_en_orden_y_los_datos_de_la_cita()
    {
        var e = await PrepararAsync();
        var consultaId = await RegistrarYObtenerIdAsync(e, PasadoA(9), "Notas de la consulta", "Segundo en alfabeto", "Alfa primero");

        var detalle = await ObtenerAsync(e.MedicoUsuarioId, consultaId);

        Assert.NotNull(detalle);
        Assert.Equal(consultaId, detalle.Id);
        Assert.Equal("Ana " + e.MarcaPaciente, detalle.Paciente);
        Assert.Equal(e.PacienteId, detalle.PacienteId);
        Assert.Equal("Dr. Consultas", detalle.Medico);
        Assert.Equal(36, detalle.Edad);
        Assert.Equal(PasadoA(9), detalle.FechaCita);
        Assert.Equal(new DateTime(2026, 11, 11, 10, 0, 0), detalle.FechaRegistro);
        Assert.Equal("Notas de la consulta", detalle.Notas);

        // En el orden en que se escribieron, no en orden alfabético.
        Assert.Equal(new[] { "Segundo en alfabeto", "Alfa primero" }, detalle.Diagnosticos.Select(d => d.Descripcion).ToArray());

        // Recién registrada no tiene nada retirado, y un médico con perfil activo puede modificar sus diagnósticos (T-51).
        Assert.Empty(detalle.Retirados);
        Assert.True(detalle.SePuedeModificar);
    }

    [Fact]
    public async Task Un_medico_no_puede_ver_la_consulta_de_otro()
    {
        var e = await PrepararAsync();
        var (otroUsuarioId, _) = await MedicosDePrueba.CrearDirectoAsync(db, "Dra. Ajena");
        var consultaId = await RegistrarYObtenerIdAsync(e, PasadoA(9), Notas, DxPrueba);

        Assert.NotNull(await ObtenerAsync(e.MedicoUsuarioId, consultaId));
        Assert.Null(await ObtenerAsync(otroUsuarioId, consultaId));
        Assert.Null(await ObtenerAsync(e.ActorId, consultaId)); // ni siquiera un usuario sin perfil de médico
        Assert.Null(await ObtenerAsync(e.MedicoUsuarioId, int.MaxValue));
    }

    // ---------- Mis consultas ----------

    private async Task<Paginado<ResumenDeConsulta>> ListarAsync(string usuarioId, string? busqueda = null, int pagina = 1)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).ListarAsync(usuarioId, busqueda, pagina);
    }

    [Fact]
    public async Task Listar_trae_solo_las_consultas_del_medico_de_la_cita_mas_reciente_a_la_mas_antigua()
    {
        var e = await PrepararAsync();
        var (otroUsuarioId, otroMedicoId) = await MedicosDePrueba.CrearDirectoAsync(db, "Dra. Ajena");

        // Se registran fuera de orden a propósito.
        await RegistrarYObtenerIdAsync(e, PasadoA(9), "Notas lunes 9", "Dx lunes 9");
        await RegistrarYObtenerIdAsync(e, PasadoA(11), "Notas lunes 11", "Dx lunes 11", "Otro Dx");
        await RegistrarYObtenerIdAsync(e, LunesPasado.AddDays(-1).AddHours(10), "Notas domingo", "Dx domingo");

        // Una consulta de otro médico: no debe aparecer.
        var citaAjena = await CitasDePrueba.CrearAsync(db, e.ActorId, e.PacienteId, otroMedicoId, PasadoA(9));
        await RegistrarAsync(otroUsuarioId, citaAjena.Id, "Notas ajenas", "Dx ajeno");

        var lista = await ListarAsync(e.MedicoUsuarioId);

        Assert.Equal(3, lista.Total);
        Assert.Equal(
            new[] { PasadoA(11), PasadoA(9), LunesPasado.AddDays(-1).AddHours(10) },
            lista.Elementos.Select(c => c.FechaCita).ToArray());
        Assert.All(lista.Elementos, c => Assert.Equal("Ana " + e.MarcaPaciente, c.Paciente));

        // Cada fila trae SUS diagnósticos.
        Assert.Equal(new[] { "Dx lunes 11", "Otro Dx" }, lista.Elementos[0].Diagnosticos.ToArray());
        Assert.Equal(new[] { "Dx lunes 9" }, lista.Elementos[1].Diagnosticos.ToArray());

        var deLaOtra = await ListarAsync(otroUsuarioId);
        Assert.Equal(1, deLaOtra.Total);
    }

    [Fact]
    public async Task Listar_pagina_de_diez_en_diez()
    {
        var e = await PrepararAsync();
        for (var i = 0; i < 12; i++)
        {
            await RegistrarYObtenerIdAsync(e, PasadoA(9).AddDays(-i), $"Notas {i}", $"Dx {i}");
        }

        var primera = await ListarAsync(e.MedicoUsuarioId);
        var segunda = await ListarAsync(e.MedicoUsuarioId, pagina: 2);

        Assert.Equal(12, primera.Total);
        Assert.Equal(2, primera.TotalPaginas);
        Assert.Equal(10, primera.Elementos.Count);
        Assert.Equal(2, segunda.Elementos.Count);

        // Ninguna consulta se repite entre páginas.
        var todas = primera.Elementos.Concat(segunda.Elementos).Select(c => c.Id).ToList();
        Assert.Equal(12, todas.Distinct().Count());
    }

    [Fact]
    public async Task Listar_busca_por_nombre_del_paciente()
    {
        var e = await PrepararAsync();
        var otraMarca = PacientesDePrueba.MarcaUnica();
        var otroPaciente = await PacientesDePrueba.CrearAsync(db, otraMarca, nombre: "Luis");

        await RegistrarYObtenerIdAsync(e, PasadoA(9), Notas, "Dx de Ana");
        var citaDeLuis = await CitasDePrueba.CrearAsync(db, e.ActorId, otroPaciente.Id, e.MedicoId, PasadoA(10));
        await RegistrarAsync(e.MedicoUsuarioId, citaDeLuis.Id, Notas, "Dx de Luis");

        var deAna = await ListarAsync(e.MedicoUsuarioId, busqueda: "  Ana   " + e.MarcaPaciente + " ");
        var deLuis = await ListarAsync(e.MedicoUsuarioId, busqueda: otraMarca);
        var ninguna = await ListarAsync(e.MedicoUsuarioId, busqueda: PacientesDePrueba.MarcaUnica());
        var sinFiltro = await ListarAsync(e.MedicoUsuarioId, busqueda: "   ");

        Assert.Equal(new[] { "Dx de Ana" }, Assert.Single(deAna.Elementos).Diagnosticos.ToArray());
        Assert.Equal(new[] { "Dx de Luis" }, Assert.Single(deLuis.Elementos).Diagnosticos.ToArray());
        Assert.Empty(ninguna.Elementos);
        Assert.Equal(2, sinFiltro.Total);
    }

    [Fact]
    public async Task Un_medico_sin_consultas_ve_una_lista_vacia_con_una_pagina()
    {
        var e = await PrepararAsync();

        var lista = await ListarAsync(e.MedicoUsuarioId);

        Assert.Empty(lista.Elementos);
        Assert.Equal(0, lista.Total);
        Assert.Equal(1, lista.TotalPaginas);
    }

    // ---------- La agenda sabe qué cita tiene consulta ----------

    [Fact]
    public async Task La_agenda_indica_la_consulta_de_cada_cita_atendida_y_nada_en_las_demas()
    {
        var e = await PrepararAsync();
        await MedicosDePrueba.AgregarBloqueAsync(db, e.MedicoId, DayOfWeek.Monday, "08:00", "12:00");
        var consultaId = await RegistrarYObtenerIdAsync(e, PasadoA(9), Notas, DxPrueba);
        var pendiente = await CitaAsync(e, PasadoA(10));

        await using var contexto = db.CrearContexto();
        var huecos = await ServicioDeCitas(contexto).ObtenerAgendaAsync(e.MedicoId, DateOnly.FromDateTime(LunesPasado));

        var atendida = huecos.Single(h => h.Inicio == PasadoA(9)).Cita!;
        Assert.Equal(EstadoCita.Atendida, atendida.Estado);
        Assert.Equal(consultaId, atendida.ConsultaId);

        var programada = huecos.Single(h => h.Inicio == PasadoA(10)).Cita!;
        Assert.Equal(pendiente, programada.Id);
        Assert.Equal(EstadoCita.Programada, programada.Estado);
        Assert.Null(programada.ConsultaId);
    }
}
