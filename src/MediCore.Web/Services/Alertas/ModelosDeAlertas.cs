using MediCore.Web.Services.Inventario;

namespace MediCore.Web.Services.Alertas;

/// <summary>
/// Un medicamento activo cuyo stock llegó al mínimo o por debajo (RF-27). <see cref="Disponible"/> cuenta solo lotes vigentes;
/// <see cref="Vencidas"/> son unidades de lotes vencidos, que no se pueden surtir, y se muestran para que se vea que siguen en el estante.
/// <see cref="Nivel"/> es <see cref="NivelDeStock.Bajo"/> o <see cref="NivelDeStock.SinExistencias"/>, nunca Normal.
/// </summary>
public record AlertaDeStock(int MedicamentoId, string Nombre, int Disponible, int StockMinimo, int Vencidas, NivelDeStock Nivel);

/// <summary>Un lote vigente, con unidades, que caduca dentro del plazo de aviso (RF-27). <see cref="DiasRestantes"/> es 0 si caduca hoy.</summary>
public record AlertaDeCaducidad(
    int MedicamentoId, string Medicamento, int LoteId, string NumeroLote, DateOnly FechaCaducidad, int Unidades, int DiasRestantes);

/// <summary>Todas las alertas de inventario de un día (CU-10). <see cref="DiasAviso"/> es el plazo con el que se calcularon.</summary>
public record AlertasDeInventario(
    DateOnly Fecha, int DiasAviso, IReadOnlyList<AlertaDeStock> Stock, IReadOnlyList<AlertaDeCaducidad> Caducidad)
{
    public int Total => Stock.Count + Caducidad.Count;
}

/// <summary>
/// Lo que pasó en una revisión. <see cref="Creados"/> son los avisos nuevos; <see cref="YaAvisados"/> los que no hizo falta crear porque ese
/// destinatario ya recibió el de hoy. Entre los dos suman <see cref="Alertas"/> por <see cref="Destinatarios"/>.
/// Si no había alertas, <see cref="Destinatarios"/> es 0 porque ni siquiera se buscaron.
/// </summary>
public record ResumenDeAvisos(int Alertas, int Destinatarios, int Creados, int YaAvisados);
