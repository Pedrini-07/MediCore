using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Usuarios;

public class UsuarioService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    IAuditService auditoria) : IUsuarioService
{
    private const int LongitudMaximaCorreo = 256;
    private const string MensajeNoExiste = "El usuario no existe.";

    public async Task<Paginado<UsuarioResumen>> ListarAsync(
        string? busqueda, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Users.AsNoTracking();

        var texto = Texto.Normalizar(busqueda);
        if (texto.Length > 0)
        {
            consulta = consulta.Where(u => u.NombreCompleto.Contains(texto) || u.Email!.Contains(texto));
        }

        var filas = await consulta
            .OrderBy(u => u.NombreCompleto)
            .ThenBy(u => u.Email)
            .Select(u => new { u.Id, u.NombreCompleto, u.Email, u.Activo })
            .PaginarAsync(pagina, cancellationToken: cancellationToken);

        // El rol se consulta aparte, solo para los usuarios de esta página (una consulta más, pero sencilla de entender).
        var ids = filas.Elementos.Select(f => f.Id).ToList();
        var roles = await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where ids.Contains(ur.UserId)
                select new { ur.UserId, Rol = r.Name })
            .ToListAsync(cancellationToken);

        return filas.Convertir(f => new UsuarioResumen(
            f.Id,
            f.NombreCompleto,
            f.Email ?? string.Empty,
            roles.FirstOrDefault(r => r.UserId == f.Id)?.Rol ?? string.Empty,
            f.Activo));
    }

    public async Task<UsuarioResumen?> ObtenerAsync(string? id)
    {
        var usuario = await BuscarAsync(id);
        if (usuario is null)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(usuario);
        return new UsuarioResumen(
            usuario.Id,
            usuario.NombreCompleto,
            usuario.Email ?? string.Empty,
            roles.FirstOrDefault() ?? string.Empty,
            usuario.Activo);
    }

    public async Task<Resultado> CrearAsync(NuevoUsuario datos, string actorId)
    {
        var nombre = Texto.Normalizar(datos.NombreCompleto);
        var correo = (datos.Correo ?? string.Empty).Trim();

        var rol = await BuscarRolAsync(datos.Rol);
        var error = ValidarNombre(nombre) ?? ValidarCorreo(correo) ?? (rol is null ? MensajeRolInvalido : null);
        if (error is null && string.IsNullOrEmpty(datos.Contrasena))
        {
            error = "Ingresa la contraseña inicial.";
        }

        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        // Crear el usuario, asignarle el rol y auditar es una sola operación (RNF-05):
        // si algo falla a la mitad, al salir sin llamar a Commit todo se deshace.
        await using var transaccion = await db.Database.BeginTransactionAsync();

        var usuario = new ApplicationUser
        {
            UserName = correo,
            Email = correo,
            EmailConfirmed = true,
            NombreCompleto = nombre,
            Activo = true,
        };

        var creacion = await userManager.CreateAsync(usuario, datos.Contrasena);
        if (!creacion.Succeeded)
        {
            return Resultado.Falla(Describir(creacion));
        }

        var asignacion = await userManager.AddToRoleAsync(usuario, rol!);
        if (!asignacion.Succeeded)
        {
            return Resultado.Falla(Describir(asignacion));
        }

        // La contraseña nunca se escribe en la auditoría.
        await auditoria.RegistrarAsync(
            actorId, AccionesAuditoria.UsuarioCreado, "Usuario", usuario.Id, $"{correo} con rol {rol}");

        await transaccion.CommitAsync();
        return Resultado.Ok();
    }

    public async Task<Resultado> EditarAsync(EdicionUsuario datos, string actorId)
    {
        var usuario = await BuscarAsync(datos.Id);
        if (usuario is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var nombre = Texto.Normalizar(datos.NombreCompleto);
        var rol = await BuscarRolAsync(datos.Rol);
        var error = ValidarNombre(nombre) ?? (rol is null ? MensajeRolInvalido : null);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        var rolesActuales = await userManager.GetRolesAsync(usuario);
        var rolAnterior = rolesActuales.FirstOrDefault() ?? string.Empty;
        var rolCambia = rolesActuales.Count != 1 || rolAnterior != rol;

        // Con esta regla, y la de no desactivarse a uno mismo, siempre queda al menos un administrador activo.
        if (rolCambia && usuario.Id == actorId)
        {
            return Resultado.Falla("No puedes cambiar tu propio rol.");
        }

        // El perfil de médico depende del rol Médico: si se cambiara, quedaría un médico atendiendo con otro rol.
        if (rolCambia && await db.Medicos.AnyAsync(m => m.UsuarioId == usuario.Id))
        {
            return Resultado.Falla(
                "Este usuario está vinculado a un médico, así que no se puede cambiar su rol. " +
                "Si ya no debe atender, desactiva su cuenta.");
        }

        await using var transaccion = await db.Database.BeginTransactionAsync();

        usuario.NombreCompleto = nombre;
        var actualizacion = await userManager.UpdateAsync(usuario);
        if (!actualizacion.Succeeded)
        {
            return Resultado.Falla(Describir(actualizacion));
        }

        if (rolCambia)
        {
            if (rolesActuales.Count > 0)
            {
                var quitar = await userManager.RemoveFromRolesAsync(usuario, rolesActuales);
                if (!quitar.Succeeded)
                {
                    return Resultado.Falla(Describir(quitar));
                }
            }

            var agregar = await userManager.AddToRoleAsync(usuario, rol!);
            if (!agregar.Succeeded)
            {
                return Resultado.Falla(Describir(agregar));
            }

            await auditoria.RegistrarAsync(
                actorId,
                AccionesAuditoria.UsuarioRolCambiado,
                "Usuario",
                usuario.Id,
                $"{usuario.Email}: de {rolAnterior} a {rol}");
        }

        await transaccion.CommitAsync();
        return Resultado.Ok();
    }

    public async Task<Resultado> CambiarEstadoAsync(string? id, bool activo, string actorId)
    {
        if (!activo && id == actorId)
        {
            return Resultado.Falla("No puedes desactivar tu propia cuenta.");
        }

        var usuario = await BuscarAsync(id);
        if (usuario is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
        if (usuario.Activo == activo)
        {
            return Resultado.Ok();
        }

        await using var transaccion = await db.Database.BeginTransactionAsync();

        usuario.Activo = activo;
        var actualizacion = await userManager.UpdateAsync(usuario);
        if (!actualizacion.Succeeded)
        {
            return Resultado.Falla(Describir(actualizacion));
        }

        if (!activo)
        {
            // Cambiar el "sello de seguridad" invalida las sesiones ya abiertas de esta persona: en su siguiente
            // petición el sistema lo detecta (ver SecurityStampValidatorOptions en Program.cs) y la saca.
            var sello = await userManager.UpdateSecurityStampAsync(usuario);
            if (!sello.Succeeded)
            {
                return Resultado.Falla(Describir(sello));
            }
        }

        await auditoria.RegistrarAsync(
            actorId,
            activo ? AccionesAuditoria.UsuarioActivado : AccionesAuditoria.UsuarioDesactivado,
            "Usuario",
            usuario.Id,
            usuario.Email);

        await transaccion.CommitAsync();
        return Resultado.Ok();
    }

    private async Task<ApplicationUser?> BuscarAsync(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : await userManager.FindByIdAsync(id);

    private static string? ValidarNombre(string nombre)
    {
        if (nombre.Length == 0)
        {
            return "Ingresa el nombre completo.";
        }

        return nombre.Length > ApplicationUserConfiguration.LongitudMaximaNombreCompleto
            ? $"El nombre no puede pasar de {ApplicationUserConfiguration.LongitudMaximaNombreCompleto} caracteres."
            : null;
    }

    private static string? ValidarCorreo(string correo)
    {
        if (correo.Length == 0)
        {
            return "Ingresa el correo electrónico.";
        }

        // El formato y que no esté repetido los valida Identity (con mensajes en español, ver EspanolIdentityErrorDescriber).
        return correo.Length > LongitudMaximaCorreo ? "El correo electrónico es demasiado largo." : null;
    }

    private const string MensajeRolInvalido = "Selecciona un rol válido.";

    /// <summary>
    /// El nombre tal como está guardado del rol pedido, o nulo si no existe. Desde T-49 vale cualquier rol que exista (los seis del sistema
    /// y los personalizados), no solo los seis fijos del código.
    /// </summary>
    private async Task<string?> BuscarRolAsync(string? rol) =>
        string.IsNullOrWhiteSpace(rol)
            ? null
            : await db.Roles.AsNoTracking().Where(r => r.Name == rol).Select(r => r.Name).FirstOrDefaultAsync();

    // Distinct: cuando se repite el correo Identity avisa dos veces (por correo y por nombre de usuario, que es el mismo).
    private static string Describir(IdentityResult resultado) =>
        string.Join(" ", resultado.Errors.Select(e => e.Description).Distinct());
}
