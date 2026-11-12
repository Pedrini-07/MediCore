using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Medicos;

namespace MediCore.Web.ViewModels.Citas;

/// <summary>Lo que necesita la pantalla del calendario: el médico y el día elegidos, y los huecos de ese día.</summary>
public class CalendarioViewModel
{
    /// <summary>Los médicos que se pueden elegir. Vacía para el rol Médico, que solo ve su propia agenda.</summary>
    public IReadOnlyList<MedicoResumen> Medicos { get; init; } = [];

    /// <summary>El médico cuya agenda se muestra; nulo si no hay ninguno (nadie registrado o el usuario médico sin perfil).</summary>
    public MedicoResumen? Medico { get; init; }

    public required DateOnly Fecha { get; init; }

    public required DateOnly Hoy { get; init; }

    public IReadOnlyList<HuecoDeAgenda> Huecos { get; init; } = [];

    /// <summary>Solo Recepción programa citas.</summary>
    public bool PuedeProgramar { get; init; }

    /// <summary>Solo el Médico registra consultas (y abre las ya registradas) desde su agenda.</summary>
    public bool PuedeAtender { get; init; }

    /// <summary>Administrador y Recepción eligen médico; un Médico siempre ve el suyo.</summary>
    public bool PuedeElegirMedico { get; init; }

    /// <summary>Una persona con rol Médico cuyo usuario todavía no tiene perfil de médico.</summary>
    public bool SinPerfilDeMedico { get; init; }
}
