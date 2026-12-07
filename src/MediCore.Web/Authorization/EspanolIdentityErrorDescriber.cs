using Microsoft.AspNetCore.Identity;

namespace MediCore.Web.Authorization;

/// <summary>
/// Identity devuelve sus errores en inglés. Esta clase los traduce al español.
/// Se conserva el <c>Code</c> original de cada error para que el código que lo consulte siga funcionando.
/// </summary>
public class EspanolIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DefaultError() =>
        Crear(nameof(DefaultError), "Ocurrió un error inesperado.");

    public override IdentityError ConcurrencyFailure() =>
        Crear(nameof(ConcurrencyFailure), "Otra persona modificó este registro al mismo tiempo. Recarga la página e inténtalo de nuevo.");

    public override IdentityError PasswordMismatch() =>
        Crear(nameof(PasswordMismatch), "La contraseña es incorrecta.");

    public override IdentityError InvalidUserName(string? userName) =>
        Crear(nameof(InvalidUserName), "El correo electrónico contiene caracteres que no se permiten.");

    public override IdentityError InvalidRoleName(string? role) =>
        Crear(nameof(InvalidRoleName), "El nombre del rol no es válido.");

    public override IdentityError DuplicateRoleName(string role) =>
        Crear(nameof(DuplicateRoleName), "Ya existe un rol con ese nombre.");

    public override IdentityError InvalidEmail(string? email) =>
        Crear(nameof(InvalidEmail), "El correo electrónico no tiene un formato válido.");

    public override IdentityError DuplicateUserName(string userName) =>
        Crear(nameof(DuplicateUserName), "Ya existe un usuario con ese correo electrónico.");

    public override IdentityError DuplicateEmail(string email) =>
        Crear(nameof(DuplicateEmail), "Ya existe un usuario con ese correo electrónico.");

    public override IdentityError PasswordTooShort(int length) =>
        Crear(nameof(PasswordTooShort), $"La contraseña debe tener al menos {length} caracteres.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Crear(nameof(PasswordRequiresNonAlphanumeric), "La contraseña debe incluir al menos un símbolo.");

    public override IdentityError PasswordRequiresDigit() =>
        Crear(nameof(PasswordRequiresDigit), "La contraseña debe incluir al menos un número.");

    public override IdentityError PasswordRequiresLower() =>
        Crear(nameof(PasswordRequiresLower), "La contraseña debe incluir al menos una letra minúscula.");

    public override IdentityError PasswordRequiresUpper() =>
        Crear(nameof(PasswordRequiresUpper), "La contraseña debe incluir al menos una letra mayúscula.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Crear(nameof(PasswordRequiresUniqueChars), $"La contraseña debe tener al menos {uniqueChars} caracteres distintos.");

    private static IdentityError Crear(string codigo, string descripcion) =>
        new() { Code = codigo, Description = descripcion };
}
