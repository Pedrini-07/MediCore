using System.Reflection;
using MediCore.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// Guardián contra olvidos (RN-07). La política global ya exige iniciar sesión en cualquier ruta, pero no exige un ROL.
/// Esta prueba revisa por reflexión que cada acción de cada controlador declare qué rol(es) la pueden usar.
/// Si alguien agrega un controlador y olvida [Authorize(Roles = ...)], esta prueba falla y dice cuál es.
/// </summary>
public class ControladoresTests
{
    // Home (inicio y error) y Account (login) son los únicos que no distinguen roles a propósito.
    private static readonly Type[] ControladoresSinRol = [typeof(HomeController), typeof(AccountController)];

    private static List<Type> ControladoresConRol() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(Controller).IsAssignableFrom(t) && !t.IsAbstract && !ControladoresSinRol.Contains(t))
            .ToList();

    [Fact]
    public void Existen_controladores_que_revisar()
    {
        // Evita que el guardián "pase" por no encontrar nada que revisar.
        var nombres = ControladoresConRol().Select(t => t.Name).ToList();

        Assert.Contains(nameof(UsuariosController), nombres);
        Assert.Contains(nameof(EspecialidadesController), nombres);
        Assert.Contains(nameof(MedicosController), nombres);
        Assert.Contains(nameof(PacientesController), nombres);
        Assert.Contains(nameof(CitasController), nombres);
        Assert.Contains(nameof(ConsultasController), nombres);
        Assert.Contains(nameof(NotificacionesController), nombres);
        Assert.Contains(nameof(HabitacionesController), nombres);
        Assert.Contains(nameof(TiposHabitacionController), nombres);
        Assert.Contains(nameof(RolesController), nombres);
        Assert.Contains(nameof(HospitalizacionController), nombres);
        Assert.Contains(nameof(MedicamentosController), nombres);
        Assert.Contains(nameof(LotesController), nombres);
        Assert.Contains(nameof(AlertasController), nombres);
        Assert.Contains(nameof(DashboardController), nombres);
    }

    [Fact]
    public void Toda_accion_declara_los_roles_que_pueden_usarla_y_ninguna_es_anonima()
    {
        var problemas = new List<string>();

        foreach (var controlador in ControladoresConRol())
        {
            var anonimoEnLaClase = controlador.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
            var autorizacionDeLaClase = controlador.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();

            var acciones = controlador
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() is null);

            foreach (var accion in acciones)
            {
                var nombre = $"{controlador.Name}.{accion.Name}";
                var autorizacion = autorizacionDeLaClase.Concat(accion.GetCustomAttributes<AuthorizeAttribute>(inherit: true));

                if (anonimoEnLaClase || accion.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
                {
                    problemas.Add($"{nombre} permite el acceso anónimo.");
                }
                else if (!autorizacion.Any(a => !string.IsNullOrWhiteSpace(a.Roles) || !string.IsNullOrWhiteSpace(a.Policy)))
                {
                    problemas.Add($"{nombre} no declara [Authorize(Roles = ...)].");
                }
            }
        }

        Assert.True(problemas.Count == 0, "Acciones sin protección por rol:\n" + string.Join("\n", problemas));
    }
}
