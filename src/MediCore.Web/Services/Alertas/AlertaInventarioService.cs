using System.Globalization;
using MediCore.Web.Authorization;
using MediCore.Web.Data;
using MediCore.Web.Services.Inventario;
using MediCore.Web.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediCore.Web.Services.Alertas;

public class AlertaInventarioService(
    AppDbContext db, INotificacionService notificaciones, TimeProvider reloj, IOptions<InventarioOpciones> opciones)
    : IAlertaInventarioService
{
    // Un aviso que todavía no se ha enviado a nadie: lo que se escribe en la bandeja y cómo se reconoce (clave) para no repetirlo.
    private record AvisoPendiente(string Tipo, string Clave, string Mensaje, string EntidadTipo, string EntidadId);

    public async Task<AlertasDeInventario> ObtenerAsync(CancellationToken cancellationToken = default)
    {
        var hoy = ReglasDeInventario.Hoy(reloj);
        var diasAviso = opciones.Value.DiasAvisoEfectivos;

        // Solo medicamentos activos: uno dado de baja ya no se surte ni se vigila (T-39).
        var medicamentos = await db.Medicamentos
            .AsNoTracking()
            .Where(m => m.Activo)
            .Select(m => new { m.Id, m.Nombre, m.StockMinimo })
            .ToListAsync(cancellationToken);

        // Dos consultas en total, no una por medicamento: todos los lotes de los medicamentos activos con sus existencias ya sumadas.
        var lotes = await LecturaDeExistencias.LeerLotesAsync(db, l => l.Medicamento.Activo, cancellationToken);
        var porMedicamento = lotes.ToLookup(l => l.MedicamentoId);

        var stock = new List<AlertaDeStock>();
        var caducidad = new List<AlertaDeCaducidad>();

        foreach (var medicamento in medicamentos)
        {
            var suyos = porMedicamento[medicamento.Id].ToList();

            // Mismas reglas que la lista de Farmacia (5A): disponible = lotes vigentes; llegar al mínimo (o menos) ya es alerta.
            var (disponible, vencidas) = ReglasDeInventario.Sumar(suyos, hoy);
            var nivel = ReglasDeInventario.NivelDe(disponible, medicamento.StockMinimo);
            if (nivel != NivelDeStock.Normal)
            {
                stock.Add(new AlertaDeStock(medicamento.Id, medicamento.Nombre, disponible, medicamento.StockMinimo, vencidas, nivel));
            }

            // Un lote sin unidades no se vigila: ya no hay nada que caduque. Uno vencido tampoco: RF-27 habla de lotes "próximos" a caducar.
            foreach (var lote in suyos.Where(l => l.Unidades > 0 && ReglasDeInventario.EstadoDe(l.FechaCaducidad, hoy, diasAviso) == EstadoDeLote.PorCaducar))
            {
                caducidad.Add(new AlertaDeCaducidad(
                    medicamento.Id, medicamento.Nombre, lote.Id, lote.NumeroLote, lote.FechaCaducidad, lote.Unidades,
                    lote.FechaCaducidad.DayNumber - hoy.DayNumber));
            }
        }

        return new AlertasDeInventario(
            hoy,
            diasAviso,
            // Lo más grave primero: sin existencias antes que stock bajo, y lo que caduca antes, antes.
            stock.OrderByDescending(a => a.Nivel).ThenBy(a => a.Nombre).ToList(),
            caducidad.OrderBy(a => a.FechaCaducidad).ThenBy(a => a.Medicamento).ThenBy(a => a.LoteId).ToList());
    }

    public async Task<ResumenDeAvisos> GenerarAvisosAsync(CancellationToken cancellationToken = default)
    {
        var alertas = await ObtenerAsync(cancellationToken);
        var avisos = ConstruirAvisos(alertas);
        if (avisos.Count == 0)
        {
            return new ResumenDeAvisos(0, 0, 0, 0);
        }

        var destinatarios = await ObtenerDestinatariosAsync(cancellationToken);
        if (destinatarios.Count == 0)
        {
            return new ResumenDeAvisos(avisos.Count, 0, 0, 0);
        }

        // Qué se envió ya hoy, leído o sin leer, en UNA consulta. La clave lleva la fecha, así que "ya existe" significa "ya se avisó hoy".
        // El servicio de notificaciones solo mira las SIN LEER; sin esta revisión, un aviso leído por la mañana se crearía otra vez a la tarde.
        var claves = avisos.Select(a => a.Clave).ToList();
        var yaEnviados = (await db.Notificaciones
                .AsNoTracking()
                .Where(n => destinatarios.Contains(n.UsuarioDestinoId) && n.ClaveDeduplicacion != null && claves.Contains(n.ClaveDeduplicacion))
                .Select(n => new { n.UsuarioDestinoId, n.ClaveDeduplicacion })
                .ToListAsync(cancellationToken))
            .Select(n => (n.UsuarioDestinoId, Clave: n.ClaveDeduplicacion!))
            .ToHashSet();

        var creados = 0;
        var yaAvisados = 0;

        // Cada aviso se guarda por separado (no en una sola transacción): si algo falla a la mitad, lo ya enviado sigue valiendo y la
        // siguiente revisión completa lo que faltó, porque nada se repite.
        foreach (var aviso in avisos)
        {
            foreach (var destinatario in destinatarios)
            {
                if (yaEnviados.Contains((destinatario, aviso.Clave)))
                {
                    yaAvisados++;
                    continue;
                }

                // Si otro proceso lo creó justo ahora, CrearAsync responde false (índice único) y se cuenta como ya avisado.
                var creada = await notificaciones.CrearAsync(
                    destinatario, aviso.Tipo, aviso.Mensaje, aviso.Clave, aviso.EntidadTipo, aviso.EntidadId, cancellationToken);

                if (creada)
                {
                    creados++;
                }
                else
                {
                    yaAvisados++;
                }
            }
        }

        return new ResumenDeAvisos(avisos.Count, destinatarios.Count, creados, yaAvisados);
    }

    /// <summary>Usuarios activos con rol Farmacia o Administrador (los dos que ven las alertas en CU-10). Es una suposición de T-42, fácil de cambiar aquí.</summary>
    private async Task<List<string>> ObtenerDestinatariosAsync(CancellationToken cancellationToken) =>
        await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where u.Activo && (r.Name == Roles.Farmacia || r.Name == Roles.Administrador)
                select u.Id)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);

    private static List<AvisoPendiente> ConstruirAvisos(AlertasDeInventario alertas)
    {
        // La fecha va en la clave: eso es lo que limita los avisos a uno por situación y por día (T-42). El nivel también, para que
        // pasar de "stock bajo" a "sin existencias" el mismo día sí se avise, porque es una situación distinta.
        var dia = alertas.Fecha.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var avisos = new List<AvisoPendiente>();

        foreach (var alerta in alertas.Stock)
        {
            avisos.Add(new AvisoPendiente(
                TiposNotificacion.StockMinimo,
                $"{TiposNotificacion.StockMinimo}:{alerta.MedicamentoId}:{alerta.Nivel}:{dia}",
                MensajeDeStock(alerta),
                "Medicamento",
                alerta.MedicamentoId.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var alerta in alertas.Caducidad)
        {
            avisos.Add(new AvisoPendiente(
                TiposNotificacion.CaducidadProxima,
                $"{TiposNotificacion.CaducidadProxima}:{alerta.LoteId}:{dia}",
                MensajeDeCaducidad(alerta),
                "Lote",
                alerta.LoteId.ToString(CultureInfo.InvariantCulture)));
        }

        return avisos;
    }

    // Los mensajes solo llevan datos del inventario, nunca de pacientes (RNF-03).
    private static string MensajeDeStock(AlertaDeStock alerta)
    {
        var texto = alerta.Nivel == NivelDeStock.SinExistencias
            ? $"Sin existencias: {alerta.Nombre} no tiene unidades disponibles (mínimo {alerta.StockMinimo})."
            : $"Stock bajo: {alerta.Nombre} tiene {Unidades(alerta.Disponible, "disponible", "disponibles")} (mínimo {alerta.StockMinimo}).";

        return alerta.Vencidas > 0
            ? $"{texto} Las unidades vencidas no cuentan (hay {alerta.Vencidas})."
            : texto;
    }

    private static string MensajeDeCaducidad(AlertaDeCaducidad alerta)
    {
        var cuando = alerta.DiasRestantes switch
        {
            0 => "hoy",
            1 => "mañana",
            _ => $"el {alerta.FechaCaducidad.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} (en {alerta.DiasRestantes} días)",
        };

        return $"El lote {alerta.NumeroLote} de {alerta.Medicamento} caduca {cuando} y tiene {Unidades(alerta.Unidades, "en existencia", "en existencia")}.";
    }

    // "1 unidad disponible" / "5 unidades disponibles": el adjetivo concuerda en número.
    private static string Unidades(int cantidad, string singular, string plural) =>
        cantidad == 1 ? $"1 unidad {singular}" : $"{cantidad.ToString(CultureInfo.InvariantCulture)} unidades {plural}";
}
