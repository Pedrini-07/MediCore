using System.Text.Json;
using MediCore.Web.Services.Alertas;
using MediCore.Web.Services.Dashboard;
using MediCore.Web.Services.Hospitalizaciones;

namespace MediCore.Web.ViewModels.Dashboard;

/// <summary>
/// Un conjunto de valores que se dibuja en una gráfica. <see cref="Color"/> no es un color sino un ROL ("principal", "secundario" o
/// "apagado"): dashboard.js lo traduce a los colores de site.css, así la paleta vive en un solo lugar.
/// </summary>
public record SerieDeGrafica(string Nombre, string Color, IReadOnlyList<int> Valores);

/// <summary>
/// Lo que necesita dashboard.js para dibujar una gráfica con Chart.js. Los números salen de los mismos datos que muestran las
/// cifras de la página: la gráfica nunca calcula nada por su cuenta, solo dibuja (riesgo R4).
/// </summary>
public record DatosDeGrafica(IReadOnlyList<string> Etiquetas, IReadOnlyList<SerieDeGrafica> Series, bool Apilada, string Unidad)
{
    private static readonly JsonSerializerOptions OpcionesDeJson = new(JsonSerializerDefaults.Web);

    /// <summary>El JSON que viaja en el atributo data-grafica del lienzo. Razor lo codifica al escribirlo en el HTML.</summary>
    public string AJson() => JsonSerializer.Serialize(this, OpcionesDeJson);

    /// <summary>Lo más que se dibuja en la gráfica de existencias críticas; la tabla de debajo siempre trae todas.</summary>
    public const int MaximoDeMedicamentosGraficados = 10;

    public static DatosDeGrafica DeCitas(IndicadoresDeCitas citas) => new(
        ["Programadas", "Atendidas", "Canceladas"],
        [new SerieDeGrafica("Citas", "principal", [citas.Programadas, citas.Atendidas, citas.Canceladas])],
        Apilada: false,
        Unidad: "citas");

    public static DatosDeGrafica DeCamas(OcupacionDeCamas camas) => new(
        ["Camas"],
        [
            new SerieDeGrafica("Ocupadas", "principal", [camas.Ocupadas]),
            new SerieDeGrafica("Libres", "secundario", [camas.Libres]),
            new SerieDeGrafica("Fuera de servicio", "apagado", [camas.FueraDeServicio]),
        ],
        Apilada: true,
        Unidad: "camas");

    /// <summary>Toma los primeros medicamentos de la lista, que ya viene del más grave al menos grave.</summary>
    public static DatosDeGrafica DeExistencias(ExistenciasCriticas existencias)
    {
        var graficados = existencias.Medicamentos.Take(MaximoDeMedicamentosGraficados).ToList();

        return new DatosDeGrafica(
            graficados.Select(m => m.Nombre).ToList(),
            [
                new SerieDeGrafica("Disponibles", "principal", graficados.Select(m => m.Disponible).ToList()),
                new SerieDeGrafica("Stock mínimo", "apagado", graficados.Select(m => m.StockMinimo).ToList()),
            ],
            Apilada: false,
            Unidad: "unidades");
    }
}
