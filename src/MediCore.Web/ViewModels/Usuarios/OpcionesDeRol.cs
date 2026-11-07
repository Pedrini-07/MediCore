using MediCore.Web.Authorization;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MediCore.Web.ViewModels.Usuarios;

public static class OpcionesDeRol
{
    /// <summary>Los seis roles para un &lt;select&gt;: el valor es el nombre guardado, el texto es el nombre con acentos.</summary>
    public static IEnumerable<SelectListItem> Todas() =>
        Roles.Todos.Select(rol => new SelectListItem(Roles.NombreVisible(rol), rol));
}
