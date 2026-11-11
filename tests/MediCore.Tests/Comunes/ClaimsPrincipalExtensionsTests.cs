using System.Security.Claims;
using MediCore.Web.Authorization;

namespace MediCore.Tests.Comunes;

/// <summary>El menú y las pantallas usan los mismos grupos de roles que los controladores. No necesita base de datos.</summary>
public class ClaimsPrincipalExtensionsTests
{
    private static ClaimsPrincipal ConRol(params string[] roles) =>
        new(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), authenticationType: "prueba"));

    [Fact]
    public void Acepta_el_mismo_texto_que_Authorize_con_roles_separados_por_comas()
    {
        Assert.True(ConRol(Roles.Medico).EstaEnAlgunRol(GruposDeRoles.ConsultaPacientes));
        Assert.True(ConRol(Roles.Recepcion).EstaEnAlgunRol($"{Roles.Administrador}, {Roles.Recepcion}")); // con espacios
        Assert.False(ConRol(Roles.Farmacia).EstaEnAlgunRol(GruposDeRoles.ConsultaPacientes));
        Assert.False(ConRol(Roles.Farmacia).EstaEnAlgunRol(string.Empty));
    }

    [Fact]
    public void Quien_tiene_varios_roles_entra_si_alguno_esta_en_el_grupo()
    {
        Assert.True(ConRol(Roles.Farmacia, Roles.Enfermeria).EstaEnAlgunRol(GruposDeRoles.ConsultaPacientes));
    }

    [Fact]
    public void Los_grupos_de_roles_siguen_la_matriz_de_permisos()
    {
        // Pacientes (sección 3 de docs/decisiones.md): consultan Administrador, Recepción, Médico y Enfermería; Farmacia y Dirección no.
        var pacientes = GruposDeRoles.ConsultaPacientes.Split(',').OrderBy(r => r).ToArray();
        Assert.Equal(
            new[] { Roles.Administrador, Roles.Enfermeria, Roles.Medico, Roles.Recepcion }.OrderBy(r => r).ToArray(),
            pacientes);

        // Médicos y especialidades: Administrador, Recepción y Médico.
        var personal = GruposDeRoles.ConsultaPersonalMedico.Split(',').OrderBy(r => r).ToArray();
        Assert.Equal(
            new[] { Roles.Administrador, Roles.Medico, Roles.Recepcion }.OrderBy(r => r).ToArray(),
            personal);
    }
}
