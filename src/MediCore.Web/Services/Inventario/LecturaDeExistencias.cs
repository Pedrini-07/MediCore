using System.Linq.Expressions;
using MediCore.Web.Data;
using MediCore.Web.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Inventario;

/// <summary>
/// La única consulta que calcula "cuántas unidades tiene cada lote" (RF-25): la suma de sus movimientos. La usan el catálogo de medicamentos
/// y, más adelante, las alertas, así todos hablan de las mismas existencias.
/// </summary>
internal static class LecturaDeExistencias
{
    /// <summary>Los lotes que cumplan el filtro, del que caduca primero al último, cada uno con sus unidades actuales.</summary>
    public static Task<List<LoteConExistencia>> LeerLotesAsync(
        AppDbContext db, Expression<Func<Lote, bool>> filtro, CancellationToken cancellationToken) =>
        db.Lotes
            .AsNoTracking()
            .Where(filtro)
            .OrderBy(l => l.FechaCaducidad)
            .ThenBy(l => l.Id)
            .Select(l => new LoteConExistencia(
                l.Id,
                l.MedicamentoId,
                l.NumeroLote,
                l.FechaCaducidad,
                l.CantidadInicial,
                l.Movimientos.Sum(m => (int?)m.Cantidad) ?? 0))
            .ToListAsync(cancellationToken);
}
