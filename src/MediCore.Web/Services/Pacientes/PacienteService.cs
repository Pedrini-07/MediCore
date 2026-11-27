using System.ComponentModel.DataAnnotations;
using MediCore.Web.Data;
using MediCore.Web.Data.Configurations;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Comunes;
using MediCore.Web.Services.Habitaciones;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Pacientes;

public class PacienteService(AppDbContext db, IAuditService auditoria, TimeProvider reloj) : IPacienteService
{
    private const string MensajeNoExiste = "El paciente no existe.";
    private const int DigitosMinimosTelefono = 7;
    private const int DigitosMaximosTelefono = 15;

    // Lo que devuelve la consulta de la lista; la edad se calcula después, con la fecha de hoy.
    private sealed record FilaPaciente(
        int Id, string Nombre, string Apellidos, DateOnly FechaNacimiento, string Telefono, string? Correo, bool Activo);

    // Los datos ya limpios y validados.
    private sealed record DatosLimpios(string Nombre, string Apellidos, DateOnly FechaNacimiento, string Telefono, string? Correo);

    private DateOnly Hoy() => DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

    private static PacienteResumen Resumir(FilaPaciente f, DateOnly hoy) =>
        new(f.Id, f.Nombre, f.Apellidos, f.FechaNacimiento, Edades.Calcular(f.FechaNacimiento, hoy), f.Telefono, f.Correo, f.Activo);

    /// <summary>Aplica la búsqueda por texto. Con texto vacío devuelve la consulta sin cambios.</summary>
    private static IQueryable<Paciente> Buscar(IQueryable<Paciente> consulta, string? busqueda)
    {
        var texto = Texto.Normalizar(busqueda);
        if (texto.Length == 0)
        {
            return consulta;
        }

        // El nombre completo se arma con un espacio para que "Ana Torres" encuentre a Nombre = "Ana", Apellidos = "Torres Ruiz".
        return consulta.Where(p =>
            (p.Nombre + " " + p.Apellidos).Contains(texto)
            || p.Telefono.Contains(texto)
            || (p.Correo != null && p.Correo.Contains(texto)));
    }

    public async Task<Paginado<PacienteResumen>> ListarAsync(
        string? busqueda, bool incluirInactivos, int pagina, CancellationToken cancellationToken = default)
    {
        var consulta = db.Pacientes.AsNoTracking();

        if (!incluirInactivos)
        {
            consulta = consulta.Where(p => p.Activo);
        }

        var hoy = Hoy();

        var filas = await Buscar(consulta, busqueda)
            .OrderBy(p => p.Apellidos)
            .ThenBy(p => p.Nombre)
            .ThenBy(p => p.Id)
            .Select(p => new FilaPaciente(p.Id, p.Nombre, p.Apellidos, p.FechaNacimiento, p.Telefono, p.Correo, p.Activo))
            .PaginarAsync(pagina, cancellationToken: cancellationToken);

        return filas.Convertir(f => Resumir(f, hoy));
    }

    public Task<int> ContarDadosDeBajaAsync(string? busqueda, CancellationToken cancellationToken = default) =>
        Buscar(db.Pacientes.AsNoTracking().Where(p => !p.Activo), busqueda).CountAsync(cancellationToken);

    public async Task<PacienteResumen?> ObtenerAsync(int id, CancellationToken cancellationToken = default)
    {
        var fila = await db.Pacientes
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new FilaPaciente(p.Id, p.Nombre, p.Apellidos, p.FechaNacimiento, p.Telefono, p.Correo, p.Activo))
            .FirstOrDefaultAsync(cancellationToken);

