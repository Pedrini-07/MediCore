using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

public class HomeController : Controller
{
    // Sin atributos: la política global (Program.cs) ya exige haber iniciado sesión.
    public IActionResult Index() => View();

    // La pantalla de error debe poder mostrarse aunque no haya sesión.
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();
}
