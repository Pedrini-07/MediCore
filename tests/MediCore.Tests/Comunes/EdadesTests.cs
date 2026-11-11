using MediCore.Web.Services.Pacientes;

namespace MediCore.Tests.Comunes;

/// <summary>La edad se calcula (no se guarda). No necesita base de datos.</summary>
public class EdadesTests
{
    [Theory]
    [InlineData(1990, 5, 17, 2026, 5, 17, 36)]   // hoy es su cumpleaños: ya cumplió
    [InlineData(1990, 5, 17, 2026, 5, 16, 35)]   // falta un día para cumplir
    [InlineData(1990, 12, 31, 2026, 1, 1, 35)]   // cumpleaños al final del año
    [InlineData(2026, 11, 9, 2026, 11, 9, 0)]    // nació hoy
    [InlineData(2026, 3, 1, 2026, 11, 9, 0)]     // menor de un año
    [InlineData(2000, 2, 29, 2028, 2, 29, 28)]   // nació un 29 de febrero y el año es bisiesto
    [InlineData(2000, 2, 29, 2026, 2, 28, 26)]   // en años no bisiestos cumple el 28 de febrero
    [InlineData(2000, 2, 29, 2026, 2, 27, 25)]   // ...y el día anterior todavía no cumple
    public void Calcula_los_anios_cumplidos(int anioNac, int mesNac, int diaNac, int anioHoy, int mesHoy, int diaHoy, int esperada)
    {
        var edad = Edades.Calcular(new DateOnly(anioNac, mesNac, diaNac), new DateOnly(anioHoy, mesHoy, diaHoy));

        Assert.Equal(esperada, edad);
    }

    [Fact]
    public void Una_fecha_de_nacimiento_futura_nunca_da_una_edad_negativa()
    {
        Assert.Equal(0, Edades.Calcular(new DateOnly(2030, 1, 1), new DateOnly(2026, 11, 9)));
    }
}
