namespace MediCore.Tests.Helpers;

/// <summary>
/// Reloj de pruebas que siempre marca la misma hora local. Así se pueden probar reglas que dependen
/// del tiempo (citas, caducidades) sin esperar ni depender de la hora real.
/// </summary>
public sealed class RelojFijo(DateTime ahoraLocal) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() =>
        new(DateTime.SpecifyKind(ahoraLocal, DateTimeKind.Utc));

    // La zona "local" de este reloj es UTC, de modo que GetLocalNow() devuelve exactamente ahoraLocal.
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
