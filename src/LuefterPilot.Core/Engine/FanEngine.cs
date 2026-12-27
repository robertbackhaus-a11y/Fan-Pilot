using System.Runtime.ExceptionServices;
using LuefterPilot.Core.Config;
using LuefterPilot.Core.Curves;
using LuefterPilot.Core.Hardware;
using LuefterPilot.Core.Models;

namespace LuefterPilot.Core.Engine;

public sealed class FanState
{
    public required string ControlId { get; init; }
    /// <summary>Aktuell gesetzter Wert (null = BIOS steuert).</summary>
    public double? Output { get; internal set; }
    /// <summary>Wert, den die Kurve gerade fordert.</summary>
    public double? Target { get; internal set; }
    /// <summary>Sensor fehlt → Lüfter läuft zur Sicherheit auf 100 %.</summary>
    public bool Failsafe { get; internal set; }
    /// <summary>Identifizieren: Ausgang läuft bis zu diesem Zeitpunkt auf 100 %.</summary>
    internal double TestUntil { get; set; }
    public bool Testing { get; internal set; }
}

/// <summary>Regelschleife: Sensoren lesen → Kurven auswerten → Grenzen/Rampen → Lüfter setzen.</summary>
public sealed class FanEngine
{
    private readonly IHardwareBackend _hw;
    private readonly Dictionary<string, FanState> _states = new();
    private readonly Dictionary<string, (float value, double time)> _lastGood = new();
    // Schlüssel ohne Objektreferenz: Die Regelschleife bekommt bei jeder Änderung eine neue
    // Kopie der Konfiguration, eine laufende Not-Aus-Verzögerung soll dabei nicht neu beginnen.
    private readonly Dictionary<(int index, string sensorId, bool above), double> _alarmSince = new();
    private double _now; // Sekunden seit Start, aus den Tick-Abständen aufsummiert

    public FanEngine(IHardwareBackend hw, AppConfig config)
    {
        _hw = hw;
        Config = config;
    }

    public AppConfig Config { get; set; }
    public CurveEvaluator Evaluator { get; } = new();
    /// <summary>Ein Not-Aus-Grenzwert ist erreicht: alle gesteuerten Lüfter auf 100 %.</summary>
    public bool AlarmActive { get; private set; }
    public string? AlarmText { get; private set; }

    /// <summary>Feste Notbremse (<see cref="SafetyLimits"/>) hat ausgelöst: alle gesteuerten Lüfter auf 100 %.</summary>
    public bool EmergencyActive { get; private set; }
    public string? EmergencyText { get; private set; }
    private double? _emergencySince;
    /// <summary>Überwachte Sensoren, die zuletzt nahe an oder über ihrer Grenze lagen, mit Zeitpunkt.</summary>
    private readonly Dictionary<string, double> _hotSensors = new();
    private volatile bool _shutdown;

    /// <summary>Pausiert: alle Lüfter gehören dem BIOS.</summary>
    public bool Paused => _paused;
    private volatile bool _paused;

    private readonly Dictionary<string, double?> _curveOutputs = new();

    /// <summary>Zuletzt berechneter Wert einer Kurve in Prozent (null = Sensor fehlt).</summary>
    public double? GetCurveOutput(string curveId) => _curveOutputs.TryGetValue(curveId, out var v) ? v : null;

    /// <summary>Ergebnisse aller Kurven aus dem letzten Durchlauf.</summary>
    public IReadOnlyDictionary<string, double?> CurveOutputs => _curveOutputs;

    /// <summary>Zustand aller bisher angesprochenen Ausgänge.</summary>
    public IEnumerable<FanState> States => _states.Values;

    public FanState GetState(string controlId)
    {
        if (!_states.TryGetValue(controlId, out var s))
            _states[controlId] = s = new FanState { ControlId = controlId };
        return s;
    }

    /// <summary>
    /// Dreht einen Ausgang für einige Sekunden auf 100 %, auch wenn er nicht gesteuert
    /// wird, damit man hört/sieht, welcher Lüfter daran hängt. Danach gilt wieder die
    /// normale Einstellung (bzw. BIOS).
    /// </summary>
    public void StartTest(string controlId, double seconds = 8)
    {
        if (Paused) return;
        GetState(controlId).TestUntil = _now + seconds;
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        if (paused) ReleaseAll();
    }

