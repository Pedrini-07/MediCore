using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;

namespace MediCore.Web.Services.Hospitalizaciones;

/// <summary>El paciente que ocupa una cama en este momento.</summary>
public record PacienteEnCama(int HospitalizacionId, int PacienteId, string Paciente, DateTime FechaIngreso);

/// <summary>Una cama del tablero. <see cref="Paciente"/> solo viene cuando la cama está ocupada.</summary>
public record CamaDelTablero(int Id, string Codigo, EstadoDeCama Estado, PacienteEnCama? Paciente);

public record HabitacionDelTablero(int Id, string Codigo, TipoHabitacion Tipo, bool Activa, IReadOnlyList<CamaDelTablero> Camas)
{
    public string TipoTexto => TiposDeHabitacion.Nombre(Tipo);
}

/// <summary>
/// Cuántas camas hay y cómo están (RF-21). Las cuatro cifras de abajo siempre cuadran: <c>Total = Libres + Ocupadas + FueraDeServicio</c> y
/// <c>EnServicio = Libres + Ocupadas</c>. El porcentaje se calcula sobre las camas EN SERVICIO (decisión T-36): una cama fuera de servicio
/// no se puede usar, así que no cuenta como disponible.
/// </summary>
public record OcupacionDeCamas(int Total, int EnServicio, int Ocupadas, int Libres, int FueraDeServicio)
{
    /// <summary>Ocupadas entre camas en servicio, de 0 a 100 con un decimal. Es 0 cuando no hay camas en servicio.</summary>
    public decimal Porcentaje => EnServicio == 0 ? 0m : Math.Round(Ocupadas * 100m / EnServicio, 1, MidpointRounding.AwayFromZero);

    /// <summary>Cuenta las camas según su estado. Es la única forma de armar este resumen, para que el tablero y el dashboard coincidan.</summary>
    public static OcupacionDeCamas Desde(IEnumerable<EstadoDeCama> estados)
    {
        var lista = estados.ToList();
        var ocupadas = lista.Count(e => e == EstadoDeCama.Ocupada);
        var libres = lista.Count(e => e == EstadoDeCama.Libre);
        var fuera = lista.Count(e => e == EstadoDeCama.FueraDeServicio);

        return new OcupacionDeCamas(lista.Count, libres + ocupadas, ocupadas, libres, fuera);
    }
}

/// <summary>Todas las camas agrupadas por habitación, con la ocupación de conjunto. Solo salen habitaciones que tienen camas.</summary>
public record TableroDeCamas(OcupacionDeCamas Ocupacion, IReadOnlyList<HabitacionDelTablero> Habitaciones);

/// <summary>La cama elegida en la primera pantalla de un ingreso, con el motivo si ya no se puede usar.</summary>
public record CamaParaIngresar(int Id, string Nombre, string HabitacionCodigo, TipoHabitacion Tipo, EstadoDeCama Estado)
{
    public string TipoTexto => TiposDeHabitacion.Nombre(Tipo);

    public bool SePuedeIngresar => Estado == EstadoDeCama.Libre;

    public string? MotivoNoDisponible => Estado switch
    {
        EstadoDeCama.Ocupada => $"La cama {Nombre} ya está ocupada por otro paciente.",
        EstadoDeCama.FueraDeServicio => $"La cama {Nombre} está fuera de servicio.",
        _ => null,
    };
}

/// <summary>Una hospitalización, para la pantalla de confirmación del egreso.</summary>
public record DetalleDeHospitalizacion(
    int Id, int CamaId, string CamaNombre, int PacienteId, string Paciente, DateTime FechaIngreso, DateTime? FechaEgreso)
{
    /// <summary>Sigue hospitalizado: todavía no tiene egreso.</summary>
    public bool Activa => FechaEgreso is null;
}

public record NuevoIngreso(int PacienteId, int CamaId);

/// <summary>
/// Hospitalización: tablero de camas, ingresos y egresos (RF-18, RF-19, RF-20, RF-21, CU-07, CU-08, RN-03). Los ingresos y egresos
/// se auditan (RF-34) y van en una transacción junto con su registro (RNF-05).
/// </summary>
public interface IHospitalizacionService
{
    /// <summary>El tablero de camas (RF-21): cada cama libre, ocupada (con su paciente) o fuera de servicio, y el porcentaje de ocupación.</summary>
    Task<TableroDeCamas> ObtenerTableroAsync(CancellationToken cancellationToken = default);

    /// <summary>Solo las cifras de ocupación, sin el detalle. Es lo que usará el dashboard (RF-32).</summary>
    Task<OcupacionDeCamas> ObtenerOcupacionAsync(CancellationToken cancellationToken = default);

    /// <summary>Datos de una cama y si se le puede ingresar a alguien; nulo si la cama no existe.</summary>
    Task<CamaParaIngresar?> ObtenerCamaParaIngresarAsync(int camaId, CancellationToken cancellationToken = default);

    Task<DetalleDeHospitalizacion?> ObtenerAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ingresa a un paciente en una cama (RF-18). Se rechaza si el paciente no existe o está de baja, si la cama no existe o está fuera
    /// de servicio, si la cama ya tiene una hospitalización activa (RN-03, RF-19) o si el paciente ya está hospitalizado en otra cama.
    /// La fecha de ingreso es la del momento en que se registra.
    /// </summary>
    Task<Resultado> IngresarAsync(NuevoIngreso datos, string actorId);

    /// <summary>
    /// Registra el egreso (RF-20, CU-08): cierra la hospitalización con la hora actual y, como la ocupación se calcula, la cama queda libre
    /// en la misma operación. Se rechaza si el egreso ya estaba registrado.
    /// </summary>
    Task<Resultado> EgresarAsync(int hospitalizacionId, string actorId);
}
