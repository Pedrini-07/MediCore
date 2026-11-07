using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Usuarios;

namespace MediCore.Web.ViewModels.Usuarios;

public class ListaUsuariosViewModel
{
    public required Paginado<UsuarioResumen> Resultados { get; init; }

    public string? Busqueda { get; init; }

    /// <summary>Para no ofrecer "Desactivar" sobre la propia cuenta (la regla real está en el servicio).</summary>
    public required string UsuarioActualId { get; init; }
}
