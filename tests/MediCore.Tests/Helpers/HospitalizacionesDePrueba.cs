using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Habitaciones;
using Microsoft.Extensions.DependencyInjection;

namespace MediCore.Tests.Helpers;

/// <summary>Una cama creada para una prueba. <see cref="Nombre"/> es como se ve en pantalla ("H1a2b3c4d-A").</summary>
public sealed record CamaDePrueba(int Id, string Codigo, string Nombre);

public sealed record HabitacionDePrueba(int Id, string Codigo, IReadOnlyList<CamaDePrueba> Camas)
{
    /// <summary>La primera cama, para las pruebas que solo necesitan una.</summary>
    public CamaDePrueba Cama => Camas[0];
}

/// <summary>
/// Prepara habitaciones, camas y hospitalizaciones escribiendo directo en la base de datos (sin pasar por los servicios), para que cada
/// prueba parta de la situación que necesita sin depender de las reglas que se están probando.
/// </summary>
public static class HospitalizacionesDePrueba
{
    /// <summary>Un código distinto en cada llamada ("H" y 8 caracteres): cabe en los 20 del código y permite buscar solo lo de una prueba.</summary>
    public static string CodigoUnico() => $"H{Guid.NewGuid():N}"[..9];

    /// <summary>Para pruebas de servicios, que usan la base de datos temporal directamente (sin arrancar la aplicación).</summary>
    public static async Task<HabitacionDePrueba> CrearHabitacionAsync(
        TestDatabase db,
        string? codigo = null,
        TipoHabitacion tipo = TipoHabitacion.General,
        bool activa = true,
        string[]? camas = null,
        bool camasEnServicio = true)
    {
        await using var contexto = db.CrearContexto();
        return await GuardarHabitacionAsync(contexto, codigo, tipo, activa, camas, camasEnServicio);
    }

    /// <summary>Para pruebas por HTTP, que ya tienen la aplicación arrancada (<c>fabrica.Services</c>).</summary>
    public static async Task<HabitacionDePrueba> CrearHabitacionAsync(
        IServiceProvider servicios,
        string? codigo = null,
        TipoHabitacion tipo = TipoHabitacion.General,
        bool activa = true,
        string[]? camas = null,
        bool camasEnServicio = true)
    {
        using var alcance = servicios.CreateScope();
        var contexto = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        return await GuardarHabitacionAsync(contexto, codigo, tipo, activa, camas, camasEnServicio);
    }

    /// <summary>
    /// Inserta una hospitalización tal cual, sin validar nada (para preparar situaciones que el servicio no permitiría).
    /// Sin <paramref name="egreso"/> queda activa.
    /// </summary>
    public static async Task<Hospitalizacion> HospitalizarAsync(
        TestDatabase db, int pacienteId, int camaId, DateTime ingreso, DateTime? egreso = null)
    {
        await using var contexto = db.CrearContexto();
        return await GuardarHospitalizacionAsync(contexto, pacienteId, camaId, ingreso, egreso);
    }

    public static async Task<Hospitalizacion> HospitalizarAsync(
        IServiceProvider servicios, int pacienteId, int camaId, DateTime ingreso, DateTime? egreso = null)
    {
        using var alcance = servicios.CreateScope();
        var contexto = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        return await GuardarHospitalizacionAsync(contexto, pacienteId, camaId, ingreso, egreso);
    }

    private static async Task<HabitacionDePrueba> GuardarHabitacionAsync(
        AppDbContext contexto, string? codigo, TipoHabitacion tipo, bool activa, string[]? camas, bool camasEnServicio)
    {
        var habitacion = new Habitacion
        {
            Codigo = codigo ?? CodigoUnico(),
            Tipo = tipo,
            Activa = activa,
            Camas = (camas ?? new[] { "A" }).Select(c => new Cama { Codigo = c, Activa = camasEnServicio }).ToList(),
        };
        contexto.Habitaciones.Add(habitacion);
        await contexto.SaveChangesAsync();

        return new HabitacionDePrueba(
            habitacion.Id,
            habitacion.Codigo,
            habitacion.Camas.Select(c => new CamaDePrueba(c.Id, c.Codigo, DescripcionDeCama.Nombre(habitacion.Codigo, c.Codigo))).ToList());
    }

    private static async Task<Hospitalizacion> GuardarHospitalizacionAsync(
        AppDbContext contexto, int pacienteId, int camaId, DateTime ingreso, DateTime? egreso)
    {
        var hospitalizacion = new Hospitalizacion
        {
            PacienteId = pacienteId,
            CamaId = camaId,
            FechaIngreso = ingreso,
            FechaEgreso = egreso,
        };
        contexto.Hospitalizaciones.Add(hospitalizacion);
        await contexto.SaveChangesAsync();
        return hospitalizacion;
    }
}
