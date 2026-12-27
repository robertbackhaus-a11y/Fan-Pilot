namespace LuefterPilot.Core.Hardware;

/// <summary>
/// Sorgt dafür, dass ein unveränderter Lüfterwert regelmäßig neu in den Chip geschrieben wird.
/// LibreHardwareMonitor schreibt nur, wenn sich der Wert ändert, und verwirft einen Schreibzugriff
/// stillschweigend, wenn ein anderes Programm gerade den ISA-Bus belegt. Ohne Wiederholung bliebe
/// ein verlorener Wert (z. B. 100 % beim Not-Aus) dauerhaft verloren, ebenso ein fester Wert,
/// den das BIOS nach dem Standby zurückgesetzt hat.
/// </summary>
public sealed class ControlRefresher
{
    public const double RefreshSeconds = 5;
    /// <summary>Unhörbar kleine Abweichung, die für LibreHardwareMonitor als neuer Wert zählt.</summary>
    public const float Nudge = 0.001f;

    private readonly Dictionary<string, (float percent, bool nudged, double writtenAt)> _last = new();

    /// <summary>Wert, der an LibreHardwareMonitor gehen soll.</summary>
    /// <param name="now">Fortlaufende Zeit in Sekunden.</param>
    public float Next(string controlId, float percent, double now)
    {
        if (!_last.TryGetValue(controlId, out var last) || last.percent != percent)
            last = (percent, false, now);
        else if (now - last.writtenAt >= RefreshSeconds)
            last = (percent, !last.nudged, now);
        _last[controlId] = last;
        return last.nudged ? percent + Nudge : percent;
    }

    public void Forget(string controlId) => _last.Remove(controlId);
}
