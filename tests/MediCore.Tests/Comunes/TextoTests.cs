using MediCore.Web.Authorization;
using MediCore.Web.Services.Comunes;

namespace MediCore.Tests.Comunes;

/// <summary>Pruebas pequeñas de utilidades que usan varios módulos. No necesitan base de datos.</summary>
public class TextoTests
{
    [Theory]
    [InlineData("  Medicina   General ", "Medicina General")]
    [InlineData("Pediatría", "Pediatría")]
    [InlineData("a\t\tb\n c", "a b c")]
    [InlineData("    ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Normalizar_quita_espacios_sobrantes(string? entrada, string esperado)
    {
        Assert.Equal(esperado, Texto.Normalizar(entrada));
    }

    [Fact]
    public void Todos_los_roles_tienen_nombre_para_mostrar_y_los_que_llevan_acento_lo_muestran()
    {
        Assert.All(Roles.Todos, rol => Assert.False(string.IsNullOrWhiteSpace(Roles.NombreVisible(rol))));
        Assert.Equal("Recepción", Roles.NombreVisible(Roles.Recepcion));
        Assert.Equal("Médico", Roles.NombreVisible(Roles.Medico));
        Assert.Equal("Enfermería", Roles.NombreVisible(Roles.Enfermeria));
        Assert.Equal("Dirección", Roles.NombreVisible(Roles.Direccion));
        Assert.Equal("Administrador", Roles.NombreVisible(Roles.Administrador));
    }

    [Fact]
    public void El_grupo_de_consulta_de_personal_medico_incluye_a_administracion_recepcion_y_medicos()
    {
        var roles = GruposDeRoles.ConsultaPersonalMedico.Split(',');

        Assert.Equal(
            new[] { Roles.Administrador, Roles.Medico, Roles.Recepcion },
            roles.OrderBy(r => r).ToArray());
    }
}
