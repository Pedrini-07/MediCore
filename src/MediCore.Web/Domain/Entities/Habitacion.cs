namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Tipos de habitación (RF-17). El documento no los define; la lista la aprobó Pedro el 12 de noviembre (decisión T-36).
/// En la base de datos se guardan como texto ("CuidadosIntensivos"), para que se entiendan al mirar la tabla en SSMS.
/// </summary>
public enum TipoHabitacion
{
    General = 1,
    Individual = 2,
    CuidadosIntensivos = 3,
}

/// <summary>
/// Una habitación del hospital (RF-17) con una o varias camas. No se borra: se da de baja con <see cref="Activa"/> = false.
/// Una habitación dada de baja deja todas sus camas fuera de servicio.
/// </summary>
public class Habitacion
{
    public int Id { get; set; }

    /// <summary>Código que se ve en pantalla, por ejemplo "101" o "UCI-2". Único entre habitaciones.</summary>
    public string Codigo { get; set; } = string.Empty;

    public TipoHabitacion Tipo { get; set; } = TipoHabitacion.General;

    public bool Activa { get; set; } = true;

    public List<Cama> Camas { get; set; } = [];
}

/// <summary>
/// Una cama de una habitación (RF-17). No guarda si está libre u ocupada: eso se deduce de si tiene una hospitalización activa
/// (decisión T-36), así nunca queda "marcada como ocupada" cuando ya se liberó. Lo único que se guarda es si está en servicio:
/// <see cref="Activa"/> = false significa "fuera de servicio" (mantenimiento).
/// </summary>
public class Cama
{
    public int Id { get; set; }

    public int HabitacionId { get; set; }
    public Habitacion Habitacion { get; set; } = null!;

    /// <summary>Código corto dentro de la habitación, por ejemplo "A" o "1". Único dentro de su habitación; en pantalla se ve como "101-A".</summary>
    public string Codigo { get; set; } = string.Empty;

    /// <summary>False = fuera de servicio: no se le puede ingresar a nadie.</summary>
    public bool Activa { get; set; } = true;

    public List<Hospitalizacion> Hospitalizaciones { get; set; } = [];
}
