using System.Collections.Concurrent;
using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;
using MediCore.Web.Data.Seed;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Inventario;
using MediCore.Web.Services.Notificaciones;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MediCore.Tests.Servicios;

/// <summary>
/// Los datos de demostración (<see cref="DatosDeDemostracion"/>) se cargan una vez en una base de datos nueva y estas pruebas revisan
/// que cumplen las mismas reglas que el sistema exige a lo que captura una persona: citas dentro del horario y sin empalmes, una
/// consulta por cita atendida, camas que no se comparten, existencias que nunca bajan de cero, etc. Un dato de demostración que
/// rompiera una regla le enseñaría algo falso a quien lo vea.
/// </summary>
public class DatosDeDemostracionTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private const string Contrasena = "Demo2026";

    // Miércoles 2 de diciembre de 2026, a las 10:15. El cargador y las pruebas comparten este reloj.
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 15, 0);
    private static readonly RelojFijo Reloj = new(Ahora);

    // Una sola carga por base de datos, aunque cada prueba pida "asegúrate de que está cargada". La primera llamada es la que carga de verdad.
    private static readonly ConcurrentDictionary<string, Task<ResumenDeDemostracion>> Cargas = new();

    private Task<ResumenDeDemostracion> AsegurarCargaAsync() =>
        Cargas.GetOrAdd(db.ConnectionString, _ => CargarAsync());

    private async Task<ResumenDeDemostracion> CargarAsync()
    {
        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        return await DatosDeDemostracion.CargarAsync(alcance.ServiceProvider, Contrasena, Reloj);
    }

    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task La_primera_carga_crea_los_datos_y_su_resumen_coincide_con_la_base_de_datos()
    {
        var resumen = await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        Assert.False(resumen.NoCreoNada);
        Assert.Equal(11, resumen.Usuarios);
        Assert.Equal(4, resumen.Medicos);
        Assert.Equal(20, resumen.Pacientes);
        Assert.Equal(6, resumen.Habitaciones);
        Assert.Equal(12, resumen.Medicamentos);

        Assert.Equal(resumen.Especialidades, await contexto.Especialidades.CountAsync());
        Assert.Equal(resumen.Medicos, await contexto.Medicos.CountAsync());
        Assert.Equal(resumen.Pacientes, await contexto.Pacientes.CountAsync());
        Assert.Equal(resumen.Citas, await contexto.Citas.CountAsync());
        Assert.Equal(resumen.Consultas, await contexto.Consultas.CountAsync());
        Assert.Equal(resumen.Notificaciones, await contexto.Notificaciones.CountAsync());
        Assert.Equal(resumen.Habitaciones, await contexto.Habitaciones.CountAsync());
        Assert.Equal(resumen.Camas, await contexto.Camas.CountAsync());
        Assert.Equal(resumen.Hospitalizaciones, await contexto.Hospitalizaciones.CountAsync());
        Assert.Equal(resumen.Medicamentos, await contexto.Medicamentos.CountAsync());
        Assert.Equal(resumen.Lotes, await contexto.Lotes.CountAsync());
        Assert.Equal(resumen.Movimientos, await contexto.MovimientosInventario.CountAsync());
    }

    [Fact]
    public async Task Cargarlo_otra_vez_no_duplica_nada()
    {
        await AsegurarCargaAsync();

        await using var antes = db.CrearContexto();
        var pacientesAntes = await antes.Pacientes.CountAsync();
        var citasAntes = await antes.Citas.CountAsync();
        var movimientosAntes = await antes.MovimientosInventario.CountAsync();
        var usuariosAntes = await antes.Users.CountAsync();

        var segunda = await CargarAsync();

        Assert.True(segunda.NoCreoNada, segunda.ToString());

        await using var despues = db.CrearContexto();
        Assert.Equal(pacientesAntes, await despues.Pacientes.CountAsync());
        Assert.Equal(citasAntes, await despues.Citas.CountAsync());
        Assert.Equal(movimientosAntes, await despues.MovimientosInventario.CountAsync());
        Assert.Equal(usuariosAntes, await despues.Users.CountAsync());
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Usuarios, médicos y horarios
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Hay_un_usuario_de_demostracion_por_cada_rol_y_se_puede_iniciar_sesion_con_la_contrasena_dada()
    {
        await AsegurarCargaAsync();
        await using var fabrica = db.CrearFabrica();

        using (var alcance = fabrica.Services.CreateScope())
        {
            var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // El primer administrador (Admin1) lo crea el arranque normal con su contraseña secreta; el cargador agrega Admin2.
            foreach (var rol in Roles.Todos)
            {
                var usuarios = await userManager.GetUsersInRoleAsync(rol);
                Assert.Contains(usuarios, u => u.Email!.EndsWith("@medicore.com", StringComparison.Ordinal));
            }
        }

        foreach (var correo in new[] { "Recepcion1@medicore.com", "Medico1@medicore.com", "Farmacia1@medicore.com", "Admin2@medicore.com" })
        {
            // Un cliente nuevo por cada persona: con una sesión ya abierta, la página de login redirige y no tendría el formulario.
            var cliente = UsuariosDePrueba.CrearCliente(fabrica);
            var login = await UsuariosDePrueba.IniciarSesionAsync(cliente, correo, Contrasena);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        }

        // Una cuenta de recepción dada de baja, para ver el filtro de usuarios inactivos.
        await using var contexto = db.CrearContexto();
        var dadaDeBaja = await contexto.Users.SingleAsync(u => u.Email == "Recepcion2@medicore.com");
        Assert.False(dadaDeBaja.Activo);
    }

    [Fact]
    public async Task Los_medicos_tienen_especialidades_activas_y_horarios_en_medias_horas_sin_empalmes()
    {
        await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        var medicos = await contexto.Medicos.AsNoTracking()
            .Include(m => m.Especialidades).ThenInclude(me => me.Especialidad)
            .Include(m => m.Horarios)
            .ToListAsync();

        Assert.Equal(4, medicos.Count);
        Assert.Contains(medicos, m => m.Especialidades.Count > 1); // uno con varias especialidades (T-27)

        foreach (var medico in medicos)
        {
            Assert.NotEmpty(medico.Especialidades);
            Assert.All(medico.Especialidades, me => Assert.True(me.Especialidad.Activa));
            Assert.NotEmpty(medico.Horarios);

            foreach (var bloque in medico.Horarios)
            {
                Assert.True(bloque.HoraInicio.Minute % 30 == 0 && bloque.HoraFin.Minute % 30 == 0);
                Assert.True(bloque.HoraFin > bloque.HoraInicio);
            }

            foreach (var delDia in medico.Horarios.GroupBy(h => h.DiaSemana))
            {
                var ordenados = delDia.OrderBy(h => h.HoraInicio).ToList();
                for (var i = 1; i < ordenados.Count; i++)
                {
                    Assert.True(ordenados[i - 1].HoraFin <= ordenados[i].HoraInicio, "Dos bloques del mismo día se empalman.");
                }
            }
        }

        // Una especialidad inactiva, para ver el filtro de especialidades.
        Assert.Contains(await contexto.Especialidades.ToListAsync(), e => !e.Activa);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Citas, consultas y avisos
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Las_citas_cumplen_las_reglas_de_agenda()
    {
        await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        var horarios = await contexto.HorariosMedico.AsNoTracking().ToListAsync();
        var citas = await contexto.Citas.AsNoTracking()
            .Include(c => c.Paciente)
            .Include(c => c.Medico)
            .Include(c => c.Consulta!).ThenInclude(co => co.Diagnosticos)
            .ToListAsync();

        Assert.Equal(10, citas.Count(c => c.Estado == EstadoCita.Atendida));
        Assert.Equal(3, citas.Count(c => c.Estado == EstadoCita.Cancelada));
        Assert.Equal(12, citas.Count(c => c.Estado == EstadoCita.Programada));

        foreach (var cita in citas)
        {
            var descripcion = $"Cita {cita.Id} ({cita.Estado}, {cita.Inicio:dd/MM/yyyy HH:mm})";

            // Cuadrícula de 30 minutos y duración exacta.
            Assert.True((cita.Inicio.Minute is 0 or 30) && cita.Inicio.Second == 0, $"{descripcion} no cae en la cuadrícula.");
            Assert.Equal(cita.Inicio.AddMinutes(30), cita.Fin);

            // Dentro de un bloque del horario del médico (RN-01).
            var inicio = TimeOnly.FromDateTime(cita.Inicio);
            var fin = TimeOnly.FromDateTime(cita.Fin);
            Assert.True(
                horarios.Any(h => h.MedicoId == cita.MedicoId && h.DiaSemana == cita.Inicio.DayOfWeek
                    && inicio >= h.HoraInicio && fin <= h.HoraFin),
                $"{descripcion} queda fuera del horario del médico.");

            switch (cita.Estado)
            {
                case EstadoCita.Atendida:
                    // Pasó ya, y tiene su única consulta con al menos un diagnóstico (RN-02).
                    Assert.True(cita.Inicio < Ahora, $"{descripcion} está atendida pero es futura.");
                    Assert.NotNull(cita.Consulta);
                    Assert.False(string.IsNullOrWhiteSpace(cita.Consulta!.Notas));
                    Assert.NotEmpty(cita.Consulta.Diagnosticos);
                    break;

                case EstadoCita.Programada:
                    Assert.True(cita.Inicio > Ahora, $"{descripcion} está programada en el pasado.");
                    Assert.Null(cita.Consulta);
                    Assert.True(cita.Paciente.Activo, $"{descripcion} es de un paciente dado de baja.");
                    Assert.True(cita.Medico.Activo);
                    break;

                default:
                    Assert.Null(cita.Consulta);
                    break;
            }
        }

        // Ningún médico tiene dos citas programadas que se empalmen.
        foreach (var delMedico in citas.Where(c => c.Estado == EstadoCita.Programada).GroupBy(c => c.MedicoId))
        {
            var ordenadas = delMedico.OrderBy(c => c.Inicio).ToList();
            for (var i = 1; i < ordenadas.Count; i++)
            {
                Assert.True(ordenadas[i - 1].Fin <= ordenadas[i].Inicio, "Dos citas programadas de un médico se empalman.");
            }
        }
    }

    [Fact]
    public async Task Cada_cita_futura_programada_tiene_su_aviso_para_el_medico_y_la_cancelada_futura_tambien()
    {
        await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        var futuras = await contexto.Citas.AsNoTracking()
            .Include(c => c.Medico)
            .Where(c => c.Estado != EstadoCita.Atendida && c.Inicio > Ahora)
            .ToListAsync();
        var avisos = await contexto.Notificaciones.AsNoTracking().ToListAsync();

        Assert.Equal(13, futuras.Count); // 12 programadas y 1 cancelada
        Assert.Equal(futuras.Count, avisos.Count);

        foreach (var cita in futuras)
        {
            var tipo = cita.Estado == EstadoCita.Programada ? TiposNotificacion.CitaProgramada : TiposNotificacion.CitaCancelada;
            Assert.Contains(avisos, a =>
                a.Tipo == tipo
                && a.UsuarioDestinoId == cita.Medico.UsuarioId
                && a.ClaveDeduplicacion == $"{tipo}:{cita.Id}"
                && a.EntidadId == cita.Id.ToString());
        }

        // Hay avisos leídos y sin leer, para probar el filtro de la bandeja.
        Assert.Contains(avisos, a => a.Leida);
        Assert.Contains(avisos, a => !a.Leida);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Hospitalización
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Las_hospitalizaciones_respetan_que_una_cama_y_un_paciente_tengan_una_sola_activa()
    {
        await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        var hospitalizaciones = await contexto.Hospitalizaciones.AsNoTracking()
            .Include(h => h.Paciente)
            .Include(h => h.Cama).ThenInclude(c => c.Habitacion)
            .ToListAsync();

        var activas = hospitalizaciones.Where(h => h.FechaEgreso is null).ToList();
        var cerradas = hospitalizaciones.Where(h => h.FechaEgreso is not null).ToList();

        Assert.Equal(5, activas.Count);
        Assert.Equal(3, cerradas.Count);

        Assert.Equal(activas.Count, activas.Select(h => h.CamaId).Distinct().Count());
        Assert.Equal(activas.Count, activas.Select(h => h.PacienteId).Distinct().Count());

        foreach (var activa in activas)
        {
            Assert.True(activa.Paciente.Activo, "Hay un paciente dado de baja hospitalizado.");
            Assert.True(activa.Cama.Activa && activa.Cama.Habitacion.Activa, "Hay un paciente en una cama fuera de servicio.");
            Assert.True(activa.FechaIngreso <= Ahora);
        }

        Assert.All(cerradas, h => Assert.True(h.FechaEgreso >= h.FechaIngreso && h.FechaEgreso <= Ahora));

        // Camas para todos los estados del tablero: ocupada, libre y fuera de servicio (cama o habitación).
        var camas = await contexto.Camas.AsNoTracking().Include(c => c.Habitacion).ThenInclude(h => h.Tipo).ToListAsync();
        var ocupadas = activas.Select(h => h.CamaId).ToHashSet();
        Assert.Contains(camas, c => c.Activa && c.Habitacion.Activa && !ocupadas.Contains(c.Id));
        Assert.Contains(camas, c => !c.Activa);
        Assert.Contains(camas, c => !c.Habitacion.Activa);
        Assert.Equal(
            new[] { TiposDePrueba.CuidadosIntensivos, TiposDePrueba.General, TiposDePrueba.Individual },
            camas.Select(c => c.Habitacion.Tipo.Nombre).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray());
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Farmacia
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<Dictionary<string, MedicamentoResumen>> ListarMedicamentosAsync()
    {
        await using var contexto = db.CrearContexto();
        var servicio = new MedicamentoService(
            contexto, new AuditService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()));

        var todos = new List<MedicamentoResumen>();
        for (var pagina = 1; ; pagina++)
        {
            var resultado = await servicio.ListarAsync(null, incluirInactivos: true, pagina);
            todos.AddRange(resultado.Elementos);

            if (pagina >= resultado.TotalPaginas)
            {
                return todos.ToDictionary(m => m.Nombre);
            }
        }
    }

    [Fact]
    public async Task El_inventario_muestra_todos_los_estados_de_stock_y_de_caducidad()
    {
        await AsegurarCargaAsync();
        var medicamentos = await ListarMedicamentosAsync();

        Assert.Equal(12, medicamentos.Count);

        void Verificar(string nombre, NivelDeStock nivel, int disponible, int vencidas = 0, int porCaducar = 0)
        {
            var m = medicamentos[nombre];
            Assert.Equal(nivel, m.Nivel);
            Assert.Equal(disponible, m.Disponible);
            Assert.Equal(vencidas, m.Vencidas);
            Assert.Equal(porCaducar, m.LotesPorCaducar);
        }

        Verificar("Paracetamol 500 mg tabletas", NivelDeStock.Normal, 390);
        Verificar("Ibuprofeno 400 mg tabletas", NivelDeStock.Normal, 180, vencidas: 12, porCaducar: 1);
        Verificar("Amoxicilina 500 mg cápsulas", NivelDeStock.Bajo, 50);
        Verificar("Omeprazol 20 mg cápsulas", NivelDeStock.SinExistencias, 0);
        Verificar("Metformina 850 mg tabletas", NivelDeStock.Normal, 235);
        Verificar("Losartán 50 mg tabletas", NivelDeStock.Normal, 160, porCaducar: 1);
        Verificar("Salbutamol 100 mcg inhalador", NivelDeStock.Normal, 32);
        Verificar("Suero fisiológico 0.9% 500 ml", NivelDeStock.SinExistencias, 0, vencidas: 25); // todo su stock está vencido
        Verificar("Loratadina 10 mg tabletas", NivelDeStock.Normal, 45);
        Verificar("Insulina NPH 100 UI/ml frasco", NivelDeStock.Bajo, 8, porCaducar: 1);
        Verificar("Ketorolaco 30 mg/ml ampolleta", NivelDeStock.Normal, 125);

        // Dado de baja y sin unidades (lo que permite darlo de baja).
        var cefalexina = medicamentos["Cefalexina 500 mg cápsulas"];
        Assert.False(cefalexina.Activo);
        Assert.Equal(0, cefalexina.Disponible + cefalexina.Vencidas);
    }

    [Fact]
    public async Task El_lote_sugerido_para_surtir_es_el_vigente_que_caduca_primero_y_nunca_un_lote_vencido()
    {
        await AsegurarCargaAsync();
        var ibuprofeno = (await ListarMedicamentosAsync())["Ibuprofeno 400 mg tabletas"];

        await using var contexto = db.CrearContexto();
        var servicio = new MedicamentoService(
            contexto, new AuditService(contexto, Reloj), Reloj, Options.Create(new InventarioOpciones()));
        var detalle = await servicio.ObtenerAsync(ibuprofeno.Id, paginaMovimientos: 1, incluirAgotados: false);

        Assert.NotNull(detalle);
        Assert.Equal("L-IBU-2511", detalle!.LoteSugerido?.NumeroLote); // caduca en 12 días; el L-IBU-2403 ya venció
    }

    [Fact]
    public async Task Los_movimientos_nunca_dejan_un_lote_en_negativo_y_cada_lote_empieza_con_su_alta()
    {
        await AsegurarCargaAsync();
        await using var contexto = db.CrearContexto();

        var farmacia = await contexto.Users.SingleAsync(u => u.Email == "Farmacia1@medicore.com");
        var lotes = await contexto.Lotes.AsNoTracking().Include(l => l.Movimientos).ToListAsync();

        Assert.NotEmpty(lotes);

        foreach (var lote in lotes)
        {
            var ordenados = lote.Movimientos.OrderBy(m => m.Fecha).ThenBy(m => m.Id).ToList();

            Assert.Equal(TipoMovimiento.Entrada, ordenados[0].Tipo);
            Assert.Equal(lote.CantidadInicial, ordenados[0].Cantidad);

            var acumulado = 0;
            foreach (var movimiento in ordenados)
            {
                acumulado += movimiento.Cantidad;
                Assert.True(acumulado >= 0, $"El lote {lote.NumeroLote} quedaría en negativo el {movimiento.Fecha:dd/MM/yyyy}.");
                Assert.True(movimiento.Fecha <= Ahora);
                Assert.Equal(farmacia.Id, movimiento.UsuarioId);

                if (movimiento.Tipo == TipoMovimiento.Ajuste)
                {
                    Assert.False(string.IsNullOrWhiteSpace(movimiento.Observacion), "Un ajuste sin motivo.");
                }
            }
        }

        // Hay movimientos de los tres tipos, para ver el historial completo.
        var tipos = lotes.SelectMany(l => l.Movimientos).Select(m => m.Tipo).Distinct().ToHashSet();
        Assert.Contains(TipoMovimiento.Entrada, tipos);
        Assert.Contains(TipoMovimiento.Salida, tipos);
        Assert.Contains(TipoMovimiento.Ajuste, tipos);
    }
}

/// <summary>Qué pasa si la contraseña no sirve. Tiene su propia base de datos para poder afirmar que no quedó nada.</summary>
public class DatosDeDemostracionContrasenaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 12, 2, 10, 15, 0));

    [Fact]
    public async Task Una_contrasena_que_no_cumple_la_politica_falla_con_un_mensaje_claro_y_no_deja_nada_a_medias()
    {
        await using var fabrica = db.CrearFabrica();

        using (var alcance = fabrica.Services.CreateScope())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => DatosDeDemostracion.CargarAsync(alcance.ServiceProvider, "abc", Reloj));
            Assert.Contains("contraseña", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        using (var alcance = fabrica.Services.CreateScope())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => DatosDeDemostracion.CargarAsync(alcance.ServiceProvider, "  ", Reloj));
            Assert.Contains("contraseña", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using var contexto = db.CrearContexto();
        Assert.Equal(0, await contexto.Pacientes.CountAsync());
        Assert.Equal(0, await contexto.Medicamentos.CountAsync());
        Assert.Equal(0, await contexto.Users.CountAsync(u => u.Email!.EndsWith("@medicore.com")));
    }

}

