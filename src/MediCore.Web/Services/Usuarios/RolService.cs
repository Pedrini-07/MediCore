using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Comunes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Usuarios;

public class RolService(AppDbContext db, RoleManager<IdentityRole> roleManager, IAuditService auditoria) : IRolService
{
    public const int LongitudMaximaNombre = 50;

    /// <summary>
    /// Cuántos roles personalizados puede haber a la vez. El documento no fija un número: es un tope del servicio (como los diagnósticos por
    /// consulta) para que la lista de roles siempre quepa en una pantalla y no haga falta paginarla.
    /// </summary>
    public const int MaximoDeRolesPersonalizados = 20;

    private const string MensajeNoExiste = "El rol no existe.";
    private const string MensajeDuplicado = "Ya existe un rol con ese nombre (los acentos y las mayúsculas no cuentan como diferencia).";

    // Letras (con acentos), números, espacios, guion y guion bajo; debe empezar con letra o número. Sin comas: las comas separan
    // roles en los atributos de autorización y en el texto de la cookie.
    private static readonly Regex NombreValido = new(@"^[\p{L}\p{N}][\p{L}\p{N} _-]*$", RegexOptions.Compiled);

    public async Task<IReadOnlyList<RolResumen>> ListarAsync(CancellationToken cancellationToken = default)
    {
        var filas = await db.Roles
            .AsNoTracking()
            .Select(r => new { r.Id, Nombre = r.Name!, Usuarios = db.UserRoles.Count(ur => ur.RoleId == r.Id) })
            .ToListAsync(cancellationToken);

        return filas
            .Select(f => new RolResumen(f.Id, f.Nombre, EsDelSistema(f.Nombre), f.Usuarios))
            .OrderBy(r => r.EsDelSistema ? 0 : 1)
            .ThenBy(r => r.EsDelSistema ? PosicionEnElSistema(r.Nombre) : 0)
            .ThenBy(r => r.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<string>> ListarNombresAsync(CancellationToken cancellationToken = default) =>
        (await ListarAsync(cancellationToken)).Select(r => r.Nombre).ToList();

    public async Task<RolResumen?> ObtenerAsync(string? id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var fila = await db.Roles
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new { r.Id, Nombre = r.Name!, Usuarios = db.UserRoles.Count(ur => ur.RoleId == r.Id) })
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null ? null : new RolResumen(fila.Id, fila.Nombre, EsDelSistema(fila.Nombre), fila.Usuarios);
    }

    public async Task<Resultado> CrearAsync(string nombre, string actorId, CancellationToken cancellationToken = default)
    {
        var limpio = Texto.Normalizar(nombre);

        var error = ValidarNombre(limpio);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        var existentes = await db.Roles.AsNoTracking().Select(r => r.Name!).ToListAsync(cancellationToken);

        if (existentes.Any(e => Clave(e) == Clave(limpio)))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        if (existentes.Count(e => !EsDelSistema(e)) >= MaximoDeRolesPersonalizados)
        {
            return Resultado.Falla(
                $"Se alcanzó el máximo de {MaximoDeRolesPersonalizados} roles personalizados. Elimina alguno que ya no uses para poder agregar otro.");
        }

        try
        {
            // Crear el rol y auditarlo es una sola operación (RNF-05): si algo falla, no queda una sin la otra.
            await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

            var rol = new IdentityRole(limpio);
            var creacion = await roleManager.CreateAsync(rol);
            if (!creacion.Succeeded)
            {
                return Resultado.Falla(Describir(creacion));
            }

            await auditoria.RegistrarAsync(actorId, AccionesAuditoria.RolCreado, "Rol", rol.Id, limpio, cancellationToken);

            await transaccion.CommitAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsClaveDuplicada(excepcion))
        {
            // Dos administradores crearon el mismo nombre en el mismo instante: el índice único de Identity rechazó al segundo.
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeDuplicado);
        }
    }

