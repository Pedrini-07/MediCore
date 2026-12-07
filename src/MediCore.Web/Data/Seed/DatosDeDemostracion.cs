using MediCore.Web.Authorization;
using MediCore.Web.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Data.Seed;

/// <summary>
/// Datos ficticios para probar y mostrar el sistema sin capturar todo a mano: cuentas numeradas por rol (Enfermeria1, Medico1...), médicos con horario, pacientes,
/// citas con sus consultas, habitaciones con hospitalizaciones y un inventario de farmacia con lotes en todos los estados.
///
/// Reglas del cargador:
///  * Solo corre cuando se pide a propósito (<c>Demostracion:Cargar</c>) y solo en el entorno de Desarrollo (lo decide Program.cs).
///  * Es "idempotente": ejecutarlo otra vez no duplica nada. Los usuarios, especialidades, habitaciones y medicamentos se
///    buscan por su nombre natural y solo se crea lo que falta; las citas, consultas y hospitalizaciones solo se cargan junto con
///    los pacientes de demostración, así que no se repiten.
///  * Todo ocurre en UNA transacción: si algo falla, no queda nada a medias.
///  * Las fechas son relativas a "hoy" (citas de los próximos días hábiles, lotes que caducan en 12 días, etc.), por eso se
///    recibe el reloj. Los datos son ficticios y no sirven para decisiones clínicas reales.
///  * Se insertan directamente (sin pasar por los servicios) porque necesitan historia: citas ya atendidas, movimientos de hace meses
///    y lotes que ya vencieron, cosas que los servicios no permiten crear a propósito. Por eso tampoco generan registros de auditoría.
/// </summary>
public static class DatosDeDemostracion
{
    /// <summary>Llaves de configuración: <c>Demostracion:Cargar</c> (true/false) y <c>Demostracion:Password</c>.</summary>
    public const string Seccion = "Demostracion";

    /// <summary>
    /// Marcador que se puede escribir dentro de <c>Demostracion:Password</c> para que cada cuenta tenga su propia contraseña:
    /// se reemplaza por el nombre de la cuenta. Con <c>{usuario}03</c>, Enfermeria1 entra con Enfermeria103 y Medico2 con Medico203.
    /// Sin el marcador, todas las cuentas comparten la misma contraseña (T-48).
    /// </summary>
    public const string MarcadorDeUsuario = "{usuario}";

    private const string Dominio = "medicore.com";

    /// <param name="Clave">Nombre interno que usan los demás cargadores para encontrar a la persona (no es el que se escribe al iniciar sesión).</param>
    /// <param name="Usuario">Parte del correo antes de la arroba: Recepcion1, Medico1, Enfermeria2...</param>
    private sealed record UsuarioDemo(string Clave, string Usuario, string Nombre, string Rol, bool Activo = true)
    {
        public string Correo => $"{Usuario}@{Dominio}";
    }

    // Las contraseñas vienen de la configuración, nunca del código (igual que la del administrador, T-09).
    // El primer administrador (Admin1) no sale de aquí: lo crea el arranque normal con Seed:AdminEmail y Seed:AdminPassword.
    private static readonly UsuarioDemo[] Usuarios =
    [
        new("recepcion", "Recepcion1", "Laura Mendoza Ríos", Roles.Recepcion),
        new("recepcion-baja", "Recepcion2", "Jorge Pineda Salas", Roles.Recepcion, Activo: false),
        new("salazar", "Medico1", "Dra. Valeria Salazar Núñez", Roles.Medico),
        new("quintero", "Medico2", "Dr. Andrés Quintero Paredes", Roles.Medico),
        new("ortega", "Medico3", "Dra. Mariana Ortega Lugo", Roles.Medico),
        new("beltran", "Medico4", "Dr. Ricardo Beltrán Cota", Roles.Medico),
        new("enfermeria1", "Enfermeria1", "Marcos Villaseñor Duarte", Roles.Enfermeria),
        new("enfermeria2", "Enfermeria2", "Daniela Cruz Espinoza", Roles.Enfermeria),
        new("farmacia", "Farmacia1", "Rosa Medina Acosta", Roles.Farmacia),
        new("direccion", "Direccion1", "Dr. Alberto Fuentes Garza", Roles.Direccion),
        new("admin2", "Admin2", "Sofía Herrera Montes", Roles.Administrador),
    ];

    public static async Task<ResumenDeDemostracion> CargarAsync(
        IServiceProvider servicios, string contrasena, TimeProvider reloj, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(contrasena))
        {
            throw new InvalidOperationException(
                "Falta la contraseña de los usuarios de demostración. Configúrala en 'Demostracion:Password' " +
                "(mínimo 8 caracteres con mayúscula, minúscula y número). Si escribes {usuario} dentro, cada cuenta tendrá la suya: " +
                "con '{usuario}03', Enfermeria1 entra con Enfermeria103.");
        }

        var db = servicios.GetRequiredService<AppDbContext>();
        var roleManager = servicios.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = servicios.GetRequiredService<UserManager<ApplicationUser>>();

        var ahora = SinFracciones(reloj.GetLocalNow().DateTime);
        var resumen = new ResumenDeDemostracion();