        return fila is null ? null : Resumir(fila, Hoy());
    }

    public async Task<Resultado> CrearAsync(DatosPaciente datos, string actorId, CancellationToken cancellationToken = default)
    {
        var (limpios, error) = Validar(datos);
        if (limpios is null)
        {
            return Resultado.Falla(error!);
        }

        // Crear el paciente y auditarlo es una sola operación (RNF-05).
        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        var paciente = new Paciente
        {
            Nombre = limpios.Nombre,
            Apellidos = limpios.Apellidos,
            FechaNacimiento = limpios.FechaNacimiento,
            Telefono = limpios.Telefono,
            Correo = limpios.Correo,
        };
        db.Pacientes.Add(paciente);
        await db.SaveChangesAsync(cancellationToken);

        await auditoria.RegistrarAsync(
            actorId,
            AccionesAuditoria.PacienteCreado,
            "Paciente",
            paciente.Id.ToString(),
            NombreCompleto(paciente),
            cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return Resultado.Ok();
    }

    public async Task<Resultado> ActualizarAsync(int id, DatosPaciente datos, CancellationToken cancellationToken = default)
    {
        var paciente = await db.Pacientes.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (paciente is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        var (limpios, error) = Validar(datos);
        if (limpios is null)
        {
            return Resultado.Falla(error!);
        }

        paciente.Nombre = limpios.Nombre;
        paciente.Apellidos = limpios.Apellidos;
        paciente.FechaNacimiento = limpios.FechaNacimiento;
        paciente.Telefono = limpios.Telefono;
        paciente.Correo = limpios.Correo;

        await db.SaveChangesAsync(cancellationToken);
        return Resultado.Ok();
    }

    public async Task<Resultado> CambiarEstadoAsync(
        int id, bool activo, string actorId, CancellationToken cancellationToken = default)
    {
        var paciente = await db.Pacientes.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (paciente is null)
        {
            return Resultado.Falla(MensajeNoExiste);
        }

        // Repetir la misma operación no es un error, pero tampoco debe ensuciar la auditoría.
        if (paciente.Activo == activo)
        {
            return Resultado.Ok();
        }

        // No se da de baja a un paciente con citas programadas a futuro, ni con una hospitalización activa (docs/decisiones.md, sección 4).
        if (!activo)
        {
            var hospitalizacion = await db.Hospitalizaciones
                .AsNoTracking()
                .Where(h => h.PacienteId == id && h.FechaEgreso == null)
                .Select(h => new { h.Cama.Codigo, HabitacionCodigo = h.Cama.Habitacion.Codigo })
                .FirstOrDefaultAsync(cancellationToken);

            if (hospitalizacion is not null)
            {
                return Resultado.Falla(
                    $"No se puede dar de baja al paciente: está hospitalizado en la cama {DescripcionDeCama.Nombre(hospitalizacion.HabitacionCodigo, hospitalizacion.Codigo)}. Registra primero su egreso (Hospitalización).");
            }

            var futuras = await db.Citas
                .Where(c => c.PacienteId == id)
                .Futuras(reloj.GetLocalNow().DateTime)
                .CountAsync(cancellationToken);

            if (futuras > 0)
            {
                return Resultado.Falla(
                    $"No se puede dar de baja al paciente: tiene {Agenda.DescribirFuturas(futuras)}. Cancélalas o reprográmalas primero.");
            }
        }

        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        paciente.Activo = activo;
        await auditoria.RegistrarAsync(
            actorId,
            activo ? AccionesAuditoria.PacienteActivado : AccionesAuditoria.PacienteDesactivado,
            "Paciente",
            paciente.Id.ToString(),
            NombreCompleto(paciente),
            cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return Resultado.Ok();
    }

    private static string NombreCompleto(Paciente p) => $"{p.Nombre} {p.Apellidos}";

    /// <summary>
    /// Limpia (espacios sobrantes) y valida los datos. Devuelve los datos limpios o, si algo no cumple, el mensaje
    /// para mostrar. La edad no se valida: sale de la fecha de nacimiento.
    /// </summary>
    private (DatosLimpios? Datos, string? Error) Validar(DatosPaciente datos)
    {
        var nombre = Texto.Normalizar(datos.Nombre);
        if (nombre.Length == 0)
        {
            return (null, "Ingresa el nombre.");
        }

        if (nombre.Length > PacienteConfiguration.LongitudMaximaNombre)
        {
            return (null, $"El nombre no puede pasar de {PacienteConfiguration.LongitudMaximaNombre} caracteres.");
        }

        var apellidos = Texto.Normalizar(datos.Apellidos);
        if (apellidos.Length == 0)
        {
            return (null, "Ingresa los apellidos.");
        }

        if (apellidos.Length > PacienteConfiguration.LongitudMaximaApellidos)
        {
            return (null, $"Los apellidos no pueden pasar de {PacienteConfiguration.LongitudMaximaApellidos} caracteres.");
        }

        if (datos.FechaNacimiento > Hoy())
        {
            return (null, "La fecha de nacimiento no puede ser futura.");
        }

        if (datos.FechaNacimiento < PacienteConfiguration.FechaNacimientoMinima)
        {
            return (null, "La fecha de nacimiento no puede ser anterior al 1 de enero de 1900.");
        }

        var telefono = Texto.Normalizar(datos.Telefono);
        if (telefono.Length == 0)
        {
            return (null, "Ingresa el teléfono.");
        }

        if (telefono.Length > PacienteConfiguration.LongitudMaximaTelefono)
        {
            return (null, $"El teléfono no puede pasar de {PacienteConfiguration.LongitudMaximaTelefono} caracteres.");
        }

        if (!TelefonoValido(telefono))
        {
            return (null,
                $"El teléfono solo puede llevar números, espacios, guiones, paréntesis y un + al inicio, con entre {DigitosMinimosTelefono} y {DigitosMaximosTelefono} dígitos.");
        }

        // El correo es opcional: vacío se guarda como nulo.
        var correo = Texto.Normalizar(datos.Correo);
        if (correo.Length == 0)
        {
            return (new DatosLimpios(nombre, apellidos, datos.FechaNacimiento, telefono, null), null);
        }

        if (correo.Length > PacienteConfiguration.LongitudMaximaCorreo)
        {
            return (null, "El correo es demasiado largo.");
        }

        if (!new EmailAddressAttribute().IsValid(correo))
        {
            return (null, "El correo no tiene un formato válido.");
        }

        return (new DatosLimpios(nombre, apellidos, datos.FechaNacimiento, telefono, correo), null);
    }

    /// <summary>Números, espacios, guiones y paréntesis; un + solo al inicio; entre 7 y 15 dígitos (el máximo de un número internacional).</summary>
    private static bool TelefonoValido(string telefono)
    {
        var digitos = 0;

        for (var i = 0; i < telefono.Length; i++)
        {
            var caracter = telefono[i];

            if (char.IsAsciiDigit(caracter))
            {
                digitos++;
            }
            else if (caracter == '+' && i == 0)
            {
                continue;
            }
            else if (caracter is ' ' or '-' or '(' or ')')
            {
                continue;
            }
            else
            {
                return false;
            }
        }

        return digitos >= DigitosMinimosTelefono && digitos <= DigitosMaximosTelefono;
    }
}
