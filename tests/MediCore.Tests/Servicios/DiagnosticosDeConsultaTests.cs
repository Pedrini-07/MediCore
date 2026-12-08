using MediCore.Tests.Helpers;
using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Consultas;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>
/// T-51: el médico puede agregar, editar y retirar los diagnósticos de una consulta ya registrada (el CRUD que pidió el profesor). Se prueba el
/// servicio con la base de datos real: que cada cambio se guarde junto con su auditoría (y sin el texto clínico, RNF-03), que se respeten los
/// límites (entre 1 y 10 activos, sin repetidos), que retirar sea una baja lógica (la fila se conserva), que cada médico solo toque lo suyo
/// (RF-16) y que dos pestañas a la vez no puedan dejar la consulta sin diagnósticos ni pasarse del tope.
///
/// Cada prueba arma su propia consulta con su propio médico, así que comparten la base de datos sin estorbarse.
/// Reloj fijo: "ahora" es el miércoles 11 de noviembre de 2026 a las 10:00.
/// </summary>
public class DiagnosticosDeConsultaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 11, 11, 10, 0, 0));
    private static readonly DateTime LunesPasado = new(2026, 11, 9);

    private const string NombreMedico = "Dr. Diagnosticos";

    private static ConsultaService Servicio(AppDbContext contexto) => new(contexto, new AuditService(contexto, Reloj), Reloj);

    /// <summary>Un servicio de auditoría que siempre falla, para comprobar que entonces no queda nada a medias (RNF-05).</summary>
    private sealed class AuditoriaQueFalla : IAuditService
    {
        public Task RegistrarAsync(
            string? usuarioId, string accion, string entidad, string? entidadId = null, string? detalle = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("La auditoría falló a propósito.");
    }

    /// <summary>Un médico con una consulta ya registrada. <see cref="Marca"/> identifica a su paciente ("Ana {Marca}").</summary>
    private sealed record Caso(string MedicoUsuarioId, int MedicoId, int ConsultaId, string Marca);

    /// <summary>Registra una consulta (por el servicio, como lo haría el médico) con los diagnósticos indicados, en el orden dado.</summary>
    private async Task<Caso> PrepararAsync(params string[] diagnosticos)
    {
        var actorId = await CitasDePrueba.CrearActorAsync(db);
        var marca = PacientesDePrueba.MarcaUnica();
        var paciente = await PacientesDePrueba.CrearAsync(db, marca, nacimiento: new DateOnly(1990, 5, 17));
        var (usuarioId, medicoId) = await MedicosDePrueba.CrearDirectoAsync(db, NombreMedico, true);
        var cita = await CitasDePrueba.CrearAsync(db, actorId, paciente.Id, medicoId, LunesPasado.AddHours(9), EstadoCita.Programada);

        await using (var contexto = db.CrearContexto())
        {
            var registro = await Servicio(contexto).RegistrarAsync(new NuevaConsulta(cita.Id, "Notas de la consulta", diagnosticos), usuarioId);
            Assert.True(registro.Exito, registro.Error);
        }

        await using var lectura = db.CrearContexto();
        var consultaId = await lectura.Consultas.AsNoTracking().Where(c => c.CitaId == cita.Id).Select(c => c.Id).SingleAsync();

        return new Caso(usuarioId, medicoId, consultaId, marca);
    }

    private async Task<Caso> PrepararConTresAsync() => await PrepararAsync("Dx 1", "Dx 2", "Dx 3");

    /// <summary>Un médico distinto, con su propia consulta: sirve de "intruso" frente a la consulta de otro.</summary>
    private async Task<Caso> OtroMedicoAsync() => await PrepararAsync("Dx de otro médico");

    private async Task<List<Diagnostico>> DiagnosticosAsync(int consultaId)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.Diagnosticos.AsNoTracking().Where(d => d.ConsultaId == consultaId).OrderBy(d => d.Id).ToListAsync();
    }

    private async Task<string[]> ActivosAsync(int consultaId) =>
        (await DiagnosticosAsync(consultaId)).Where(d => d.Activo).Select(d => d.Descripcion).ToArray();

    private async Task<int> IdDeAsync(int consultaId, string texto) =>
        (await DiagnosticosAsync(consultaId)).First(d => d.Descripcion == texto).Id;

    private async Task<List<RegistroAuditoria>> AuditoriasAsync(string usuarioId, string accion)
    {
        await using var contexto = db.CrearContexto();
        return await contexto.RegistrosAuditoria.AsNoTracking().Where(a => a.UsuarioId == usuarioId && a.Accion == accion).ToListAsync();
    }

    private async Task DarDeBajaAlMedicoAsync(int medicoId)
    {
        await using var contexto = db.CrearContexto();
        await contexto.Medicos.Where(m => m.Id == medicoId).ExecuteUpdateAsync(s => s.SetProperty(m => m.Activo, false));
    }

    private async Task<Resultado> AgregarAsync(string usuarioId, int consultaId, string? texto)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).AgregarDiagnosticoAsync(consultaId, texto, usuarioId);
    }

    private async Task<Resultado> EditarAsync(string usuarioId, int diagnosticoId, string? texto)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).EditarDiagnosticoAsync(diagnosticoId, texto, usuarioId);
    }

    private async Task<Resultado> RetirarAsync(string usuarioId, int diagnosticoId)
    {
        await using var contexto = db.CrearContexto();
        return await Servicio(contexto).RetirarDiagnosticoAsync(diagnosticoId, usuarioId);
    }

    private async Task<DetalleDeConsulta> DetalleAsync(Caso c)
    {
        await using var contexto = db.CrearContexto();
        return (await Servicio(contexto).ObtenerAsync(c.ConsultaId, c.MedicoUsuarioId))!;
    }

    // ---------- Agregar ----------

    [Fact]
    public async Task Agregar_guarda_el_diagnostico_activo_al_final_y_lo_audita_sin_el_texto()
    {
        var c = await PrepararConTresAsync();

        var resultado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, "   Hipertensión    arterial ");

        Assert.True(resultado.Exito, resultado.Error);

        // Se quitan los espacios sobrantes y queda al final, después de los que ya había.
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3", "Hipertensión arterial" }, await ActivosAsync(c.ConsultaId));

        var nuevo = (await DiagnosticosAsync(c.ConsultaId)).Last();
        var auditoria = Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoAgregado));
        Assert.Equal("Diagnostico", auditoria.Entidad);
        Assert.Equal(nuevo.Id.ToString(), auditoria.EntidadId);
        Assert.Contains("Ana " + c.Marca, auditoria.Detalle);
        Assert.Contains(NombreMedico, auditoria.Detalle);
        Assert.Contains("quedan 4 diagnósticos activos", auditoria.Detalle);

        // RNF-03: nada clínico en la auditoría.
        Assert.DoesNotContain("Hipertensión", auditoria.Detalle);
    }

    public static TheoryData<string?, string> TextosInvalidos => new()
    {
        { null, "Escribe el diagnóstico." },
        { "   ", "Escribe el diagnóstico." },
        { new string('x', DiagnosticoConfiguration.LongitudMaximaDescripcion + 1), "200 caracteres" },
        { "Dx 2", "ya tiene el diagnóstico" },
        { "  dX   2 ", "ya tiene el diagnóstico" }, // sin distinguir mayúsculas ni espacios de más
    };

    [Theory]
    [MemberData(nameof(TextosInvalidos))]
    public async Task Agregar_rechaza_un_texto_vacio_largo_o_repetido_y_no_deja_rastro(string? texto, string fragmentoDelError)
    {
        var c = await PrepararConTresAsync();

        var resultado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, texto);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelError, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Empty(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoAgregado));
    }

    [Fact]
    public async Task Agregar_respeta_el_tope_de_diez_activos_y_los_retirados_no_cuentan()
    {
        var c = await PrepararAsync(Enumerable.Range(1, DiagnosticoConfiguration.MaximoPorConsulta).Select(i => $"Dx {i}").ToArray());

        var rechazado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, "Dx once");

        Assert.False(rechazado.Exito);
        Assert.Contains("máximo 10 diagnósticos", rechazado.Error);
        Assert.Equal(10, (await ActivosAsync(c.ConsultaId)).Length);

        // Al retirar uno hay lugar otra vez: el retirado no cuenta para el tope.
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 1"))).Exito);
        var aceptado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, "Dx once");

        Assert.True(aceptado.Exito, aceptado.Error);
        Assert.Equal(10, (await ActivosAsync(c.ConsultaId)).Length);
        Assert.Equal(11, (await DiagnosticosAsync(c.ConsultaId)).Count); // el retirado sigue guardado
    }

    [Fact]
    public async Task Se_puede_volver_a_agregar_el_texto_de_un_diagnostico_retirado()
    {
        var c = await PrepararConTresAsync();
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 2"))).Exito);

        var resultado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, "Dx 2");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 3", "Dx 2" }, await ActivosAsync(c.ConsultaId));
        Assert.Equal(2, (await DiagnosticosAsync(c.ConsultaId)).Count(d => d.Descripcion == "Dx 2")); // uno retirado y uno activo
    }

    [Fact]
    public async Task Agregar_a_la_consulta_de_otro_medico_o_a_una_que_no_existe_dice_que_no_existe()
    {
        var dueno = await PrepararConTresAsync();
        var intruso = await OtroMedicoAsync();

        var ajena = await AgregarAsync(intruso.MedicoUsuarioId, dueno.ConsultaId, "Dx del intruso");
        var inexistente = await AgregarAsync(dueno.MedicoUsuarioId, int.MaxValue, "Dx fantasma");

        Assert.False(ajena.Exito);
        Assert.Equal("La consulta no existe.", ajena.Error);
        Assert.False(inexistente.Exito);
        Assert.Equal("La consulta no existe.", inexistente.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(dueno.ConsultaId));
        Assert.Empty(await AuditoriasAsync(intruso.MedicoUsuarioId, AccionesAuditoria.DiagnosticoAgregado));
    }

    [Fact]
    public async Task Agregar_con_el_perfil_de_medico_dado_de_baja_se_rechaza()
    {
        var c = await PrepararConTresAsync();
        await DarDeBajaAlMedicoAsync(c.MedicoId);

        var resultado = await AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, "Dx nuevo");

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.Equal(3, (await ActivosAsync(c.ConsultaId)).Length);
    }

    // ---------- Editar ----------

    [Fact]
    public async Task Editar_cambia_el_texto_lo_limpia_y_lo_audita_sin_el_texto()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        var resultado = await EditarAsync(c.MedicoUsuarioId, id, "  Gastritis   crónica ");

        Assert.True(resultado.Exito, resultado.Error);

        // Conserva su lugar (mismo Id): solo cambia el texto.
        Assert.Equal(new[] { "Dx 1", "Gastritis crónica", "Dx 3" }, await ActivosAsync(c.ConsultaId));

        var auditoria = Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
        Assert.Equal("Diagnostico", auditoria.Entidad);
        Assert.Equal(id.ToString(), auditoria.EntidadId);
        Assert.Contains("Ana " + c.Marca, auditoria.Detalle);
        Assert.Contains("quedan 3 diagnósticos activos", auditoria.Detalle);

        // RNF-03: ni el texto nuevo ni el anterior van a la auditoría.
        Assert.DoesNotContain("Gastritis", auditoria.Detalle);
        Assert.DoesNotContain("Dx 2", auditoria.Detalle);
    }

    [Fact]
    public async Task Editar_dejando_el_mismo_texto_no_es_error_y_no_ensucia_la_auditoria()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        var resultado = await EditarAsync(c.MedicoUsuarioId, id, "  Dx 2  ");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Empty(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
    }

    [Fact]
    public async Task Editar_solo_las_mayusculas_si_cuenta_como_cambio()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        // No choca consigo mismo aunque "dx 2" y "Dx 2" sean iguales sin distinguir mayúsculas.
        var resultado = await EditarAsync(c.MedicoUsuarioId, id, "dx 2");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
    }

    public static TheoryData<string?, string> TextosInvalidosAlEditar => new()
    {
        { null, "Escribe el diagnóstico." },
        { "", "Escribe el diagnóstico." },
        { new string('y', DiagnosticoConfiguration.LongitudMaximaDescripcion + 1), "200 caracteres" },
        { "DX 3", "ya tiene el diagnóstico" }, // es el texto de OTRO diagnóstico activo
    };

    [Theory]
    [MemberData(nameof(TextosInvalidosAlEditar))]
    public async Task Editar_rechaza_un_texto_vacio_largo_o_repetido_de_otro_activo_y_no_cambia_nada(string? texto, string fragmentoDelError)
    {
        var c = await PrepararConTresAsync();

        var resultado = await EditarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 2"), texto);

        Assert.False(resultado.Exito);
        Assert.Contains(fragmentoDelError, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Empty(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
    }

    [Fact]
    public async Task Editar_puede_usar_el_texto_de_un_diagnostico_retirado()
    {
        var c = await PrepararConTresAsync();
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 3"))).Exito);

        var resultado = await EditarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 2"), "Dx 3");

        Assert.True(resultado.Exito, resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 3" }, await ActivosAsync(c.ConsultaId));
    }

    [Fact]
    public async Task Un_diagnostico_retirado_ya_no_se_puede_editar()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, id)).Exito);

        var resultado = await EditarAsync(c.MedicoUsuarioId, id, "Texto nuevo");

        Assert.False(resultado.Exito);
        Assert.Contains("ya fue retirado", resultado.Error);
        Assert.Equal("Dx 2", (await DiagnosticosAsync(c.ConsultaId)).Single(d => d.Id == id).Descripcion);
        Assert.Empty(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
    }

    [Fact]
    public async Task Editar_el_diagnostico_de_otro_medico_o_uno_que_no_existe_dice_que_no_existe()
    {
        var dueno = await PrepararConTresAsync();
        var intruso = await OtroMedicoAsync();
        var id = await IdDeAsync(dueno.ConsultaId, "Dx 1");

        var ajeno = await EditarAsync(intruso.MedicoUsuarioId, id, "Cambiado por el intruso");
        var inexistente = await EditarAsync(dueno.MedicoUsuarioId, int.MaxValue, "Fantasma");

        Assert.False(ajeno.Exito);
        Assert.Equal("El diagnóstico no existe.", ajeno.Error);
        Assert.False(inexistente.Exito);
        Assert.Equal("El diagnóstico no existe.", inexistente.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(dueno.ConsultaId));
        Assert.Empty(await AuditoriasAsync(intruso.MedicoUsuarioId, AccionesAuditoria.DiagnosticoEditado));
    }

    [Fact]
    public async Task Editar_con_el_perfil_de_medico_dado_de_baja_se_rechaza()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");
        await DarDeBajaAlMedicoAsync(c.MedicoId);

        var resultado = await EditarAsync(c.MedicoUsuarioId, id, "Texto nuevo");

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
    }

    // ---------- Retirar (baja lógica) ----------

    [Fact]
    public async Task Retirar_conserva_la_fila_con_Activo_falso_y_lo_audita_sin_el_texto()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        var resultado = await RetirarAsync(c.MedicoUsuarioId, id);

        Assert.True(resultado.Exito, resultado.Error);

        // La fila sigue en la base de datos (baja lógica); solo dejó de ser activa.
        var todos = await DiagnosticosAsync(c.ConsultaId);
        Assert.Equal(3, todos.Count);
        var retirado = todos.Single(d => d.Id == id);
        Assert.False(retirado.Activo);
        Assert.Equal("Dx 2", retirado.Descripcion);
        Assert.Equal(new[] { "Dx 1", "Dx 3" }, await ActivosAsync(c.ConsultaId));

        var auditoria = Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado));
        Assert.Equal("Diagnostico", auditoria.Entidad);
        Assert.Equal(id.ToString(), auditoria.EntidadId);
        Assert.Contains("Ana " + c.Marca, auditoria.Detalle);
        Assert.Contains("quedan 2 diagnósticos activos", auditoria.Detalle);
        Assert.DoesNotContain("Dx 2", auditoria.Detalle);
    }

    [Fact]
    public async Task No_se_puede_retirar_el_unico_diagnostico_activo()
    {
        var c = await PrepararAsync("Único");

        var resultado = await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Único"));

        Assert.False(resultado.Exito);
        Assert.Contains("al menos un diagnóstico", resultado.Error);
        Assert.Equal(new[] { "Único" }, await ActivosAsync(c.ConsultaId));
        Assert.Empty(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado));
    }

    [Fact]
    public async Task Se_puede_retirar_hasta_dejar_uno_y_el_ultimo_ya_no()
    {
        var c = await PrepararConTresAsync();

        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 1"))).Exito);
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 2"))).Exito);
        var ultimo = await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 3"));

        Assert.False(ultimo.Exito);
        Assert.Equal(new[] { "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Equal(2, (await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado)).Count);
    }

    [Fact]
    public async Task Retirar_dos_veces_el_mismo_no_es_error_y_se_audita_una_sola_vez()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        Assert.True((await RetirarAsync(c.MedicoUsuarioId, id)).Exito);
        var otraVez = await RetirarAsync(c.MedicoUsuarioId, id); // por ejemplo, un doble clic

        Assert.True(otraVez.Exito, otraVez.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado));
    }

    [Fact]
    public async Task Retirar_el_diagnostico_de_otro_medico_o_uno_que_no_existe_dice_que_no_existe()
    {
        var dueno = await PrepararConTresAsync();
        var intruso = await OtroMedicoAsync();
        var id = await IdDeAsync(dueno.ConsultaId, "Dx 1");

        var ajeno = await RetirarAsync(intruso.MedicoUsuarioId, id);
        var inexistente = await RetirarAsync(dueno.MedicoUsuarioId, int.MaxValue);

        Assert.False(ajeno.Exito);
        Assert.Equal("El diagnóstico no existe.", ajeno.Error);
        Assert.False(inexistente.Exito);
        Assert.Equal("El diagnóstico no existe.", inexistente.Error);
        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(dueno.ConsultaId));
        Assert.Empty(await AuditoriasAsync(intruso.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado));
    }

    [Fact]
    public async Task Retirar_con_el_perfil_de_medico_dado_de_baja_se_rechaza()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 1");
        await DarDeBajaAlMedicoAsync(c.MedicoId);

        var resultado = await RetirarAsync(c.MedicoUsuarioId, id);

        Assert.False(resultado.Exito);
        Assert.Contains("dado de baja", resultado.Error);
        Assert.Equal(3, (await ActivosAsync(c.ConsultaId)).Length);
    }

    // ---------- Lo que se ve ----------

    [Fact]
    public async Task El_detalle_separa_activos_y_retirados_y_Mis_consultas_solo_muestra_los_activos()
    {
        var c = await PrepararConTresAsync();
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, await IdDeAsync(c.ConsultaId, "Dx 2"))).Exito);

        var detalle = await DetalleAsync(c);

        Assert.Equal(new[] { "Dx 1", "Dx 3" }, detalle.Diagnosticos.Select(d => d.Descripcion).ToArray());
        Assert.Equal(new[] { "Dx 2" }, detalle.Retirados.Select(d => d.Descripcion).ToArray());
        Assert.True(detalle.SePuedeModificar);
        Assert.True(detalle.SePuedeAgregar);
        Assert.True(detalle.SePuedeRetirar);

        await using var contexto = db.CrearContexto();
        var lista = await Servicio(contexto).ListarAsync(c.MedicoUsuarioId, c.Marca, 1);
        Assert.Equal(new[] { "Dx 1", "Dx 3" }, Assert.Single(lista.Elementos).Diagnosticos.ToArray());
    }

    [Fact]
    public async Task El_detalle_no_ofrece_retirar_el_unico_ni_agregar_al_llegar_al_tope()
    {
        var unico = await PrepararAsync("Único");
        var lleno = await PrepararAsync(Enumerable.Range(1, DiagnosticoConfiguration.MaximoPorConsulta).Select(i => $"Dx {i}").ToArray());

        var detalleUnico = await DetalleAsync(unico);
        Assert.True(detalleUnico.SePuedeAgregar);
        Assert.False(detalleUnico.SePuedeRetirar);

        var detalleLleno = await DetalleAsync(lleno);
        Assert.False(detalleLleno.SePuedeAgregar);
        Assert.True(detalleLleno.SePuedeRetirar);
    }

    [Fact]
    public async Task Con_el_perfil_de_medico_dado_de_baja_el_detalle_no_ofrece_cambios_y_explica_por_que()
    {
        var c = await PrepararConTresAsync();
        await DarDeBajaAlMedicoAsync(c.MedicoId);

        var detalle = await DetalleAsync(c);

        Assert.False(detalle.SePuedeModificar);
        Assert.False(detalle.SePuedeAgregar);
        Assert.False(detalle.SePuedeRetirar);
        Assert.Contains("dado de baja", detalle.MotivoNoModificable);
        Assert.Equal(3, detalle.Diagnosticos.Count); // seguir viendo lo suyo sí se puede
    }

    [Fact]
    public async Task ObtenerDiagnostico_devuelve_los_datos_o_el_motivo_por_el_que_no_se_puede_editar()
    {
        var c = await PrepararConTresAsync();
        var intruso = await OtroMedicoAsync();
        var activo = await IdDeAsync(c.ConsultaId, "Dx 1");
        var aRetirar = await IdDeAsync(c.ConsultaId, "Dx 2");
        Assert.True((await RetirarAsync(c.MedicoUsuarioId, aRetirar)).Exito);

        await using var contexto = db.CrearContexto();
        var servicio = Servicio(contexto);

        var paraEditar = await servicio.ObtenerDiagnosticoAsync(activo, c.MedicoUsuarioId);
        Assert.NotNull(paraEditar);
        Assert.Equal(c.ConsultaId, paraEditar.ConsultaId);
        Assert.Equal("Ana " + c.Marca, paraEditar.Paciente);
        Assert.Equal("Dx 1", paraEditar.Descripcion);
        Assert.True(paraEditar.SePuedeEditar);

        var retirado = await servicio.ObtenerDiagnosticoAsync(aRetirar, c.MedicoUsuarioId);
        Assert.NotNull(retirado);
        Assert.False(retirado.SePuedeEditar);
        Assert.Contains("retirado", retirado.MotivoNoEditable);

        // Ajeno e inexistente dan lo mismo: nulo (RF-16).
        Assert.Null(await servicio.ObtenerDiagnosticoAsync(activo, intruso.MedicoUsuarioId));
        Assert.Null(await servicio.ObtenerDiagnosticoAsync(int.MaxValue, c.MedicoUsuarioId));
    }

    // ---------- Todo o nada (RNF-05) ----------

    [Fact]
    public async Task Si_la_auditoria_falla_agregar_no_deja_el_diagnostico()
    {
        var c = await PrepararConTresAsync();

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new ConsultaService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.AgregarDiagnosticoAsync(c.ConsultaId, "Dx nuevo", c.MedicoUsuarioId));
        }

        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
        Assert.Equal(3, (await DiagnosticosAsync(c.ConsultaId)).Count);
    }

    [Fact]
    public async Task Si_la_auditoria_falla_editar_no_cambia_el_texto()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new ConsultaService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.EditarDiagnosticoAsync(id, "Texto nuevo", c.MedicoUsuarioId));
        }

        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
    }

    [Fact]
    public async Task Si_la_auditoria_falla_retirar_no_retira_nada()
    {
        var c = await PrepararConTresAsync();
        var id = await IdDeAsync(c.ConsultaId, "Dx 2");

        await using (var contexto = db.CrearContexto())
        {
            var servicio = new ConsultaService(contexto, new AuditoriaQueFalla(), Reloj);
            await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.RetirarDiagnosticoAsync(id, c.MedicoUsuarioId));
        }

        Assert.Equal(new[] { "Dx 1", "Dx 2", "Dx 3" }, await ActivosAsync(c.ConsultaId));
    }

    // ---------- Dos pestañas a la vez ----------

    [Fact]
    public async Task Si_dos_pestañas_retiran_a_la_vez_los_dos_diagnosticos_de_una_consulta_siempre_queda_uno()
    {
        var c = await PrepararAsync("Dx A", "Dx B");
        var ids = new[] { await IdDeAsync(c.ConsultaId, "Dx A"), await IdDeAsync(c.ConsultaId, "Dx B") };

        // Cada intento usa su propia conexión, como dos pestañas distintas. Si ocurren a la vez, SQL Server hace que una espere o falle;
        // si una termina antes, la otra encuentra solo un diagnóstico activo. De cualquier forma, solo una puede lograrlo.
        var resultados = await Task.WhenAll(ids.Select(id => Task.Run(() => RetirarAsync(c.MedicoUsuarioId, id))));

        Assert.Equal(1, resultados.Count(r => r.Exito));
        Assert.Single(await ActivosAsync(c.ConsultaId));
        Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoRetirado));

        var rechazado = Assert.Single(resultados, r => !r.Exito);
        Assert.True(
            rechazado.Error!.Contains("al menos un diagnóstico") || rechazado.Error.Contains("cambió mientras"),
            $"El mensaje del intento perdedor no es el esperado: {rechazado.Error}");
    }

    [Fact]
    public async Task Si_dos_pestañas_agregan_a_la_vez_con_un_solo_lugar_libre_solo_una_lo_logra()
    {
        var c = await PrepararAsync(Enumerable.Range(1, DiagnosticoConfiguration.MaximoPorConsulta - 1).Select(i => $"Dx {i}").ToArray()); // 9 de 10

        var resultados = await Task.WhenAll(new[] { "Dx nuevo A", "Dx nuevo B" }.Select(texto => Task.Run(() => AgregarAsync(c.MedicoUsuarioId, c.ConsultaId, texto))));

        Assert.Equal(1, resultados.Count(r => r.Exito));
        Assert.Equal(DiagnosticoConfiguration.MaximoPorConsulta, (await ActivosAsync(c.ConsultaId)).Length);
        Assert.Single(await AuditoriasAsync(c.MedicoUsuarioId, AccionesAuditoria.DiagnosticoAgregado));
    }
}
