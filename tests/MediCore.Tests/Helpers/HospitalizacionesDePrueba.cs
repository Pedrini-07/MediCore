using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Habitaciones;
using Microsoft.EntityFrameworkCore;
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
/// Los nombres de los tres tipos de habitación que crea la migración NormalizaTiposDeHabitacion (T-49). Las pruebas los usan por nombre y
/// <see cref="IdAsync(AppDbContext, string)"/> encuentra su Id (o crea el tipo si el nombre es otro).
/// </summary>
public static class TiposDePrueba
{
    public const string General = "General";
    public const string Individual = "Individual";
    public const string CuidadosIntensivos = "Cuidados intensivos";

    /// <summary>El Id del tipo con ese nombre. Si no existe, lo crea (así una prueba puede inventar un tipo propio).</summary>
    public static async Task<int> IdAsync(AppDbContext contexto, string nombre)
    {
        var id = await contexto.TiposHabitacion
            .Where(t => t.Nombre == nombre)
            .Select(t => (int?)t.Id)
            .FirstOrDefaultAsync();

        if (id is not null)
        {
            return id.Value;
        }

        var tipo = new TipoHabitacion { Nombre = nombre };
        contexto.TiposHabitacion.Add(tipo);
        await contexto.SaveChangesAsync();
        return tipo.Id;
    }

    public static async Task<int> IdAsync(TestDatabase db, string nombre)
    {
        await using var contexto = db.CrearContexto();
        return await IdAsync(contexto, nombre);
    }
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
        string tipo = TiposDePrueba.General,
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
        string tipo = TiposDePrueba.General,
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
        AppDbContext contexto, string? codigo, string tipo, bool activa, string[]? camas, bool camasEnServicio)
    {
        var habitacion = new Habitacion
        {
            Codigo = codigo ?? CodigoUnico(),
            TipoHabitacionId = await TiposDePrueba.IdAsync(contexto, tipo),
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