    public void Tick(TimeSpan elapsed)
    {
        if (_shutdown) return;
        _hw.Update();
        _now += Math.Max(0, elapsed.TotalSeconds);
        var curves = new Dictionary<string, CurveConfig>(Config.Curves.Count);
        foreach (var c in Config.Curves) curves.TryAdd(c.Id, c);
        var seconds = Math.Clamp(elapsed.TotalSeconds, 0.05, 5);
        CheckAlarms();
        CheckSafetyLimits();

        // Jede Kurve einmal auswerten, für die Lüfter und für die Anzeige.
        _curveOutputs.Clear();
        foreach (var c in curves.Values)
            _curveOutputs[c.Id] = Evaluator.Evaluate(c, GetValue, curves);

        // Lässt sich ein Ausgang nicht setzen, werden die übrigen trotzdem geregelt.
        Exception? error = null;
        foreach (var fan in Config.Fans)
        {
            if (_shutdown) return;
            try { Regulate(fan, seconds); }
            catch (Exception ex) { error ??= ex; }
        }

        // Lüfter, die aus der Konfiguration entfernt wurden, zurückgeben.
        foreach (var s in _states.Values)
            if (s.Output is not null && Config.Fans.All(f => f.ControlId != s.ControlId))
                Release(s);

        if (error is not null) ExceptionDispatchInfo.Throw(error);
    }

    private void Regulate(FanConfig fan, double seconds)
    {
        var state = GetState(fan.ControlId);

        state.Testing = state.TestUntil > _now;
        if (state.Testing && !Paused)
        {
            _hw.SetControl(fan.ControlId, 100);
            state.Output = 100;
            state.Target = 100;
            return;
        }

        double? curveOutput = null;
        var usable = !Paused && fan.Enabled && (fan.Mode == FanMode.Manual
            || (fan.CurveId is not null && _curveOutputs.TryGetValue(fan.CurveId, out curveOutput)));
        if (!usable)
        {
            Release(state);
            return;
        }

        var raw = fan.Mode == FanMode.Manual
            ? Math.Clamp(fan.ManualPercent, 0, 100)
            : curveOutput;
        state.Failsafe = raw is null;
        var target = ApplyLimits(fan, raw ?? 100);
        state.Target = target;

        double output;
        if (state.Failsafe || AlarmActive || EmergencyActive)
            output = 100; // sofort, ohne Rampe
        else if (state.Output is null)
            output = target; // Übernahme vom BIOS: Lüfter dreht bereits
        else if (state.Output <= 0 && target > 0)
            output = Math.Max(target, Math.Min(fan.StartPercent, fan.MaxPercent)); // Anlaufhilfe
        else
            output = Ramp(state.Output.Value, target, fan, seconds);

        state.Output = output; // vor dem Setzen: auch nach einem Fehler dabei zurückgeben
        _hw.SetControl(fan.ControlId, (float)output);
    }

    /// <summary>
    /// Messwert mit Überbrückung: fehlt ein Wert oder ist er NaN, wird der letzte gültige
    /// bis zu <see cref="AppConfig.SensorHoldSeconds"/> weiterverwendet.
    /// </summary>
    public float? GetValue(string sensorId)
    {
        var v = _hw.GetValue(sensorId);
        if (v is { } x && float.IsFinite(x))
        {
            _lastGood[sensorId] = (x, _now);
            return x;
        }
        if (_lastGood.TryGetValue(sensorId, out var last) && _now - last.time <= Math.Min(Config.SensorHoldSeconds, ConfigStore.MaxSensorHoldSeconds))
            return last.value;
        return null;
    }

