using MediCore.Web.Domain.Entities;

namespace MediCore.Web.Services.Habitaciones;

/// <summary>
/// Cómo está una cama en este momento. NO se guarda: se calcula (decisión T-36). Una cama con un paciente hospitalizado es
/// <see cref="Ocupada"/>; si no, depende de si está en servicio.
/// </summary>
public enum EstadoDeCama
{
    Libre = 1,
    Ocupada = 2,
    FueraDeServicio = 3,
}

/// <summary>Los textos y las reglas de lectura que comparten las pantallas y los servicios de habitaciones y hospitalización.</summary>
public static class DescripcionDeCama
{
    /// <summary>El nombre completo de una cama: código de la habitación y código de la cama, por ejemplo "101-A".</summary>
    public static string Nombre(string habitacionCodigo, string camaCodigo) => $"{habitacionCodigo}-{camaCodigo}";

    /// <summary>
    /// El estado de una cama. <paramref name="enServicio"/> es "la cama está activa Y su habitación también": una habitación dada de
    /// baja deja todas sus camas fuera de servicio. Si hay un paciente en la cama, siempre se ve como ocupada.
    /// </summary>
    public static EstadoDeCama Estado(bool ocupada, bool enServicio) =>
        ocupada ? EstadoDeCama.Ocupada : enServicio ? EstadoDeCama.Libre : EstadoDeCama.FueraDeServicio;

    public static string Etiqueta(EstadoDeCama estado) => estado switch
    {
        EstadoDeCama.Libre => "Libre",
        EstadoDeCama.Ocupada => "Ocupada",
        _ => "Fuera de servicio",
    };
}

/// <summary>Los tipos de habitación y cómo se escriben en pantalla.</summary>
public static class TiposDeHabitacion
{
    /// <summary>Todos los tipos, en el orden en que se ofrecen en las listas desplegables.</summary>
    public static IReadOnlyList<TipoHabitacion> Todos { get; } =
        [TipoHabitacion.General, TipoHabitacion.Individual, TipoHabitacion.CuidadosIntensivos];

    public static string Nombre(TipoHabitacion tipo) => tipo switch
    {
        TipoHabitacion.General => "General",
        TipoHabitacion.Individual => "Individual",
        TipoHabitacion.CuidadosIntensivos => "Cuidados intensivos",
        _ => tipo.ToString(),
    };
}