        // Una sola transacción: Identity (usuarios y roles) usa el mismo DbContext, así que entra en ella también.
        await using var transaccion = await db.Database.BeginTransactionAsync(cancellationToken);

        await IdentitySeeder.SembrarRolesAsync(roleManager);
        var usuarios = await CrearUsuariosAsync(userManager, contrasena, resumen);

        var medicos = await DemostracionDeAgenda.CargarMedicosAsync(db, usuarios, resumen, cancellationToken);
        var pacientes = await DemostracionDeAgenda.CargarPacientesAsync(db, resumen, cancellationToken);
        var camas = await DemostracionDeHospitalizacion.CargarHabitacionesAsync(db, resumen, cancellationToken);

        // La historia clínica (citas, consultas, avisos y hospitalizaciones) se carga solo la primera vez: si los pacientes de
        // demostración ya existían, ya se cargó todo lo que dependía de ellos.
        if (pacientes.SeCrearonNuevos)
        {
            await DemostracionDeAgenda.CargarCitasAsync(
                db, ahora, usuarios["recepcion"], pacientes.Lista, medicos, resumen, cancellationToken);
            await DemostracionDeHospitalizacion.CargarHospitalizacionesAsync(
                db, ahora, pacientes.Lista, camas, resumen, cancellationToken);
        }

        await DemostracionDeFarmacia.CargarAsync(db, usuarios["farmacia"], ahora, resumen, cancellationToken);

        await transaccion.CommitAsync(cancellationToken);
        return resumen;
    }

    private static async Task<Dictionary<string, ApplicationUser>> CrearUsuariosAsync(
        UserManager<ApplicationUser> userManager, string contrasena, ResumenDeDemostracion resumen)
    {
        var resultado = new Dictionary<string, ApplicationUser>();

        foreach (var demo in Usuarios)
        {
            var usuario = await userManager.FindByEmailAsync(demo.Correo);

            if (usuario is null)
            {
                usuario = new ApplicationUser
                {
                    UserName = demo.Correo,
                    Email = demo.Correo,
                    EmailConfirmed = true,
                    NombreCompleto = demo.Nombre,
                    Activo = demo.Activo,
                };

                var creacion = await userManager.CreateAsync(
                    usuario, contrasena.Replace(MarcadorDeUsuario, demo.Usuario, StringComparison.Ordinal));
                if (!creacion.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"No se pudo crear el usuario de demostración {demo.Correo}: {Describir(creacion)}. " +
                        "Si el motivo es la contraseña, revisa que 'Demostracion:Password' (ya con {usuario} reemplazado por el nombre de la cuenta) " +
                        "tenga mínimo 8 caracteres con mayúscula, minúscula y número.");
                }

                var asignacion = await userManager.AddToRoleAsync(usuario, demo.Rol);
                if (!asignacion.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"No se pudo asignar el rol {demo.Rol} a {demo.Correo}: {Describir(asignacion)}");
                }

                resumen.Usuarios++;
            }

            resultado[demo.Clave] = usuario;
        }

        return resultado;
    }

    /// <summary>Las columnas son datetime2(0): sin fracciones de segundo. Se quitan aquí para que lo guardado sea igual a lo calculado.</summary>
    internal static DateTime SinFracciones(DateTime fecha) =>
        new(fecha.Ticks - (fecha.Ticks % TimeSpan.TicksPerSecond), fecha.Kind);

    private static string Describir(IdentityResult resultado) =>
        string.Join("; ", resultado.Errors.Select(e => $"{e.Code}: {e.Description}"));
}

/// <summary>Cuánto creó una carga. Una segunda carga seguida debe dar todo en cero (no duplica nada).</summary>
public sealed class ResumenDeDemostracion
{
    public int Usuarios { get; set; }
    public int Especialidades { get; set; }
    public int Medicos { get; set; }
    public int Pacientes { get; set; }
    public int Citas { get; set; }
    public int Consultas { get; set; }
    public int Notificaciones { get; set; }
    public int Habitaciones { get; set; }
    public int Camas { get; set; }
    public int Hospitalizaciones { get; set; }
    public int Medicamentos { get; set; }
    public int Lotes { get; set; }
    public int Movimientos { get; set; }

    public bool NoCreoNada =>
        Usuarios + Especialidades + Medicos + Pacientes + Citas + Consultas + Notificaciones
        + Habitaciones + Camas + Hospitalizaciones + Medicamentos + Lotes + Movimientos == 0;

    public override string ToString() =>
        NoCreoNada
            ? "Los datos de demostración ya estaban cargados: no se creó nada nuevo."
            : $"Datos de demostración creados: {Usuarios} usuarios, {Especialidades} especialidades, {Medicos} médicos, " +
              $"{Pacientes} pacientes, {Citas} citas, {Consultas} consultas, {Notificaciones} avisos, {Habitaciones} habitaciones " +
              $"({Camas} camas), {Hospitalizaciones} hospitalizaciones, {Medicamentos} medicamentos, {Lotes} lotes y " +
              $"{Movimientos} movimientos.";
}
