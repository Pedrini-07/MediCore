using System.Globalization;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Parte clínica y de agenda de los datos de demostración: especialidades, médicos con su horario, pacientes, citas (atendidas con su
/// consulta, canceladas y programadas para los próximos días hábiles) y los avisos que esas citas habrían generado.
/// </summary>
internal static class DemostracionDeAgenda
{
    // ---------------------------------------------------------------------------------------------------------------------
    // Especialidades y médicos
    // ---------------------------------------------------------------------------------------------------------------------

    private static readonly (string Nombre, bool Activa)[] Especialidades =
    [
        ("Medicina general", true),
        ("Pediatría", true),
        ("Cardiología", true),
        ("Traumatología", true),
        ("Ginecología", true),
        ("Dermatología", false), // una desactivada, para ver el filtro "incluir inactivas"
    ];

    private sealed record MedicoDemo(string Clave, string[] Especialidades, (DayOfWeek Dia, TimeOnly Inicio, TimeOnly Fin)[] Bloques);

    private static readonly MedicoDemo[] Medicos =
    [
        // Mañana y tarde, de lunes a viernes: dos bloques por día.
        new("salazar", ["Medicina general", "Pediatría"], [
            (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(13, 0)), (DayOfWeek.Monday, new TimeOnly(15, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(13, 0)), (DayOfWeek.Tuesday, new TimeOnly(15, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Wednesday, new TimeOnly(9, 0), new TimeOnly(13, 0)), (DayOfWeek.Wednesday, new TimeOnly(15, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Thursday, new TimeOnly(9, 0), new TimeOnly(13, 0)), (DayOfWeek.Thursday, new TimeOnly(15, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Friday, new TimeOnly(9, 0), new TimeOnly(13, 0)), (DayOfWeek.Friday, new TimeOnly(15, 0), new TimeOnly(18, 0)),
        ]),
        // Solo lunes, miércoles y viernes.
        new("quintero", ["Cardiología"], [
            (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(14, 0)),
            (DayOfWeek.Wednesday, new TimeOnly(10, 0), new TimeOnly(14, 0)),
            (DayOfWeek.Friday, new TimeOnly(10, 0), new TimeOnly(14, 0)),
        ]),
        new("ortega", ["Pediatría"], [
            (DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
            (DayOfWeek.Tuesday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
            (DayOfWeek.Wednesday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
            (DayOfWeek.Thursday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
            (DayOfWeek.Friday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
        ]),
        // Martes y jueves por la tarde, y los sábados por la mañana.
        new("beltran", ["Traumatología"], [
            (DayOfWeek.Tuesday, new TimeOnly(12, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Thursday, new TimeOnly(12, 0), new TimeOnly(18, 0)),
            (DayOfWeek.Saturday, new TimeOnly(9, 0), new TimeOnly(13, 0)),
        ]),
    ];

    /// <summary>Crea las especialidades y los médicos que falten. Devuelve los médicos por su clave ("salazar", "quintero"...).</summary>
    public static async Task<Dictionary<string, Medico>> CargarMedicosAsync(
        AppDbContext db,
        IReadOnlyDictionary<string, ApplicationUser> usuarios,
        ResumenDeDemostracion resumen,
        CancellationToken cancellationToken)
    {
        var especialidades = new Dictionary<string, Especialidad>();
        foreach (var (nombre, activa) in Especialidades)
        {
            var nombreBuscado = nombre;
            var especialidad = await db.Especialidades.FirstOrDefaultAsync(e => e.Nombre == nombreBuscado, cancellationToken);

            if (especialidad is null)
            {
                especialidad = new Especialidad { Nombre = nombre, Activa = activa };
                db.Especialidades.Add(especialidad);
                resumen.Especialidades++;
            }

            especialidades[nombre] = especialidad;
        }

        await db.SaveChangesAsync(cancellationToken);

        var medicos = new Dictionary<string, Medico>();
        foreach (var demo in Medicos)
        {
            var usuarioId = usuarios[demo.Clave].Id;
            var medico = await db.Medicos.FirstOrDefaultAsync(m => m.UsuarioId == usuarioId, cancellationToken);

            if (medico is null)
            {
                medico = new Medico { UsuarioId = usuarioId, Activo = true };

                foreach (var nombre in demo.Especialidades)
                {
                    medico.Especialidades.Add(new MedicoEspecialidad { Especialidad = especialidades[nombre] });
                }

                foreach (var (dia, inicio, fin) in demo.Bloques)
                {
                    medico.Horarios.Add(new HorarioMedico { DiaSemana = dia, HoraInicio = inicio, HoraFin = fin });
                }

                db.Medicos.Add(medico);
                resumen.Medicos++;
            }

            medicos[demo.Clave] = medico;
        }

        await db.SaveChangesAsync(cancellationToken);
        return medicos;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Pacientes
    // ---------------------------------------------------------------------------------------------------------------------

    private sealed record PacienteDemo(
        string Nombre, string Apellidos, DateOnly Nacimiento, string Telefono, string? Correo = null, bool Activo = true);

    // El orden importa: las citas y las hospitalizaciones se refieren a los pacientes por su posición en esta lista.
    private static readonly PacienteDemo[] Pacientes =
    [
        /* 0 */ new("Ana Sofía", "Ramírez Torres", new DateOnly(1989, 3, 14), "662 555 0101", "ana.ramirez@correo.test"),
        /* 1 */ new("José Luis", "Hernández Vega", new DateOnly(1961, 7, 2), "662 555 0102"),
        /* 2 */ new("María Fernanda", "Gutiérrez Lara", new DateOnly(1994, 11, 23), "662 555 0103", "mafer.gutierrez@correo.test"),
        /* 3 */ new("Mateo Alejandro", "Soto Mendívil", new DateOnly(2018, 5, 9), "662 555 0104"),
        /* 4 */ new("Valentina", "Ríos Carrillo", new DateOnly(2021, 9, 30), "(662) 555-0105"),
        /* 5 */ new("Carlos Eduardo", "Duarte Ibarra", new DateOnly(1975, 1, 18), "662 555 0106", "carlos.duarte@correo.test"),
        /* 6 */ new("Guadalupe", "Navarro Félix", new DateOnly(1952, 12, 5), "662 555 0107"),
        /* 7 */ new("Roberto", "Camacho Salido", new DateOnly(1983, 6, 27), "662 555 0108"),
        /* 8 */ new("Luz María", "Valenzuela Cota", new DateOnly(1968, 8, 15), "662 555 0109", "luzma.valenzuela@correo.test"),
        /* 9 */ new("Diego Armando", "Franco Lizárraga", new DateOnly(2001, 2, 11), "+52 662 555 0110"),
        /* 10 */ new("Patricia Elena", "Moreno Acuña", new DateOnly(1979, 10, 3), "662 555 0111"),
        /* 11 */ new("Fernando", "Olivas Bórquez", new DateOnly(1990, 4, 21), "662 555 0112", "fer.olivas@correo.test"),
        /* 12 */ new("Sofía Isabel", "Cázares Peña", new DateOnly(2015, 12, 12), "662 555 0113"),
        /* 13 */ new("Héctor Manuel", "Ayala Robles", new DateOnly(1947, 9, 9), "662 555 0114"),
        /* 14 */ new("Daniela", "Montaño Ruiz", new DateOnly(1998, 7, 19), "662 555 0115", "dani.montano@correo.test"),
        /* 15 */ new("Jesús Antonio", "Ortiz Valdez", new DateOnly(1986, 3, 30), "662 555 0116"),
        // Dos homónimos con distinta fecha de nacimiento (permitido, decisión del 9 de noviembre): se distinguen por teléfono y fecha.
        /* 16 */ new("Juan", "Pérez López", new DateOnly(1980, 5, 5), "662 555 0117"),
        /* 17 */ new("Juan", "Pérez López", new DateOnly(1992, 9, 17), "662 555 0118", "juan.perez92@correo.test"),
        /* 18 */ new("Alma Rosa", "Escalante Tapia", new DateOnly(1972, 11, 1), "662 555 0119"),
        // Dado de baja, para ver el filtro "incluir dados de baja". Solo tiene historia (una cita atendida y una hospitalización).
        /* 19 */ new("Ernesto", "Barrera Quiroz", new DateOnly(1958, 2, 26), "662 555 0120", Activo: false),
    ];

    public sealed record PacientesCargados(Paciente[] Lista, bool SeCrearonNuevos);

    /// <summary>Busca cada paciente de demostración por nombre, apellidos y fecha de nacimiento, y crea los que falten.</summary>
    public static async Task<PacientesCargados> CargarPacientesAsync(
        AppDbContext db, ResumenDeDemostracion resumen, CancellationToken cancellationToken)
    {
        var lista = new Paciente[Pacientes.Length];
        var creados = 0;

        for (var i = 0; i < Pacientes.Length; i++)
        {
            var demo = Pacientes[i];
            var nombre = demo.Nombre;
            var apellidos = demo.Apellidos;
            var nacimiento = demo.Nacimiento;

            var paciente = await db.Pacientes.FirstOrDefaultAsync(
                p => p.Nombre == nombre && p.Apellidos == apellidos && p.FechaNacimiento == nacimiento, cancellationToken);

            if (paciente is null)
            {
                paciente = new Paciente
                {
                    Nombre = demo.Nombre,
                    Apellidos = demo.Apellidos,
                    FechaNacimiento = demo.Nacimiento,
                    Telefono = demo.Telefono,
                    Correo = demo.Correo,
                    Activo = demo.Activo,
                };
                db.Pacientes.Add(paciente);
                creados++;
                resumen.Pacientes++;
            }

            lista[i] = paciente;
        }

        await db.SaveChangesAsync(cancellationToken);
        return new PacientesCargados(lista, creados > 0);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Citas, consultas y avisos
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Una cita de demostración. <c>Dia</c> es "el n-ésimo día en que ese médico trabaja": 1 = el próximo, -1 = el último que ya pasó
    /// (nunca 0). <c>Hueco</c> es la posición de la media hora dentro de ese día (0 = la primera del primer bloque). Así las citas
    /// siempre caen dentro del horario del médico, sea cual sea el día en que se cargue.
    /// </summary>
    private sealed record CitaDemo(
        int Paciente,
        string Medico,
        int Dia,
        int Hueco,
        EstadoCita Estado,
        string? Notas = null,
        string[]? Diagnosticos = null,
        bool AvisoLeido = false);

    private static readonly CitaDemo[] Citas =
    [
        // --- Ya atendidas (con su consulta) ---
        new(0, "salazar", -1, 0, EstadoCita.Atendida,
            "Cuadro de tres días de evolución con congestión nasal, tos seca y malestar general. Sin fiebre durante la consulta. " +
            "Se indica hidratación abundante, reposo y paracetamol cada 8 horas si hay molestia. Se explican datos de alarma.",
            ["Infección respiratoria aguda"]),
        new(1, "salazar", -1, 2, EstadoCita.Atendida,
            "Acude a control. Refiere dolor de cabeza ocasional por las mañanas. Presión arterial 150/95. Se ajusta el tratamiento " +
            "y se pide medir la presión en casa durante una semana.",
            ["Hipertensión arterial"]),
        new(5, "salazar", -2, 1, EstadoCita.Atendida,
            "Dolor lumbar de dos semanas después de cargar peso. Sin irradiación ni pérdida de fuerza. Se indica antiinflamatorio, " +
            "calor local y ejercicios de estiramiento.",
            ["Lumbalgia mecánica"]),
        new(3, "ortega", -1, 0, EstadoCita.Atendida,
            "Dolor de garganta y fiebre de 38 °C desde ayer. Amígdalas inflamadas con exudado. Se inicia tratamiento y se cita a revisión " +
            "si no mejora en 72 horas.",
            ["Faringoamigdalitis aguda"]),
        new(4, "ortega", -2, 2, EstadoCita.Atendida,
            "Control de niño sano. Peso y talla dentro de lo esperado para su edad. Esquema de vacunación al corriente. " +
            "Se orienta a la familia sobre alimentación y sueño.",
            ["Control de niño sano"]),
        new(6, "quintero", -1, 0, EstadoCita.Atendida,
            "Seguimiento de insuficiencia cardiaca. Sin disnea en reposo, con edema leve en tobillos. Se mantiene el tratamiento " +
            "y se insiste en reducir la sal.",
            ["Insuficiencia cardiaca compensada", "Hipertensión arterial"]),
        new(13, "quintero", -2, 1, EstadoCita.Atendida,
            "Palpitaciones ocasionales. Electrocardiograma con ritmo irregular. Se continúa anticoagulación y se solicitan estudios " +
            "de control.",
            ["Fibrilación auricular crónica"]),
        new(7, "beltran", -1, 0, EstadoCita.Atendida,
            "Torcedura de tobillo derecho jugando futbol hace cuatro días. Inflamación y dolor al apoyar. Sin deformidad. " +
            "Se coloca vendaje, se indica reposo relativo, hielo y antiinflamatorio.",
            ["Esguince de tobillo grado II"]),
        new(15, "beltran", -2, 2, EstadoCita.Atendida,
            "Dolor de rodilla al subir escaleras desde hace meses. Crepitación al movimiento. Se indica fisioterapia y control de peso.",
            ["Gonartrosis"]),
        new(19, "salazar", -3, 1, EstadoCita.Atendida,
            "Revisión general por solicitud del paciente. Signos vitales normales. Se recomiendan estudios de laboratorio de rutina.",
            ["Chequeo general"]),

        // --- Canceladas (su horario queda libre) ---
        new(8, "salazar", -3, 3, EstadoCita.Cancelada),
        new(9, "ortega", -3, 1, EstadoCita.Cancelada),
        new(18, "salazar", 1, 5, EstadoCita.Cancelada, AvisoLeido: true),

        // --- Programadas para los próximos días hábiles de cada médico ---
        new(10, "salazar", 1, 0, EstadoCita.Programada, AvisoLeido: true),
        new(11, "salazar", 1, 1, EstadoCita.Programada),
        new(14, "salazar", 2, 8, EstadoCita.Programada), // la primera media hora de la tarde
        new(16, "salazar", 3, 2, EstadoCita.Programada), // los dos homónimos, uno tras otro
        new(17, "salazar", 3, 3, EstadoCita.Programada),
        new(12, "ortega", 1, 1, EstadoCita.Programada, AvisoLeido: true),
        new(4, "ortega", 2, 3, EstadoCita.Programada),
        new(3, "ortega", 3, 0, EstadoCita.Programada),
        new(2, "quintero", 1, 0, EstadoCita.Programada),
        new(6, "quintero", 2, 2, EstadoCita.Programada),
        new(5, "beltran", 1, 1, EstadoCita.Programada),
        new(15, "beltran", 2, 0, EstadoCita.Programada),
    ];

    public static async Task CargarCitasAsync(
        AppDbContext db,
        DateTime ahora,
        ApplicationUser recepcion,
        Paciente[] pacientes,
        IReadOnlyDictionary<string, Medico> medicos,
        ResumenDeDemostracion resumen,
        CancellationToken cancellationToken)
    {
        var hoy = DateOnly.FromDateTime(ahora);
        var idsDeMedicos = medicos.Values.Select(m => m.Id).ToList();
        var horarios = await db.HorariosMedico.AsNoTracking()
            .Where(h => idsDeMedicos.Contains(h.MedicoId))
            .ToListAsync(cancellationToken);

        var ocupadas = new HashSet<(int MedicoId, DateTime Inicio)>();
        var creadas = new List<(Cita Cita, CitaDemo Demo)>();

        foreach (var demo in Citas)
        {
            var medico = medicos[demo.Medico];
            var bloques = horarios.Where(h => h.MedicoId == medico.Id).ToList();

            var dia = DiaDeTrabajo(bloques, hoy, demo.Dia, demo.Medico);
            var inicio = HoraDelHueco(bloques, dia, demo.Hueco, demo.Medico);

            if (!ocupadas.Add((medico.Id, inicio)))
            {
                // Es un error en esta lista, no en los datos de la persona que la carga: dos citas del mismo médico a la misma hora.
                throw new InvalidOperationException(
                    $"Los datos de demostración repiten una cita: {demo.Medico}, {inicio:dd/MM/yyyy HH:mm}.");
            }

            // Las ya atendidas se registraron días antes; las programadas se "capturaron" ayer.
            var creada = demo.Estado == EstadoCita.Programada ? ahora.AddDays(-1) : inicio.AddDays(-7);

            var cita = new Cita
            {
                PacienteId = pacientes[demo.Paciente].Id,
                MedicoId = medico.Id,
                Inicio = inicio,
                Fin = inicio.AddMinutes(30),
                Estado = demo.Estado,
                FechaCreacion = creada,
                CreadaPorId = recepcion.Id,
            };

            if (demo.Estado == EstadoCita.Atendida)
            {
                cita.Consulta = new Consulta
                {
                    Notas = demo.Notas ?? throw new InvalidOperationException("Una cita atendida de demostración necesita notas."),
                    FechaRegistro = inicio.AddMinutes(45),
                    Diagnosticos = [.. (demo.Diagnosticos ?? []).Select(d => new Diagnostico { Descripcion = d })],
                };
                resumen.Consultas++;
            }

            creadas.Add((cita, demo));
            db.Citas.Add(cita);
            resumen.Citas++;
        }

        await db.SaveChangesAsync(cancellationToken);

        // Los avisos que el médico habría recibido al programar o cancelar (RF-13). Con la misma clave que usa CitaService.
        foreach (var (cita, demo) in creadas.Where(c => c.Demo.Estado != EstadoCita.Atendida && c.Cita.Inicio > ahora))
        {
            var paciente = pacientes[demo.Paciente];
            var cuando = cita.Inicio.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            var tipo = demo.Estado == EstadoCita.Programada ? TiposNotificacion.CitaProgramada : TiposNotificacion.CitaCancelada;
            var mensaje = demo.Estado == EstadoCita.Programada
                ? $"Se programó una cita nueva: {paciente.Nombre} {paciente.Apellidos}, {cuando}."
                : $"Se canceló la cita de {paciente.Nombre} {paciente.Apellidos} del {cuando}.";

            db.Notificaciones.Add(new Notificacion
            {
                UsuarioDestinoId = medicos[demo.Medico].UsuarioId,
                Tipo = tipo,
                Mensaje = mensaje,
                Fecha = cita.FechaCreacion,
                Leida = demo.AvisoLeido,
                ClaveDeduplicacion = $"{tipo}:{cita.Id}",
                EntidadTipo = "Cita",
                EntidadId = cita.Id.ToString(CultureInfo.InvariantCulture),
            });
            resumen.Notificaciones++;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>El n-ésimo día (hacia adelante si n es positivo, hacia atrás si es negativo) en que el médico tiene algún bloque de horario.</summary>
    private static DateOnly DiaDeTrabajo(IReadOnlyList<HorarioMedico> bloques, DateOnly hoy, int n, string medico)
    {
        var paso = n > 0 ? 1 : -1;
        var faltan = Math.Abs(n);
        var dia = hoy;

        for (var i = 0; i < 120; i++)
        {
            dia = dia.AddDays(paso);

            if (bloques.Any(b => b.DiaSemana == dia.DayOfWeek) && --faltan == 0)
            {
                return dia;
            }
        }

        throw new InvalidOperationException($"El médico '{medico}' no tiene horario para ubicar sus citas de demostración.");
    }

    /// <summary>La hora de inicio de la media hora número <paramref name="hueco"/> del día, contando a lo largo de todos sus bloques.</summary>
    private static DateTime HoraDelHueco(IReadOnlyList<HorarioMedico> bloques, DateOnly dia, int hueco, string medico)
    {
        var restante = hueco;

        foreach (var bloque in bloques.Where(b => b.DiaSemana == dia.DayOfWeek).OrderBy(b => b.HoraInicio))
        {
            var huecosDelBloque = (int)((bloque.HoraFin - bloque.HoraInicio).TotalMinutes / 30);

            if (restante < huecosDelBloque)
            {
                return dia.ToDateTime(bloque.HoraInicio.AddMinutes(restante * 30));
            }

            restante -= huecosDelBloque;
        }

        throw new InvalidOperationException($"El horario del médico '{medico}' el {dia:dd/MM/yyyy} no tiene el hueco {hueco}.");
    }
}
