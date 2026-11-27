using MediCore.Web.Domain.Entities;

namespace MediCore.Tests.Helpers;

/// <summary>Prepara usuarios que "hacen" las acciones y citas escribiendo directo en la base de datos (sin pasar por CitaService).</summary>
public static class CitasDePrueba
{
    /// <summary>
    /// Un usuario cualquiera que sirve como "quien programó la cita" (la cita y la auditoría lo guardan con una llave foránea,
    /// así que tiene que existir). No tiene contraseña: no sirve para iniciar sesión.
    /// </summary>
    public static async Task<string> CrearActorAsync(TestDatabase db)
    {
        await using var contexto = db.CrearContexto();
        var usuario = new ApplicationUser
        {
            UserName = UsuariosDePrueba.CorreoUnico(),
            NombreCompleto = "Recepción de prueba",
        };
        contexto.Users.Add(usuario);
        await contexto.SaveChangesAsync();
        return usuario.Id;
    }

    /// <summary>Inserta una cita de 30 minutos tal cual, sin validar nada (para preparar situaciones que el servicio no permitiría).</summary>
    public static async Task<Cita> CrearAsync(
        TestDatabase db,
        string actorId,
        int pacienteId,
        int medicoId,
        DateTime inicio,
        EstadoCita estado = EstadoCita.Programada)
    {
        await using var contexto = db.CrearContexto();
        var cita = Nueva(actorId, pacienteId, medicoId, inicio, estado);
        contexto.Citas.Add(cita);
        await contexto.SaveChangesAsync();
        return cita;
    }

    public static Cita Nueva(string actorId, int pacienteId, int medicoId, DateTime inicio, EstadoCita estado = EstadoCita.Programada) =>
        new()
        {
            PacienteId = pacienteId,
            MedicoId = medicoId,
            Inicio = inicio,
            Fin = inicio.AddMinutes(30),
            Estado = estado,
            FechaCreacion = new DateTime(2026, 11, 1, 8, 0, 0),
            CreadaPorId = actorId,
        };

    /// <summary>
    /// El primer día de la semana indicado que sea al menos <paramref name="diasDeMargen"/> días después de hoy (con el reloj REAL).
    /// Sirve en las pruebas por HTTP, donde la aplicación usa la hora de verdad y la cita debe quedar en el futuro.
    /// </summary>
    public static DateOnly ProximoDia(DayOfWeek dia, int diasDeMargen = 1)
    {
        var fecha = DateOnly.FromDateTime(DateTime.Now).AddDays(diasDeMargen);
        while (fecha.DayOfWeek != dia)
        {
            fecha = fecha.AddDays(1);
        }

        return fecha;
    }
}
