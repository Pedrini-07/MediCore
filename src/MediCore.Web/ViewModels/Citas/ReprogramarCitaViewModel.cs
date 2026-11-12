using MediCore.Web.Services.Citas;

namespace MediCore.Web.ViewModels.Citas;

/// <summary>Pantalla de reprogramar: la cita que se mueve y el calendario del mismo médico en el día que se está mirando.</summary>
public class ReprogramarCitaViewModel
{
    public required DetalleDeCita Cita { get; init; }

    /// <summary>El día cuyo calendario se muestra (por omisión, el día en que está la cita).</summary>
    public required DateOnly Fecha { get; init; }

    public required DateOnly Hoy { get; init; }

    public IReadOnlyList<HuecoDeAgenda> Huecos { get; init; } = [];

    /// <summary>Falso si el médico ya no puede recibir citas (de baja o con la cuenta desactivada): se muestra el calendario pero sin elegir hora.</summary>
    public bool MedicoDisponible { get; init; }
}