/// <summary>Con el marcador {usuario} en la contraseña cada cuenta tiene la suya (T-48). También con su propia base de datos.</summary>
public class DatosDeDemostracionContrasenaPorCuentaTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 12, 2, 10, 15, 0));

    [Fact]
    public async Task Con_el_marcador_usuario_cada_cuenta_entra_con_su_propia_contrasena()
    {
        await using var fabrica = db.CrearFabrica();

        using (var alcance = fabrica.Services.CreateScope())
        {
            await DatosDeDemostracion.CargarAsync(alcance.ServiceProvider, "{usuario}03", Reloj);
        }

        using (var alcance = fabrica.Services.CreateScope())
        {
            var userManager = alcance.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            foreach (var (correo, contrasena, rol) in new[]
            {
                ("Enfermeria1@medicore.com", "Enfermeria103", Roles.Enfermeria),
                ("Enfermeria2@medicore.com", "Enfermeria203", Roles.Enfermeria),
                ("Medico1@medicore.com", "Medico103", Roles.Medico),
                ("Medico4@medicore.com", "Medico403", Roles.Medico),
                ("Recepcion1@medicore.com", "Recepcion103", Roles.Recepcion),
                ("Farmacia1@medicore.com", "Farmacia103", Roles.Farmacia),
                ("Direccion1@medicore.com", "Direccion103", Roles.Direccion),
                ("Admin2@medicore.com", "Admin203", Roles.Administrador),
            })
            {
                var usuario = await userManager.FindByEmailAsync(correo);
                Assert.NotNull(usuario);
                Assert.True(await userManager.CheckPasswordAsync(usuario, contrasena), $"{correo} debería entrar con {contrasena}.");
                Assert.True(await userManager.IsInRoleAsync(usuario, rol), $"{correo} debería tener el rol {rol}.");
            }

            // La contraseña de una cuenta no sirve en otra.
            var medico = await userManager.FindByEmailAsync("Medico1@medicore.com");
            Assert.NotNull(medico);
            Assert.False(await userManager.CheckPasswordAsync(medico, "Enfermeria103"));
        }
    }
}

