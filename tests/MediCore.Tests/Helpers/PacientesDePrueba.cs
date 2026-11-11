using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Helpers;

/// <summary>Utilidades para crear pacientes en las pruebas. Insertan directo en la base de datos (sin pasar por el servicio ni la auditoría).</summary>
public static class PacientesDePrueba
{
    /// <summary>
    /// Texto único para incluir en los apellidos de los pacientes de una prueba: buscándolo se encuentra solo a esos pacientes
    /// aunque la base de datos de la clase tenga datos de otras pruebas.
    /// </summary>
    public static string MarcaUnica() => Guid.NewGuid().ToString("N");

    /// <summary>Un teléfono distinto en cada llamada (9 dígitos), para buscar por teléfono sin confundirse con otras pruebas.</summary>
    public static string TelefonoUnico() => $"99{Random.Shared.Next(1_000_000, 9_999_999)}";

    public static Paciente Nuevo(
        string apellidos,
        string nombre = "Ana",
        bool activo = true,
        DateOnly? nacimiento = null,
        string telefono = "662 123 4567",
        string? correo = null) =>
        new()
        {
            Nombre = nombre,
            Apellidos = apellidos,
            FechaNacimiento = nacimiento ?? new DateOnly(1990, 5, 17),
            Telefono = telefono,
            Correo = correo,
            Activo = activo,
        };

    /// <summary>Para pruebas de servicios, que usan la base de datos temporal directamente (sin arrancar la aplicación).</summary>
    public static async Task<Paciente> CrearAsync(
        TestDatabase db,
        string apellidos,
        string nombre = "Ana",
        bool activo = true,
        DateOnly? nacimiento = null,
        string telefono = "662 123 4567",
        string? correo = null)
    {
        await using var contexto = db.CrearContexto();

        var paciente = Nuevo(apellidos, nombre, activo, nacimiento, telefono, correo);
        contexto.Pacientes.Add(paciente);
        await contexto.SaveChangesAsync();
        return paciente;
    }

    /// <summary>Para pruebas por HTTP, que ya tienen la aplicación arrancada (<c>fabrica.Services</c>).</summary>
    public static async Task<Paciente> CrearAsync(
        IServiceProvider servicios,
        string apellidos,
        string nombre = "Ana",
        bool activo = true,
        DateOnly? nacimiento = null,
        string telefono = "662 123 4567",
        string? correo = null)
    {
        using var alcance = servicios.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();

        var paciente = Nuevo(apellidos, nombre, activo, nacimiento, telefono, correo);
        db.Pacientes.Add(paciente);
        await db.SaveChangesAsync();
        return paciente;
    }
}
