namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Un tipo de habitación (RF-17), por ejemplo "General", "Individual" o "Cuidados intensivos". El documento no los define: la lista inicial
/// la aprobó Pedro el 12 de noviembre (decisión T-36) y desde la decisión T-49 es una TABLA (normalizada) que el Administrador mantiene
/// desde la pantalla de habitaciones, en lugar de una lista fija en el código.
/// No se borra: se da de baja con <see cref="Activo"/> = false. Un tipo dado de baja ya no se ofrece al crear habitaciones, pero las
/// habitaciones que ya lo tenían lo conservan.
/// </summary>
public class TipoHabitacion
{
    public int Id { get; set; }

    /// <summary>Cómo se lee en pantalla, por ejemplo "Cuidados intensivos". Único entre tipos (sin distinguir mayúsculas).</summary>
    public string Nombre { get; set; } = string.Empty;

    public bool Activo { get; set; } = true;

    public List<Habitacion> Habitaciones { get; set; } = [];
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

    /// <summary>Su tipo (tabla TiposHabitacion). Toda habitación tiene uno.</summary>
    public int TipoHabitacionId { get; set; }
    public TipoHabitacion Tipo { get; set; } = null!;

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
