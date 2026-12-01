using MediCore.Web.Domain.Entities;

namespace MediCore.Web.Services.Inventario;

/// <summary>Situación de un lote respecto a su fecha de caducidad (RN-05).</summary>
public enum EstadoDeLote
{
    Vigente = 1,
    PorCaducar = 2,
    Vencido = 3,
}

/// <summary>Qué tan abastecido está un medicamento frente a su stock mínimo (RF-27).</summary>
public enum NivelDeStock
{
    Normal = 1,

    /// <summary>Lo disponible es igual o menor al stock mínimo, pero todavía queda algo.</summary>
    Bajo = 2,

    SinExistencias = 3,
}

/// <summary>
/// Lo que la persona puede hacer sobre un lote. Se separan los dos sentidos del ajuste para que nadie tenga que escribir un número negativo.
/// El servicio las traduce a la clase de movimiento y al signo que se guardan.
/// </summary>
public enum OperacionDeInventario
{
    Entrada = 1,
    Salida = 2,
    AjusteAumenta = 3,
    AjusteDisminuye = 4,
}

/// <summary>Un lote con sus unidades actuales (la suma de sus movimientos). <see cref="Unidades"/> cuenta unidades físicas, estén vencidas o no.</summary>
public record LoteConExistencia(int Id, int MedicamentoId, string NumeroLote, DateOnly FechaCaducidad, int CantidadInicial, int Unidades);

/// <summary>
/// Las reglas puras del inventario: no tocan la base de datos, así que se prueban de forma directa. Las comparten la pantalla de
/// medicamentos, el registro de movimientos y las alertas.
/// </summary>
public static class ReglasDeInventario
{
    /// <summary>El día de hoy en la hora local del hospital. Con él se decide qué lotes están vencidos.</summary>
    public static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

    /// <summary>La hora local sin fracciones de segundo: es como se guarda (datetime2(0)).</summary>
    public static DateTime Ahora(TimeProvider reloj)
    {
        var ahora = reloj.GetLocalNow().DateTime;
        return new DateTime(ahora.Ticks - ahora.Ticks % TimeSpan.TicksPerSecond, ahora.Kind);
    }

    /// <summary>Un lote está vigente HASTA el final de su fecha de caducidad; vencido desde el día siguiente (decisión T-39).</summary>
    public static bool EstaVencido(DateOnly caducidad, DateOnly hoy) => caducidad < hoy;

    public static EstadoDeLote EstadoDe(DateOnly caducidad, DateOnly hoy, int diasAviso)
    {
        if (EstaVencido(caducidad, hoy))
        {
            return EstadoDeLote.Vencido;
        }

        return caducidad <= hoy.AddDays(diasAviso) ? EstadoDeLote.PorCaducar : EstadoDeLote.Vigente;
    }

    /// <summary>
    /// Alerta de stock mínimo (RF-27, decisión T-38): se avisa cuando lo disponible es IGUAL o MENOR al mínimo. Con mínimo cero solo avisa al agotarse.
    /// </summary>
    public static NivelDeStock NivelDe(int disponible, int stockMinimo)
    {
        if (disponible <= 0)
        {
            return NivelDeStock.SinExistencias;
        }

        return disponible <= stockMinimo ? NivelDeStock.Bajo : NivelDeStock.Normal;
    }

    /// <summary>
    /// Unidades disponibles para surtir: solo las de lotes vigentes. Las vencidas se cuentan aparte (RN-05).
    /// </summary>
    public static (int Disponible, int Vencidas) Sumar(IEnumerable<LoteConExistencia> lotes, DateOnly hoy)
    {
        var disponible = 0;
        var vencidas = 0;

        foreach (var lote in lotes)
        {
            if (EstaVencido(lote.FechaCaducidad, hoy))
            {
                vencidas += lote.Unidades;
            }
            else
            {
                disponible += lote.Unidades;
            }
        }

        return (disponible, vencidas);
    }

    /// <summary>
    /// Recomendación de surtido (RF-28): el lote VIGENTE con unidades que caduca primero, para que lo más próximo a vencer salga antes.
    /// Los lotes vencidos nunca se recomiendan (RN-05). Ante la misma fecha gana el lote registrado antes. Nulo si no hay ninguno.
    /// </summary>
    public static LoteConExistencia? ElegirLoteParaSurtir(IEnumerable<LoteConExistencia> lotes, DateOnly hoy) =>
        lotes
            .Where(l => l.Unidades > 0 && !EstaVencido(l.FechaCaducidad, hoy))
            .OrderBy(l => l.FechaCaducidad)
            .ThenBy(l => l.Id)
            .FirstOrDefault();
}

/// <summary>Textos en español para mostrar en pantalla.</summary>
public static class TextosDeInventario
{
    public static string Nombre(EstadoDeLote estado) => estado switch
    {
        EstadoDeLote.Vigente => "Vigente",
        EstadoDeLote.PorCaducar => "Por caducar",
        EstadoDeLote.Vencido => "Vencido",
        _ => estado.ToString(),
    };

    public static string Nombre(NivelDeStock nivel) => nivel switch
    {
        NivelDeStock.Normal => "Normal",
        NivelDeStock.Bajo => "Stock bajo",
        NivelDeStock.SinExistencias => "Sin existencias",
        _ => nivel.ToString(),
    };

    public static string Nombre(TipoMovimiento tipo) => tipo switch
    {
        TipoMovimiento.Entrada => "Entrada",
        TipoMovimiento.Salida => "Salida",
        TipoMovimiento.Ajuste => "Ajuste",
        _ => tipo.ToString(),
    };

    /// <summary>Todas las operaciones, en el orden en que se ofrecen en la lista desplegable.</summary>
    public static IReadOnlyList<OperacionDeInventario> Operaciones { get; } =
        [OperacionDeInventario.Entrada, OperacionDeInventario.Salida, OperacionDeInventario.AjusteAumenta, OperacionDeInventario.AjusteDisminuye];

    public static string Nombre(OperacionDeInventario operacion) => operacion switch
    {
        OperacionDeInventario.Entrada => "Entrada (llegan unidades)",
        OperacionDeInventario.Salida => "Salida (se surten unidades)",
        OperacionDeInventario.AjusteAumenta => "Ajuste: sumar unidades",
        OperacionDeInventario.AjusteDisminuye => "Ajuste: restar unidades",
        _ => operacion.ToString(),
    };
}
