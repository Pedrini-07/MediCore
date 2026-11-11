using MediCore.Web.Services.Catalogos;

namespace MediCore.Web.ViewModels.Medicos;

/// <summary>Datos de la lista de casillas de especialidades que comparten "Registrar médico" y "Editar médico".</summary>
public record SelectorEspecialidadesViewModel(
    IReadOnlyList<EspecialidadResumen> Opciones,
    IReadOnlyCollection<int> Seleccionadas);
