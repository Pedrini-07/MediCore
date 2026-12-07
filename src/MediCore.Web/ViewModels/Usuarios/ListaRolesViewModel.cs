using MediCore.Web.Services.Usuarios;

namespace MediCore.Web.ViewModels.Usuarios;

/// <summary>La pantalla de roles: todos los roles y, arriba, el texto para agregar uno personalizado.</summary>
public class ListaRolesViewModel
{
    public required IReadOnlyList<RolResumen> Roles { get; init; }

    public int RolesPersonalizados => Roles.Count(r => !r.EsDelSistema);
}
