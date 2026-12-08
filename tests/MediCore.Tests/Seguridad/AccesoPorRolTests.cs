using System.Net;
using MediCore.Tests.Helpers;
using MediCore.Web.Authorization;

namespace MediCore.Tests.Seguridad;

/// <summary>
/// RN-07 / RF-02: cada rol solo entra a las pantallas que le corresponden según la matriz de permisos
/// (docs/decisiones.md, sección 3). El servidor es quien decide: ocultar un enlace en el menú no cuenta.
/// A medida que se agreguen módulos, se agregan aquí sus rutas.
/// </summary>
public class AccesoPorRolTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    private static readonly string[] TodasLasRutas =
    [
        "/Usuarios", "/Usuarios/Create",
        "/Especialidades", "/Especialidades/Create",
        "/Medicos", "/Medicos/Create",
        "/Pacientes", "/Pacientes/Create",
        "/Citas",
        "/Consultas",
        "/Hospitalizacion",
        "/Habitaciones", "/Habitaciones/Crear",
        "/TiposHabitacion", "/TiposHabitacion/Crear",
        "/Roles",
        "/Medicamentos", "/Medicamentos/Crear",
        "/Alertas",
        "/Dashboard",
        "/Notificaciones",
    ];

    private static readonly Dictionary<string, string[]> RutasPermitidas = new()
    {
        [Roles.Administrador] =
        [
            "/Usuarios", "/Usuarios/Create",
            "/Especialidades", "/Especialidades/Create",
            "/Medicos", "/Medicos/Create",
            "/Pacientes",
            "/Citas",
            "/Hospitalizacion",
            "/Habitaciones", "/Habitaciones/Crear",
            // El catálogo de tipos de habitación y los roles personalizados también son del Administrador (T-49).
            "/TiposHabitacion", "/TiposHabitacion/Crear",
            "/Roles",
            // En farmacia el Administrador solo consulta: puede ver los medicamentos, pero no crearlos (sección 3 de decisiones.md).
            "/Medicamentos",
            // Las alertas de inventario (CU-10) también son solo consulta para el Administrador.
            "/Alertas",
            // El dashboard (CU-11) es de consulta para el Administrador y la Dirección.
            "/Dashboard",
            "/Notificaciones",
        ],
        // Recepción es la única que registra pacientes y programa citas; consulta médicos y especialidades.
        // La bandeja de notificaciones es de cada persona: los seis roles entran, y cada quien ve solo las suyas.
        [Roles.Recepcion] = ["/Especialidades", "/Medicos", "/Pacientes", "/Pacientes/Create", "/Citas", "/Notificaciones"],
        // Las consultas son solo del Médico (RF-16): ni siquiera el Administrador las abre en esta versión.
        [Roles.Medico] = ["/Especialidades", "/Medicos", "/Pacientes", "/Citas", "/Consultas", "/Notificaciones"],
        // La Enfermería consulta pacientes y es quien trabaja el tablero de camas (RF-18 a RF-21); las habitaciones y camas las administra solo el Administrador.
        [Roles.Enfermeria] = ["/Pacientes", "/Hospitalizacion", "/Notificaciones"],
        // Farmacia gestiona medicamentos, lotes y movimientos (RF-22 a RF-26).
        [Roles.Farmacia] = ["/Medicamentos", "/Medicamentos/Crear", "/Alertas", "/Notificaciones"],
        // La Dirección toma decisiones con el dashboard (RF-31, RF-32); no abre ninguna otra pantalla operativa.
        [Roles.Direccion] = ["/Dashboard", "/Notificaciones"],
    };

    private static bool EsAccesoDenegado(HttpResponseMessage respuesta) =>
        respuesta.StatusCode == HttpStatusCode.Redirect
        && respuesta.Headers.Location!.OriginalString.Contains("/Account/AccessDenied");

    [Fact]
    public void La_tabla_de_esta_prueba_cubre_los_seis_roles()
    {
        // Si se agrega un rol nuevo y se olvida aquí, esta prueba lo avisa.
        Assert.Equal(Roles.Todos.OrderBy(r => r).ToArray(), RutasPermitidas.Keys.OrderBy(r => r).ToArray());
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Cada_rol_entra_solo_a_las_pantallas_que_le_corresponden(string rol)
    {
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in TodasLasRutas)
        {
            var respuesta = await cliente.GetAsync(ruta);

            if (RutasPermitidas[rol].Contains(ruta))
            {
                Assert.True(
                    respuesta.StatusCode == HttpStatusCode.OK,
                    $"{rol} debería poder abrir {ruta}, pero recibió {(int)respuesta.StatusCode}.");
            }
            else
            {
                Assert.True(
                    EsAccesoDenegado(respuesta),
                    $"{rol} no debería poder abrir {ruta}, pero recibió {(int)respuesta.StatusCode}.");
            }
        }
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Direccion)]
    public async Task Los_roles_sin_permiso_tampoco_pueden_enviar_formularios_que_modifican_datos(string rol)
    {
        // Un POST directo (sin pasar por las pantallas) también debe ser rechazado. La autorización se revisa antes
        // que el token antifalsificación, por eso basta con un formulario vacío.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var rutasDeEscritura = new[]
        {
            "/Usuarios/Create",
            "/Usuarios/CambiarEstado",
            "/Especialidades/Create",
            "/Especialidades/Edit",
            "/Especialidades/CambiarEstado",
            "/Medicos/Create",
            "/Medicos/Edit",
            "/Medicos/CambiarEstado",
            "/Medicos/AgregarHorario",
            "/Medicos/EliminarHorario",
        };

        foreach (var ruta in rutasDeEscritura)
        {
            var respuesta = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(respuesta), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)respuesta.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Recepcion_puede_enviar_formularios_que_modifican_pacientes(string rol)
    {
        // Aparte de la prueba anterior porque aquí el permiso es al revés: Recepción SÍ puede escribir y los demás no
        // (el Administrador consulta pacientes, pero no los registra).
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/Pacientes/Create", "/Pacientes/Edit", "/Pacientes/CambiarEstado" })
        {
            var respuesta = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(respuesta), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)respuesta.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_el_Administrador_administra_habitaciones_y_camas(string rol)
    {
        // RF-17: crear habitaciones y camas es del Administrador. La Enfermería ve las camas en el tablero, pero no las administra.
        // La autorización se revisa antes de buscar nada, así que sirven ids que no existen.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/Habitaciones/Editar/1", "/Habitaciones/EditarCama/1" })
        {
            var pantalla = await cliente.GetAsync(ruta);

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
        }

        var rutasDeEscritura = new[]
        {
            "/Habitaciones/Crear",
            "/Habitaciones/Editar/1",
            "/Habitaciones/CambiarEstado/1",
            "/Habitaciones/AgregarCama/1",
            "/Habitaciones/EditarCama/1",
            "/Habitaciones/CambiarEstadoCama/1",
        };

        foreach (var ruta in rutasDeEscritura)
        {
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Farmacia_puede_modificar_medicamentos_lotes_y_movimientos(string rol)
    {
        // RF-22 a RF-24: Farmacia es la única que da de alta medicamentos y lotes y registra entradas, salidas y ajustes; el Administrador solo
        // consulta. La autorización se revisa antes de buscar nada, así que sirven ids que no existen y no se puede averiguar si existen.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/Medicamentos/Crear", "/Medicamentos/Editar/1", "/Lotes/Crear?medicamentoId=1", "/Lotes/Movimiento/1" })
        {
            var pantalla = await cliente.GetAsync(ruta);

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
        }

        var rutasDeEscritura = new[]
        {
            "/Medicamentos/Crear",
            "/Medicamentos/Editar",
            "/Medicamentos/CambiarEstado/1",
            "/Lotes/Crear",
            "/Lotes/Movimiento",
        };

        foreach (var ruta in rutasDeEscritura)
        {
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Administrador_y_Farmacia_consultan_el_detalle_de_un_medicamento(string rol)
    {
        // El detalle muestra existencias y movimientos: solo Farmacia y el Administrador (CU-10). Dirección verá únicamente indicadores en su tablero.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var respuesta = await cliente.GetAsync("/Medicamentos/Detalle/1");

        Assert.True(EsAccesoDenegado(respuesta), $"{rol} no debería abrir el detalle de un medicamento, pero recibió {(int)respuesta.StatusCode}.");
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Administrador_y_Enfermeria_pueden_ingresar_y_dar_de_alta_pacientes(string rol)
    {
        // RF-18 y RF-20: ingresar y egresar es del Administrador y la Enfermería. La autorización se revisa antes de buscar la cama o la
        // hospitalización, así que sirven ids que no existen y no se puede averiguar si existen.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/Hospitalizacion/Ingresar?camaId=1", "/Hospitalizacion/Egresar/1" })
        {
            var pantalla = await cliente.GetAsync(ruta);

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
        }

        foreach (var ruta in new[] { "/Hospitalizacion/Ingresar", "/Hospitalizacion/Egresar/1" })
        {
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Recepcion_puede_abrir_la_pantalla_para_editar_un_paciente(string rol)
    {
        // Como el horario de un médico, la pantalla cuelga de un id: la autorización se revisa antes de buscar al paciente.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var respuesta = await cliente.GetAsync("/Pacientes/Edit/1");

        Assert.True(EsAccesoDenegado(respuesta), $"{rol} no debería abrir la edición de pacientes, pero recibió {(int)respuesta.StatusCode}.");
    }

    [Theory]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_el_Administrador_administra_los_tipos_de_habitacion_y_los_roles(string rol)
    {
        // T-49: el catálogo de tipos de habitación y los roles personalizados son del Administrador. La autorización se revisa antes de
        // buscar nada, así que sirven ids que no existen.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/TiposHabitacion/Editar/1", "/Roles/Editar/uno" })
        {
            var pantalla = await cliente.GetAsync(ruta);

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
        }

        var rutasDeEscritura = new[]
        {
            "/TiposHabitacion/Crear",
            "/TiposHabitacion/Editar/1",
            "/TiposHabitacion/CambiarEstado/1",
            "/Roles/Crear",
            "/Roles/Editar/uno",
            "/Roles/Eliminar/uno",
        };

        foreach (var ruta in rutasDeEscritura)
        {
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Los_seis_roles_pueden_descartar_sus_propias_notificaciones(string rol)
    {
        // Como la bandeja, descartar es de cada persona. Un id que no existe no es un acceso denegado: el servicio responde "no existe".
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var respuesta = await FormulariosHttp.EnviarAsync(
            cliente, "/Notificaciones", "/Notificaciones/Descartar", new Dictionary<string, string> { ["id"] = long.MaxValue.ToString() });

        Assert.Equal(HttpStatusCode.Redirect, respuesta.StatusCode);
        Assert.DoesNotContain("/Account/AccessDenied", respuesta.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Recepcion_puede_programar_citas(string rol)
    {
        // Como con los pacientes, el permiso es solo de Recepción: el Administrador y el Médico ven el calendario pero no programan.
        // La autorización se revisa antes de buscar nada, así que sirven rutas con ids que no existen.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var pantalla = await cliente.GetAsync("/Citas/Programar?medicoId=1&inicio=2030-01-07T09:00");
        var envio = await cliente.PostAsync("/Citas/Programar", new FormUrlEncodedContent([]));

        Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir la pantalla de programar, pero recibió {(int)pantalla.StatusCode}.");
        Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a /Citas/Programar, pero recibió {(int)envio.StatusCode}.");
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Medico)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_Recepcion_puede_cancelar_y_reprogramar_citas(string rol)
    {
        // Mismo criterio que programar (RF-11): solo Recepción modifica citas. La autorización se revisa antes de buscar la cita,
        // así que sirven ids que no existen y no se puede averiguar si una cita existe.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var rutas = new[] { "/Citas/Cancelar/1", "/Citas/Reprogramar/1" };

        foreach (var ruta in rutas)
        {
            var pantalla = await cliente.GetAsync(ruta);
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Administrador)]
    [InlineData(Roles.Recepcion)]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Solo_el_Medico_puede_registrar_y_ver_consultas(string rol)
    {
        // RF-16: las notas y diagnósticos son solo del personal médico. La autorización se revisa antes de buscar nada,
        // así que sirven ids que no existen y no se puede averiguar si una cita o una consulta existe.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        foreach (var ruta in new[] { "/Consultas", "/Consultas/Registrar/1", "/Consultas/Ver/1", "/Consultas/EditarDiagnostico/1" })
        {
            var pantalla = await cliente.GetAsync(ruta);

            Assert.True(EsAccesoDenegado(pantalla), $"{rol} no debería abrir {ruta}, pero recibió {(int)pantalla.StatusCode}.");
        }

        // T-51: lo mismo para los envíos que cambian diagnósticos (el rol se revisa antes que el token y que cualquier búsqueda).
        foreach (var ruta in new[]
                 {
                     "/Consultas/Registrar/1", "/Consultas/EditarDiagnostico/1", "/Consultas/AgregarDiagnostico/1", "/Consultas/RetirarDiagnostico/1",
                 })
        {
            var envio = await cliente.PostAsync(ruta, new FormUrlEncodedContent([]));
            Assert.True(EsAccesoDenegado(envio), $"{rol} no debería poder enviar un POST a {ruta}, pero recibió {(int)envio.StatusCode}.");
        }
    }

    [Theory]
    [InlineData(Roles.Enfermeria)]
    [InlineData(Roles.Farmacia)]
    [InlineData(Roles.Direccion)]
    public async Task Los_roles_sin_acceso_al_personal_medico_no_ven_el_horario_de_un_medico(string rol)
    {
        // El horario cuelga de un id: la autorización se revisa antes de buscar el médico, así que ni siquiera
        // se puede averiguar si ese id existe.
        await using var fabrica = db.CrearFabrica();
        var (cliente, _) = await UsuariosDePrueba.IniciarSesionComoAsync(fabrica, rol);

        var respuesta = await cliente.GetAsync("/Medicos/Horarios/1");

        Assert.True(EsAccesoDenegado(respuesta), $"{rol} no debería ver horarios, pero recibió {(int)respuesta.StatusCode}.");
    }
}
