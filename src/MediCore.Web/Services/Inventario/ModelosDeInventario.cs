using MediCore.Web.Domain.Entities;
using MediCore.Web.Services.Comunes;

namespace MediCore.Web.Services.Inventario;

/// <summary>
/// Un medicamento en la lista. <see cref="Disponible"/> son las unidades de lotes vigentes (lo que se puede surtir);
/// <see cref="Vencidas"/> son las de lotes vencidos, que siguen en el estante hasta que se descarten con un ajuste.
/// </summary>
public record MedicamentoResumen(int Id, string Nombre, int StockMinimo, bool Activo, int Disponible, int Vencidas, int LotesPorCaducar)
{
    public NivelDeStock Nivel => ReglasDeInventario.NivelDe(Disponible, StockMinimo);
}

/// <summary>Un lote dentro del detalle de su medicamento. <see cref="Sugerido"/> marca el que conviene surtir primero (RF-28).</summary>
public record LoteDeMedicamento(
    int Id, string NumeroLote, DateOnly FechaCaducidad, int CantidadInicial, int Unidades, EstadoDeLote Estado, bool Sugerido);

/// <summary>Un renglón del historial de movimientos. <see cref="Cantidad"/> lleva signo: positiva suma y negativa resta.</summary>
public record MovimientoDeLista(long Id, DateTime Fecha, string NumeroLote, TipoMovimiento Tipo, int Cantidad, string Usuario, string? Observacion);

/// <summary>El medicamento con sus lotes y su historial, para la pantalla de detalle.</summary>
public record DetalleDeMedicamento(
    int Id,
    string Nombre,
    int StockMinimo,
    bool Activo,
    int Disponible,
    int Vencidas,
    int DiasAviso,
    bool IncluyeAgotados,
    IReadOnlyList<LoteDeMedicamento> Lotes,
    Paginado<MovimientoDeLista> Movimientos)
{
    public NivelDeStock Nivel => ReglasDeInventario.NivelDe(Disponible, StockMinimo);

    /// <summary>El lote que se recomienda surtir primero; nulo si no hay ninguno vigente con unidades.</summary>
    public LoteDeMedicamento? LoteSugerido => Lotes.FirstOrDefault(l => l.Sugerido);
}

/// <summary>Datos para crear o editar un medicamento. El servicio los limpia y valida; no confía en el formulario.</summary>
public record DatosMedicamento(string Nombre, int StockMinimo);

/// <summary>Datos para dar de alta un lote. <paramref name="Unidades"/> es la cantidad inicial; se registra como su primera entrada.</summary>
public record DatosDeLote(int MedicamentoId, string NumeroLote, DateOnly? FechaCaducidad, int Unidades);

/// <summary>Un lote con lo necesario para mostrar el formulario de movimientos.</summary>
public record DetalleDeLote(
    int Id, int MedicamentoId, string MedicamentoNombre, bool MedicamentoActivo, string NumeroLote, DateOnly FechaCaducidad, int Unidades, EstadoDeLote Estado);
