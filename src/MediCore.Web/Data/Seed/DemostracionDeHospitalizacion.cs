using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Habitaciones con sus camas y hospitalizaciones de demostración: unas camas ocupadas, otras libres, una fuera de servicio, una
/// habitación dada de baja y algunas hospitalizaciones ya cerradas (con egreso).
/// </summary>
internal static class DemostracionDeHospitalizacion
{
    /// <summary><c>Tipo</c> es el nombre del tipo de habitación (tabla TiposHabitacion): las migraciones ya crean estos tres.</summary>
    private sealed record HabitacionDemo(string Codigo, string Tipo, bool Activa, (string Codigo, bool Activa)[] Camas);

    private static readonly HabitacionDemo[] Habitaciones =
    [
        new("101", "General", true, [("A", true), ("B", true), ("C", true)]),
        new("102", "General", true, [("A", true), ("B", false)]), // la B, fuera de servicio
        new("201", "Individual", true, [("A", true)]),
        new("202", "Individual", true, [("A", true)]),
        new("UCI-1", "Cuidados intensivos", true, [("A", true), ("B", true)]),
        new("301", "General", false, [("A", true), ("B", true)]), // habitación dada de baja
    ];

    /// <summary>
    /// <c>Cama</c> se escribe como "habitación-cama" (por ejemplo "101-A"). <c>Paciente</c> es la posición en la lista de pacientes de
    /// demostración. Un egreso en <c>null</c> es una hospitalización activa.
    /// </summary>
    private sealed record HospitalizacionDemo(string Cama, int Paciente, int IngresoHaceHoras, int? EgresoHaceHoras = null);

    private static readonly HospitalizacionDemo[] Hospitalizaciones =
    [
        // Activas: cinco camas ocupadas.
        new("101-A", 1, 50),
        new("101-C", 13, 96),
        new("201-A", 7, 30),
        new("UCI-1-A", 8, 20),
        new("102-A", 9, 6),

        // Ya cerradas: quedan como historia y la cama vuelve a estar libre.
        new("101-B", 18, 240, 170),
        new("202-A", 19, 300, 250),
        new("102-A", 5, 400, 330), // la misma cama que una activa, pero mucho antes
    ];

    /// <summary>Crea las habitaciones que falten (por código). Devuelve las camas de las que se crearon, por su nombre ("101-A").</summary>
    public static async Task<Dictionary<string, Cama>> CargarHabitacionesAsync(
        AppDbContext db, ResumenDeDemostracion resumen, CancellationToken cancellationToken)
    {
        var camas = new Dictionary<string, Cama>();
        var tipos = await ObtenerTiposAsync(db, cancellationToken);

        foreach (var demo in Habitaciones)
        {
            var codigo = demo.Codigo;
            if (await db.Habitaciones.AnyAsync(h => h.Codigo == codigo, cancellationToken))
            {
                // Ya existe una habitación con ese código (por ejemplo, una creada a mano): no se toca ni se le ponen pacientes.
                continue;
            }

            var habitacion = new Habitacion { Codigo = demo.Codigo, TipoHabitacionId = tipos[demo.Tipo], Activa = demo.Activa };
            foreach (var (codigoCama, activa) in demo.Camas)
            {
                var cama = new Cama { Codigo = codigoCama, Activa = activa };
                habitacion.Camas.Add(cama);
                camas[$"{demo.Codigo}-{codigoCama}"] = cama;
            }

            db.Habitaciones.Add(habitacion);
            resumen.Habitaciones++;
            resumen.Camas += habitacion.Camas.Count;
        }

        await db.SaveChangesAsync(cancellationToken);
        return camas;
    }

    /// <summary>
    /// Los tipos de habitación que usan las habitaciones de demostración, por nombre. Normalmente ya existen (los crea la migración);
    /// si falta alguno se crea aquí. La comparación no distingue mayúsculas, igual que el índice único de la base de datos.
    /// </summary>
    private static async Task<Dictionary<string, int>> ObtenerTiposAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var nombres = Habitaciones.Select(h => h.Tipo).Distinct().ToList();

        var tipos = await db.TiposHabitacion
            .Where(t => nombres.Contains(t.Nombre))
            .ToDictionaryAsync(t => t.Nombre, t => t.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var faltantes = nombres.Where(nombre => !tipos.ContainsKey(nombre)).ToList();
        if (faltantes.Count > 0)
        {
            var nuevos = faltantes.Select(nombre => new TipoHabitacion { Nombre = nombre }).ToList();
            db.TiposHabitacion.AddRange(nuevos);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var tipo in nuevos)
            {
                tipos[tipo.Nombre] = tipo.Id;
            }
        }

        return tipos;
    }

    public static async Task CargarHospitalizacionesAsync(
        AppDbContext db,
        DateTime ahora,
        Paciente[] pacientes,
        IReadOnlyDictionary<string, Cama> camas,
        ResumenDeDemostracion resumen,
        CancellationToken cancellationToken)
    {
        foreach (var demo in Hospitalizaciones)
        {
            if (!camas.TryGetValue(demo.Cama, out var cama))
            {
                continue; // la habitación ya existía y no se cargó con esta ejecución
            }

            db.Hospitalizaciones.Add(new Hospitalizacion
            {
                PacienteId = pacientes[demo.Paciente].Id,
                CamaId = cama.Id,
                FechaIngreso = ahora.AddHours(-demo.IngresoHaceHoras),
                FechaEgreso = demo.EgresoHaceHoras is { } horas ? ahora.AddHours(-horas) : null,
            });
            resumen.Hospitalizaciones++;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