    public async Task<Resultado> RenombrarAsync(string? id, string nombre, string actorId, CancellationToken cancellationToken = default)
    {
        var rol = await BuscarAsync(id);
        if (rol is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var anterior = rol.Name ?? string.Empty;
        if (EsDelSistema(anterior))
        {
            return Resultado.Falla(
                "Los seis roles del sistema no se pueden renombrar: los permisos de cada uno dependen de su nombre (RN-07).");
        }

        var limpio = Texto.Normalizar(nombre);

        var error = ValidarNombre(limpio);
        if (error is not null)
        {
            return Resultado.Falla(error);
        }

        // Repetir el mismo nombre no es un error, pero tampoco debe ensuciar la auditoría.
        if (string.Equals(anterior, limpio, StringComparison.Ordinal))
        {
            return Resultado.Ok();
        }

        var otros = await db.Roles.AsNoTracking().Where(r => r.Id != rol.Id).Select(r => r.Name!).ToListAsync(cancellationToken);
        if (otros.Any(o => Clave(o) == Clave(limpio)))
        {
            return Resultado.Falla(MensajeDuplicado);
        }

        try
        {
            await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

            var cambioDeNombre = await roleManager.SetRoleNameAsync(rol, limpio);
            var actualizacion = cambioDeNombre.Succeeded ? await roleManager.UpdateAsync(rol) : cambioDeNombre;
            if (!actualizacion.Succeeded)
            {
                return Resultado.Falla(Describir(actualizacion));
            }

            await auditoria.RegistrarAsync(
                actorId, AccionesAuditoria.RolRenombrado, "Rol", rol.Id, $"de {anterior} a {limpio}", cancellationToken);

            await transaccion.CommitAsync(cancellationToken);
            return Resultado.Ok();
        }
        catch (Exception excepcion) when (Concurrencia.EsClaveDuplicada(excepcion))
        {
            db.ChangeTracker.Clear();
            return Resultado.Falla(MensajeDuplicado);
        }
    }

    public async Task<Resultado> EliminarAsync(string? id, string actorId, CancellationToken cancellationToken = default)
    {
        var rol = await BuscarAsync(id);
        if (rol is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var nombre = rol.Name ?? string.Empty;
        if (EsDelSistema(nombre))
        {
            return Resultado.Falla(
                "Los seis roles del sistema no se pueden eliminar: el sistema los necesita para decidir qué puede hacer cada persona (RN-07).");
        }

        var usuarios = await db.UserRoles.CountAsync(ur => ur.RoleId == rol.Id, cancellationToken);
        if (usuarios > 0)
        {
            var cuantos = usuarios == 1 ? "1 usuario" : $"{usuarios} usuarios";
            return Resultado.Falla(
                $"No se puede eliminar el rol «{nombre}»: lo tienen {cuantos}. Cámbiales el rol primero (Usuarios, Editar).");
        }

        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        var eliminacion = await roleManager.DeleteAsync(rol);
        if (!eliminacion.Succeeded)
        {
            return Resultado.Falla(Describir(eliminacion));
        }

        await auditoria.RegistrarAsync(actorId, AccionesAuditoria.RolEliminado, "Rol", rol.Id, nombre, cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return Resultado.Ok();
    }

    private async Task<IdentityRole?> BuscarAsync(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : await roleManager.FindByIdAsync(id);

    /// <summary>¿Es uno de los seis roles de la matriz de permisos? Se compara sin distinguir mayúsculas, igual que Identity.</summary>
    private static bool EsDelSistema(string nombre) =>
        Roles.Todos.Contains(nombre, StringComparer.OrdinalIgnoreCase);

    private static int PosicionEnElSistema(string nombre)
    {
        for (var i = 0; i < Roles.Todos.Count; i++)
        {
            if (string.Equals(Roles.Todos[i], nombre, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    private static string? ValidarNombre(string nombre)
    {
        if (nombre.Length == 0)
        {
            return "Ingresa el nombre del rol.";
        }

        if (nombre.Length > LongitudMaximaNombre)
        {
            return $"El nombre no puede pasar de {LongitudMaximaNombre} caracteres.";
        }

        return NombreValido.IsMatch(nombre)
            ? null
            : "El nombre solo puede llevar letras, números, espacios, guiones y guion bajo, y debe empezar con una letra o un número.";
    }

    /// <summary>
    /// El nombre sin acentos y en mayúsculas, para comparar: «Médico», «MEDICO» y «Medico» dan la misma clave. Así nadie crea un rol
    /// personalizado que se vea igual que uno del sistema.
    /// </summary>
    private static string Clave(string nombre)
    {
        var sinAcentos = new StringBuilder();
        foreach (var caracter in nombre.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(caracter) != UnicodeCategory.NonSpacingMark)
            {
                sinAcentos.Append(caracter);
            }
        }

        return sinAcentos.ToString().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    private static string Describir(IdentityResult resultado) =>
        string.Join(" ", resultado.Errors.Select(e => e.Description).Distinct());
}
