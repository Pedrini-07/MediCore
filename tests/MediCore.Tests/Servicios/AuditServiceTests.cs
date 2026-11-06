using MediCore.Tests.Helpers;
using MediCore.Web.Services.Auditoria;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Tests.Servicios;

/// <summary>RF-34 / RNF-11: las acciones críticas quedan registradas con usuario, acción, entidad, fecha y detalle.</summary>
public class AuditServiceTests(TestDatabase db) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Registra_la_accion_con_la_hora_local_del_reloj()
    {
        var entidadId = Guid.NewGuid().ToString("N");
        var reloj = new RelojFijo(new DateTime(2026, 11, 6, 9, 30, 0));

        await using (var escritura = db.CrearContexto())
        {
            var servicio = new AuditService(escritura, reloj);
            await servicio.RegistrarAsync(null, "ACCION_DE_PRUEBA", "EntidadDePrueba", entidadId, "detalle de prueba");
        }

        await using var lectura = db.CrearContexto();
        var registro = await lectura.RegistrosAuditoria.SingleAsync(a => a.EntidadId == entidadId);
        Assert.Equal("ACCION_DE_PRUEBA", registro.Accion);
        Assert.Equal("EntidadDePrueba", registro.Entidad);
        Assert.Equal("detalle de prueba", registro.Detalle);
        Assert.Null(registro.UsuarioId);
        Assert.Equal(new DateTime(2026, 11, 6, 9, 30, 0), registro.Fecha);
    }

    [Fact]
    public async Task Un_detalle_demasiado_largo_se_recorta_en_lugar_de_fallar()
    {
        var entidadId = Guid.NewGuid().ToString("N");
        var reloj = new RelojFijo(new DateTime(2026, 11, 6, 9, 30, 0));

        await using (var escritura = db.CrearContexto())
        {
            var servicio = new AuditService(escritura, reloj);
            await servicio.RegistrarAsync(null, "ACCION_DE_PRUEBA", "EntidadDePrueba", entidadId, new string('x', 5000));
        }

        await using var lectura = db.CrearContexto();
        var registro = await lectura.RegistrosAuditoria.SingleAsync(a => a.EntidadId == entidadId);
        Assert.Equal(2000, registro.Detalle!.Length);
    }
}