/// <summary>Qué pasa si ya hay datos capturados a mano que chocan por nombre. También con su propia base de datos.</summary>
public class DatosDeDemostracionSobreDatosExistentesTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly RelojFijo Reloj = new(new DateTime(2026, 12, 2, 10, 15, 0));

    [Fact]
    public async Task Si_ya_existen_una_habitacion_un_medicamento_y_una_especialidad_con_esos_nombres_los_respeta_y_carga_el_resto()
    {
        // Datos "capturados a mano" que chocan por nombre con los de demostración.
        await using (var contexto = db.CrearContexto())
        {
            var habitacion = new Habitacion { Codigo = "101", TipoHabitacionId = await TiposDePrueba.IdAsync(contexto, TiposDePrueba.Individual) };
            habitacion.Camas.Add(new Cama { Codigo = "Z" });
            contexto.Habitaciones.Add(habitacion);
            contexto.Medicamentos.Add(new Medicamento { Nombre = "Paracetamol 500 mg tabletas", StockMinimo = 5 });
            contexto.Especialidades.Add(new Especialidad { Nombre = "Pediatría" });
            await contexto.SaveChangesAsync();
        }

        await using var fabrica = db.CrearFabrica();
        using var alcance = fabrica.Services.CreateScope();
        var resumen = await DatosDeDemostracion.CargarAsync(alcance.ServiceProvider, "Demo2026", Reloj);

        Assert.Equal(5, resumen.Habitaciones);       // la 101 ya existía
        Assert.Equal(5, resumen.Especialidades);     // "Pediatría" ya existía
        Assert.Equal(11, resumen.Medicamentos);      // el paracetamol ya existía
        Assert.Equal(5, resumen.Hospitalizaciones);  // las de las camas 101-A, 101-B y 101-C no se cargan: esa habitación no es de demostración

        await using var verificacion = db.CrearContexto();

        // Lo capturado a mano quedó como estaba.
        var original = await verificacion.Habitaciones.Include(h => h.Camas).SingleAsync(h => h.Codigo == "101");
        Assert.Equal(await TiposDePrueba.IdAsync(verificacion, TiposDePrueba.Individual), original.TipoHabitacionId);
        Assert.Equal(new[] { "Z" }, original.Camas.Select(c => c.Codigo).ToArray());

        var paracetamol = await verificacion.Medicamentos.Include(m => m.Lotes).SingleAsync(m => m.Nombre == "Paracetamol 500 mg tabletas");
        Assert.Equal(5, paracetamol.StockMinimo);
        Assert.Empty(paracetamol.Lotes);
    }
}
