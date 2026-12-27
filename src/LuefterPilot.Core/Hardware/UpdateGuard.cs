namespace LuefterPilot.Core.Hardware;

/// <summary>
/// Kapselt das Auslesen einzelner Geräte: Antwortet eines nicht (z. B. ein USB-Gerät), bleiben
/// die anderen nutzbar. Nach wiederholten Fehlern wird das Gerät nur noch alle
/// <see cref="RetrySeconds"/> versucht, damit seine Zeitüberschreitung (bei USB mehrere
/// Sekunden) nicht jeden Durchlauf der Regelschleife ausbremst.
/// </summary>
public sealed class UpdateGuard
{
    public const double RetrySeconds = 5;

    private readonly Dictionary<object, (int errors, double retryAt)> _failed = new();
    private readonly Func<double> _clock;

    /// <param name="clock">Fortlaufende Zeit in Sekunden.</param>
    public UpdateGuard(Func<double> clock) => _clock = clock;

    /// <summary>Der letzte Leseversuch ist gescheitert, die Messwerte des Geräts sind veraltet.</summary>
    public bool IsFailed(object device) => _failed.ContainsKey(device);

    /// <summary>Liest ein Gerät aus. Liefert den Fehler oder null (gelesen bzw. noch in der Wartezeit).</summary>
    public Exception? Run(object device, Action update)
    {
        var known = _failed.TryGetValue(device, out var f);
        if (known && _clock() < f.retryAt) return null;
        try
        {
            update();
            _failed.Remove(device);
            return null;
        }
        catch (Exception ex)
        {
            var errors = known ? f.errors + 1 : 1;
            _failed[device] = (errors, errors < 2 ? 0 : _clock() + RetrySeconds);
            return ex;
        }
    }
}
