namespace MediCore.Web.Domain.Entities;

/// <summary>
/// Un medicamento del catálogo de farmacia (RF-22). La presentación va en el nombre ("Paracetamol 500 mg tabletas"): el documento no pide
/// separarla. No guarda cuántas unidades hay: las existencias se CALCULAN sumando los movimientos de sus lotes (RF-25, decisión T-38).
/// No se borra: se da de baja con <see cref="Activo"/> = false, y solo si ya no le quedan existencias.
/// </summary>
public class Medicamento
{
    public int Id { get; set; }

    /// <summary>Nombre que se ve en pantalla. Único en el catálogo.</summary>
    public string Nombre { get; set; } = string.Empty;

    /// <summary>
    /// Cantidad a partir de la cual se avisa que el medicamento escasea (RF-27): se alerta cuando lo disponible es igual o menor a este número.
    /// Cero es válido: solo avisa cuando se agota.
    /// </summary>
    public int StockMinimo { get; set; }

    public bool Activo { get; set; } = true;

    public List<Lote> Lotes { get; set; } = [];
}
