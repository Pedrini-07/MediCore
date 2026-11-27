using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Consultas;

namespace MediCore.Web.ViewModels.Consultas;

/// <summary>"Mis consultas": las consultas del médico que tiene la sesión abierta, paginadas.</summary>
public class ListaConsultasViewModel
{
    public required Paginado<ResumenDeConsulta> Resultados { get; init; }

    public string? Busqueda { get; init; }
}
