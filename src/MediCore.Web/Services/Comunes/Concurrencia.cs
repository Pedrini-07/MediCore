using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Web.Services.Comunes;

/// <summary>
/// Ayuda común para las operaciones donde dos personas pueden actuar sobre lo mismo al mismo tiempo (programar una hora,
/// cancelar o atender una cita). La usan CitaService y ConsultaService, para tener UNA sola definición de "perdió la carrera".
/// </summary>
public static class Concurrencia
{
    /// <summary>
    /// ¿Perdió esta operación una carrera con otra? SQL Server avisa de dos maneras: eligiéndola como "víctima" de un bloqueo mutuo
    /// (error 1205) o rechazando un duplicado del índice único (errores 2601 y 2627). Cualquier otro error SÍ debe salir como error.
    /// <see cref="DbUpdateConcurrencyException"/> (la fila cambió desde que se leyó) NO entra aquí: cada servicio la atiende aparte.
    /// </summary>
    public static bool EsConflicto(Exception excepcion)
    {
        Exception? actual = excepcion;
        while (actual is not null)
        {
            if (actual is SqlException { Number: 1205 or 2601 or 2627 })
            {
                return true;
            }

            actual = actual.InnerException;
        }

        return false;
    }

    /// <summary>
    /// ¿Rechazó la base de datos un valor repetido de un índice único (errores 2601 y 2627)? A diferencia de <see cref="EsConflicto"/>,
    /// NO incluye el bloqueo mutuo (1205): ese error ya deshizo la transacción completa, así que quien la tiene abierta no puede seguir.
    /// Un duplicado, en cambio, solo rechaza esa instrucción y la transacción continúa; por eso es el que puede tratarse "en el sitio".
    /// </summary>
    public static bool EsClaveDuplicada(Exception excepcion)
    {
        Exception? actual = excepcion;
        while (actual is not null)
        {
            if (actual is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }

            actual = actual.InnerException;
        }

        return false;
    }

    /// <summary>¿Fue un conflicto de concurrencia de cualquiera de los dos tipos (fila modificada por otra persona, o carrera en SQL Server)?</summary>
    public static bool EsConflictoOFilaCambiada(Exception excepcion) =>
        excepcion is DbUpdateConcurrencyException || EsConflicto(excepcion);
}
