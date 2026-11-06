using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.ViewModels.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Web.Controllers;

public class AccountController(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager,
    IAuditService auditoria) : Controller
{
    // Mismo mensaje para "correo inexistente", "usuario inactivo" y "contraseña incorrecta":
    // así no se le revela a un atacante qué correos existen en el sistema.
    private const string MensajeCredencialesInvalidas = "Correo o contraseña incorrectos.";
    private const string MensajeCuentaBloqueada =
        "La cuenta está bloqueada temporalmente por demasiados intentos fallidos. Inténtalo de nuevo en unos minutos.";

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel modelo)
    {
        if (!ModelState.IsValid)
        {
            return View(modelo);
        }

        var usuario = await userManager.FindByEmailAsync(modelo.Correo);

        if (usuario is null || !usuario.Activo)
        {
            await auditoria.RegistrarAsync(
                usuario?.Id,
                AccionesAuditoria.LoginFallido,
                "Usuario",
                usuario?.Id,
                usuario is null ? $"Correo desconocido: {modelo.Correo}" : "Usuario inactivo");

            ModelState.AddModelError(string.Empty, MensajeCredencialesInvalidas);
            return View(modelo);
        }

        // lockoutOnFailure: cada fallo suma un intento; al llegar al máximo la cuenta se bloquea (ver Program.cs).
        var resultado = await signInManager.PasswordSignInAsync(
            usuario, modelo.Contrasena, isPersistent: false, lockoutOnFailure: true);

        if (resultado.Succeeded)
        {
            return RedirigirTrasLogin(modelo.ReturnUrl);
        }

        await auditoria.RegistrarAsync(
            usuario.Id,
            AccionesAuditoria.LoginFallido,
            "Usuario",
            usuario.Id,
            resultado.IsLockedOut ? "Cuenta bloqueada por intentos fallidos" : "Contraseña incorrecta");

        ModelState.AddModelError(
            string.Empty,
            resultado.IsLockedOut ? MensajeCuentaBloqueada : MensajeCredencialesInvalidas);
        return View(modelo);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    // Se muestra cuando hay sesión pero el rol no alcanza para la función pedida (RN-07).
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private IActionResult RedirigirTrasLogin(string? returnUrl)
    {
        // Solo se acepta volver a una dirección de este mismo sitio (evita "open redirect").
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction("Index", "Home");
    }
}
