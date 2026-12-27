using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace LuefterPilot.Core.Hardware;

/// <summary>
/// Zugriff auf Sensoren und Lüfter über LibreHardwareMonitorLib.
/// Deckt u. a. Nuvoton/ITE Super-I/O-Chips auf ASUS-Boards, den ASUS-EC
/// (z. B. "Water In", "T_Sensor"), CPU/GPU und Aquacomputer-Controller ab.
/// Benötigt Administratorrechte.
/// </summary>
public sealed class LhmBackend : IHardwareBackend
{
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsStorageEnabled = true,
        IsMemoryEnabled = true, // RAM-Temperaturen (SPD-Sensoren der DIMMs)
    };

    private readonly Dictionary<string, ISensor> _sensors = new();
    private readonly HashSet<string> _touched = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly UpdateGuard _guard;
    private readonly ControlRefresher _refresher = new();
    private List<SensorInfo> _sensorInfos = new();
    private List<ControlInfo> _controlInfos = new();
    private bool _open;

    public LhmBackend() => _guard = new UpdateGuard(() => _clock.Elapsed.TotalSeconds);

    public IReadOnlyList<SensorInfo> Sensors => _sensorInfos;
    public IReadOnlyList<ControlInfo> Controls => _controlInfos;

    public void Open()
    {
        _computer.Open();
        _open = true;
        Update();
        Rebuild();
    }

    /// <summary>
    /// Liest alle Geräte aus. Fällt eines aus, liefern nur seine Sensoren keinen Wert mehr;
    /// eine Ausnahme gibt es erst, wenn gar kein Gerät mehr antwortet.
    /// </summary>
    public void Update()
    {
        Exception? error = null;
        var anyOk = false;
        foreach (var hw in All(_computer.Hardware))
        {
            error = _guard.Run(hw, hw.Update) ?? error;
            anyOk |= !_guard.IsFailed(hw);
        }
        if (!anyOk && error is not null)
            throw new InvalidOperationException("Kein Gerät antwortet: " + error.Message, error);
    }

    private static IEnumerable<IHardware> All(IEnumerable<IHardware> list)
    {
        foreach (var hw in list)
        {
            yield return hw;
            foreach (var sub in All(hw.SubHardware))
                yield return sub;
        }
    }

    private void Rebuild()
    {
        _sensors.Clear();
        var infos = new List<SensorInfo>();
        var controls = new List<ControlInfo>();

        foreach (var hw in All(_computer.Hardware))
        {
            foreach (var s in hw.Sensors)
            {
                SensorKind? kind = s.SensorType switch
                {
                    SensorType.Temperature => SensorKind.Temperature,
                    SensorType.Fan => SensorKind.Fan,
                    SensorType.Control => SensorKind.Control,
                    SensorType.Flow => SensorKind.Flow,
                    SensorType.Level => SensorKind.Level,
                    _ => null,
                };
                if (kind is null) continue;
                var id = s.Identifier.ToString();
                _sensors[id] = s;
                infos.Add(new SensorInfo(id, s.Name, hw.Name, kind.Value, hw.HardwareType.ToString()));
            }

            foreach (var c in hw.Sensors.Where(s => s.SensorType == SensorType.Control && s.Control != null))
            {
                // Super-I/O: Control #n gehört zu Fan #n (gleicher Index, gleicher Chip).
                var fan = hw.Sensors.FirstOrDefault(f => f.SensorType == SensorType.Fan && f.Index == c.Index);
                controls.Add(new ControlInfo(c.Identifier.ToString(), c.Name, hw.Name, fan?.Identifier.ToString()));
            }
        }

        _sensorInfos = infos;
        _controlInfos = controls;
    }

    public float? GetValue(string sensorId) =>
        // Ein ausgefallenes Gerät behält in LibreHardwareMonitor seine alten Werte: nicht verwenden.
        _sensors.TryGetValue(sensorId, out var s) && !_guard.IsFailed(s.Hardware) ? s.Value : null;

    public void SetControl(string controlId, float percent)
    {
        if (!_sensors.TryGetValue(controlId, out var s) || s.Control is not { } c) return;
        _touched.Add(controlId); // vor dem Schreiben: auch nach einem Fehler dabei zurückgeben
        var value = Math.Clamp(percent, c.MinSoftwareValue, c.MaxSoftwareValue);
        c.SetSoftware(_refresher.Next(controlId, value, _clock.Elapsed.TotalSeconds));
    }

    public void ResetControl(string controlId)
    {
        _refresher.Forget(controlId);
        if (_sensors.TryGetValue(controlId, out var s) && s.Control is { } c)
            c.SetDefault();
        _touched.Remove(controlId);
    }

    public void ResetAll()
    {
        foreach (var id in _touched.ToList())
        {
            try { ResetControl(id); } catch { /* weiter mit den anderen */ }
        }
    }

    public void Dispose()
    {
        if (!_open) return;
        ResetAll();
        _computer.Close();
        _open = false;
    }
}