    private void CheckAlarms()
    {
        string? text = null;
        var active = new HashSet<(int, string, bool)>();
        for (int i = 0; i < Config.Alarms.Count; i++)
        {
            var rule = Config.Alarms[i];
            if (rule.SensorId is null) continue;
            var v = GetValue(rule.SensorId);
            bool hit = v is null
                ? rule.TriggerWhenMissing
                : rule.Above ? v >= rule.Threshold : v <= rule.Threshold;
            if (!hit) continue;

            var key = (i, rule.SensorId, rule.Above);
            active.Add(key);
            if (!_alarmSince.TryGetValue(key, out var since))
                _alarmSince[key] = since = _now;
            if (_now - since < Math.Min(rule.DelaySeconds, ConfigStore.MaxAlarmDelaySeconds) || text is not null) continue;

            var name = _hw.Sensors.FirstOrDefault(s => s.Id == rule.SensorId)?.Name ?? rule.SensorId;
            text = v is null
                ? $"Not-Aus: {name} liefert keinen Wert"
                : $"Not-Aus: {name} = {v:0.0} ({(rule.Above ? "≥" : "≤")} {rule.Threshold:0.#})";
        }
        foreach (var r in _alarmSince.Keys.Where(r => !active.Contains(r)).ToList())
            _alarmSince.Remove(r);

        AlarmActive = text is not null;
        AlarmText = text;
    }

    /// <summary>
    /// Feste Notbremse: unabhängig von Konfiguration und Not-Aus-Regeln. Liest die Rohwerte
    /// (ohne Überbrückung), unplausible Werte zählen nicht. Auslösen nach
    /// <see cref="SafetyLimits.DelaySeconds"/>, Aufheben erst mit Abstand
    /// <see cref="SafetyLimits.ReleaseMargin"/> unter allen Grenzen. Verstummt ein heißer Sensor,
    /// gilt er noch <see cref="SafetyLimits.MissingHoldSeconds"/> lang als heiß.
    /// </summary>
    private void CheckSafetyLimits()
    {
        string? over = null;
        var nearLimit = false;
        foreach (var s in _hw.Sensors)
        {
            if (SafetyLimits.LimitFor(s) is not { } limit) continue;
            if (_hw.GetValue(s.Id) is not { } v || !SafetyLimits.IsPlausible(v))
            {
                if (_hotSensors.TryGetValue(s.Id, out var seen) && _now - seen <= SafetyLimits.MissingHoldSeconds)
                    nearLimit = true;
                continue;
            }
            if (v >= limit)
                over ??= $"Notbremse: {s.Name} ({s.HardwareName}) = {v:0.0} °C (Grenze {limit:0} °C)";
            if (v > limit - SafetyLimits.ReleaseMargin)
            {
                nearLimit = true;
                _hotSensors[s.Id] = _now;
            }
            else _hotSensors.Remove(s.Id);
        }

        if (over is not null)
        {
            _emergencySince ??= _now;
            if (_now - _emergencySince.Value >= SafetyLimits.DelaySeconds) EmergencyActive = true;
            if (EmergencyActive) EmergencyText = over;
        }
        else
        {
            _emergencySince = null;
            if (EmergencyActive && !nearLimit)
            {
                EmergencyActive = false;
                EmergencyText = null;
            }
        }
    }

    public static double ApplyLimits(FanConfig fan, double percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (fan.AllowStop && percent < 0.5) return 0;
        var min = Math.Clamp(fan.MinPercent, 0, 100);
        var max = Math.Clamp(fan.MaxPercent, min, 100);
        return Math.Clamp(percent, min, max);
    }

    public static double Ramp(double current, double target, FanConfig fan, double seconds)
    {
        var diff = target - current;
        if (diff > 0 && fan.StepUpPerSecond > 0)
            return current + Math.Min(diff, fan.StepUpPerSecond * seconds);
        if (diff < 0 && fan.StepDownPerSecond > 0)
            return current - Math.Min(-diff, fan.StepDownPerSecond * seconds);
        return target;
    }

    private void Release(FanState state)
    {
        if (state.Output is not null)
        {
            try { _hw.ResetControl(state.ControlId); } catch { }
        }
        state.Output = null;
        state.Target = null;
        state.Failsafe = false;
    }

    /// <summary>
    /// Gibt alle Lüfter endgültig an das BIOS zurück. Ein noch laufender Durchlauf (z. B. nach
    /// einem hängenden Hardwarezugriff) setzt danach keine Lüfter mehr.
    /// </summary>
    public void Shutdown()
    {
        _shutdown = true;
        ReleaseAll();
    }

    public void ReleaseAll()
    {
        foreach (var s in _states.Values) Release(s);
        _hw.ResetAll();
    }
}
