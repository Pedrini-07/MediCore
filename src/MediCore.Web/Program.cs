using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Data.Seed;
using MediCore.Web.Domain.Entities;
using MediCore.Web.Seguridad;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Auditoria;
using MediCore.Web.Services.Catalogos;
using MediCore.Web.Services.Citas;
using MediCore.Web.Services.Consultas;
using MediCore.Web.Services.Dashboard;
using MediCore.Web.Services.Habitaciones;
using MediCore.Web.Services.Hospitalizaciones;
using MediCore.Web.Services.Inventario;
using MediCore.Web.Services.Medicos;
using MediCore.Web.Services.Notificaciones;
using MediCore.Web.Services.Pacientes;
using MediCore.Web.Services.Usuarios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------------------------
// Base de datos
// La cadena de conexión se lee cuando se crea el DbContext (no aquí arriba) para que las pruebas
// automáticas puedan sustituirla por la de una base de datos temporal.
// ---------------------------------------------------------------------------------------------
builder.Services.AddDbContext<AppDbContext>((servicios, opciones) =>
{
    var cadenaConexion = servicios.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Falta la cadena de conexión 'DefaultConnection'.");
    opciones.UseSqlServer(cadenaConexion);
});

// ---------------------------------------------------------------------------------------------
// Identidad: usuarios, roles y contraseñas (RF-01, RF-02, RNF-01)
// Identity guarda las contraseñas con hash seguro; nunca en texto plano.
// ---------------------------------------------------------------------------------------------
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(opciones =>
    {
        opciones.User.RequireUniqueEmail = true;

        opciones.Password.RequiredLength = 8;
        opciones.Password.RequireDigit = true;
        opciones.Password.RequireLowercase = true;
        opciones.Password.RequireUppercase = true;
        opciones.Password.RequireNonAlphanumeric = false;

        // Tras 5 intentos fallidos la cuenta se bloquea 5 minutos.
        opciones.Lockout.AllowedForNewUsers = true;
        opciones.Lockout.MaxFailedAccessAttempts = 5;
        opciones.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddErrorDescriber<EspanolIdentityErrorDescriber>(); // mensajes de Identity en español

builder.Services.ConfigureApplicationCookie(opciones =>
{
    opciones.LoginPath = "/Account/Login";
    opciones.AccessDeniedPath = "/Account/AccessDenied";
    opciones.Cookie.HttpOnly = true;
    opciones.ExpireTimeSpan = TimeSpan.FromMinutes(60);
    opciones.SlidingExpiration = true;
});

// Con intervalo cero, en cada petición se revisa que la sesión siga siendo válida. Así, al desactivar a un
// usuario (o al cambiarle el rol) el efecto es inmediato y no hasta 30 minutos después, que es lo normal.
// Cuesta una consulta extra por petición: para un hospital pequeño y un prototipo es un precio razonable.
builder.Services.Configure<SecurityStampValidatorOptions>(opciones =>
    opciones.ValidationInterval = TimeSpan.Zero);

// ---------------------------------------------------------------------------------------------
// Autorización "cerrada por defecto" (RNF-02, RN-07)
// Cualquier ruta exige haber iniciado sesión, salvo las marcadas con [AllowAnonymous].
// Si alguien olvida proteger una pantalla nueva, queda protegida igual.
// ---------------------------------------------------------------------------------------------
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddControllersWithViews(opciones =>
{
    // Por defecto MVC vuelve obligatorio, con un mensaje en inglés, cualquier texto que no admita nulos.
    // Aquí cada ViewModel declara lo que es obligatorio con [Required] y su mensaje en español.
    opciones.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
});

// ---------------------------------------------------------------------------------------------
// Servicios propios
// TimeProvider permite que las pruebas controlen "qué hora es" (útil para citas y caducidades).
// ---------------------------------------------------------------------------------------------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<INotificacionService, NotificacionService>();
builder.Services.AddScoped<IEspecialidadService, EspecialidadService>();
builder.Services.AddScoped<IUsuarioService, UsuarioService>();
builder.Services.AddScoped<IRolService, RolService>();
builder.Services.AddScoped<IMedicoService, MedicoService>();
builder.Services.AddScoped<IHorarioMedicoService, HorarioMedicoService>();
builder.Services.AddScoped<IPacienteService, PacienteService>();
builder.Services.AddScoped<ICitaService, CitaService>();
builder.Services.AddScoped<IConsultaService, ConsultaService>();
builder.Services.AddScoped<IHabitacionService, HabitacionService>();
builder.Services.AddScoped<ITipoHabitacionService, TipoHabitacionService>();
builder.Services.AddScoped<IHospitalizacionService, HospitalizacionService>();
builder.Services.Configure<InventarioOpciones>(builder.Configuration.GetSection(InventarioOpciones.Seccion));
builder.Services.AddScoped<IMedicamentoService, MedicamentoService>();
builder.Services.AddScoped<IInventarioService, InventarioService>();

// Dashboard (RF-31, RF-32, CU-11): solo lee. Cuenta las citas y reutiliza los servicios de hospitalización y de alertas para camas y existencias.
builder.Services.AddScoped<IDashboardService, DashboardService>();

// Alertas de inventario (RF-27, RF-29): el servicio calcula y avisa; el proceso en segundo plano (T-14) lo ejecuta solo cada cierto tiempo.
// El proceso no se inicia en el entorno "Testing" (las pruebas lo ejecutan a mano, sin esperas) ni con Alertas:Habilitado = false.
// La pantalla de alertas funciona en cualquier caso, porque usa el servicio directamente.
builder.Services.Configure<AlertasOpciones>(builder.Configuration.GetSection(AlertasOpciones.Seccion));
builder.Services.AddScoped<IAlertaInventarioService, AlertaInventarioService>();
// Aviso inmediato (T-50): los controladores de Farmacia lo llaman justo después de cambiar el stock, para no esperar a la siguiente vuelta del reloj.
builder.Services.AddScoped<IAvisadorDeInventario, AvisadorDeInventario>();
var opcionesDeAlertas = builder.Configuration.GetSection(AlertasOpciones.Seccion).Get<AlertasOpciones>() ?? new AlertasOpciones();
if (opcionesDeAlertas.Habilitado && !builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<AvisosDeInventarioWorker>();
}

var app = builder.Build();

// Al arrancar: aplica las migraciones pendientes y siembra roles y administrador.
// Las pruebas automáticas usan el entorno "Testing" y administran su propia base de datos.
if (!app.Environment.IsEnvironment("Testing"))
{
    await using var alcance = app.Services.CreateAsyncScope();
    await DbInitializer.InicializarAsync(alcance.ServiceProvider);
}

// Datos de demostración (opcional): usuarios de cada rol, pacientes, citas, hospitalizaciones y farmacia, todo ficticio.
// Solo se cargan si se pide a propósito (Demostracion:Cargar = true) y únicamente en el entorno de Desarrollo; se pueden pedir
// muchas veces porque no duplican nada. Ver el README ("Datos de demostración").
if (app.Configuration.GetValue<bool>($"{DatosDeDemostracion.Seccion}:Cargar"))
{
    if (app.Environment.IsDevelopment())
    {
        var contrasenaDemostracion = app.Configuration[$"{DatosDeDemostracion.Seccion}:Password"];

        await using var alcanceDemostracion = app.Services.CreateAsyncScope();
        var resumenDemostracion = await DatosDeDemostracion.CargarAsync(
            alcanceDemostracion.ServiceProvider,
            contrasenaDemostracion ?? string.Empty,
            alcanceDemostracion.ServiceProvider.GetRequiredService<TimeProvider>());

        app.Logger.LogInformation("{Resumen}", resumenDemostracion);
    }
    else
    {
        app.Logger.LogWarning(
            "Se pidió cargar datos de demostración, pero solo se permite en el entorno de Desarrollo: se ignora.");
    }
}

// Cabeceras de seguridad HTTP en toda respuesta (T-47). Va primero para que también cubra las páginas de error.
app.UseCabecerasDeSeguridad();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
}

if (!app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

// Interfaz en español de México: formato de fechas y números.
app.UseRequestLocalization(new RequestLocalizationOptions()
    .SetDefaultCulture("es-MX")
    .AddSupportedCultures("es-MX")
    .AddSupportedUICultures("es-MX"));

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

// Permite que el proyecto de pruebas arranque la aplicación completa en memoria.
public partial class Program { }
