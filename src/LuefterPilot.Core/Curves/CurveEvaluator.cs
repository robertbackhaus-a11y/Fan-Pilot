using LuefterPilot.Core.Models;

namespace LuefterPilot.Core.Curves;

/// <summary>Berechnet aus Kurve + Sensorwerten einen Lüfterwert in Prozent.</summary>
public sealed class CurveEvaluator
{
    private const int MaxDepth = 16;
    private readonly HashSet<string> _mixPath = new(); // Mix-Kurven, die gerade ausgewertet werden
    private readonly Dictionary<string, double> _hysteresisState = new();
    private readonly Dictionary<string, double?> _lastInput = new();

    /// <summary>Zuletzt verwendeter (Hysterese-gefilterter) Eingangswert je Kurve, für die Anzeige.</summary>
    public double? GetLastInput(string curveId) => _lastInput.TryGetValue(curveId, out var v) ? v : null;

    /// <summary>
    /// Liefert den Prozentwert oder null, wenn ein benötigter Sensor fehlt
    /// (der Aufrufer schaltet dann auf Failsafe = 100 %).
    /// </summary>
    public double? Evaluate(CurveConfig curve, Func<string, float?> sensor,
        IReadOnlyDictionary<string, CurveConfig> allCurves)
    {
        switch (curve.Kind)
        {
            case CurveKind.Fixed:
                return Math.Clamp(curve.FixedPercent, 0, 100);

            case CurveKind.Graph:
            case CurveKind.Difference:
            {
                var t = Input(curve, sensor);
                return t is null ? null : Interpolate(curve.Points, t.Value);
            }

            case CurveKind.Linear:
            {
                var t = Input(curve, sensor);
                if (t is null) return null;
                return curve.MinTemp <= curve.MaxTemp
                    ? Segment(curve.MinTemp, curve.MinPercent, curve.MaxTemp, curve.MaxPercent, t.Value)
                    : Segment(curve.MaxTemp, curve.MaxPercent, curve.MinTemp, curve.MinPercent, t.Value);
            }

            case CurveKind.Mix:
                // Mix-Kurven, die sich gegenseitig enthalten: der Rückverweis zählt als „kein Wert“.
                if (_mixPath.Count >= MaxDepth || !_mixPath.Add(curve.Id)) return null;
                try { return Mix(curve, sensor, allCurves); }
                finally { _mixPath.Remove(curve.Id); }
        }
        return null;
    }

    /// <summary>
    /// Quellen ohne Wert (Sensor fehlt) werden übersprungen. Nur wenn keine einzige Quelle
    /// einen Wert liefert, gilt der Mix als ausgefallen (Failsafe).
    /// </summary>
    private double? Mix(CurveConfig curve, Func<string, float?> sensor,
        IReadOnlyDictionary<string, CurveConfig> allCurves)
    {
        double min = double.MaxValue, max = double.MinValue, sum = 0;
        var n = 0;
        foreach (var id in curve.SourceCurveIds)
        {
            if (!allCurves.TryGetValue(id, out var src) || Evaluate(src, sensor, allCurves) is not { } v) continue;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
            sum += v;
            n++;
        }
        if (n == 0) return null;
        return curve.MixMode switch
        {
            MixMode.Min => min,
            MixMode.Average => sum / n,
            _ => max,
        };
    }

    private double? Input(CurveConfig curve, Func<string, float?> sensor)
    {
        double? raw = null;
        if (curve.Kind == CurveKind.Difference)
        {
            if (curve.SensorId is { } a && sensor(a) is { } va && float.IsFinite(va)
                && curve.SensorId2 is { } b && sensor(b) is { } vb && float.IsFinite(vb))
                raw = va - vb;
        }
        else
        {
            // Höchster Wert aller Eingangssensoren (z. B. mehrere RAM-Module oder SSDs).
            foreach (var id in InputSensorIds(curve))
                if (sensor(id) is { } v && float.IsFinite(v) && (raw is null || v > raw))
                    raw = v;
        }

        if (raw is null)
        {
            _lastInput[curve.Id] = null;
            return null;
        }

        var filtered = ApplyHysteresis(curve.Id, raw.Value, curve.Hysteresis);
        _lastInput[curve.Id] = filtered;
        return filtered;
    }

    public static IEnumerable<string> InputSensorIds(CurveConfig curve)
    {
        if (curve.SensorId is { } a) yield return a;
        foreach (var id in curve.ExtraSensorIds)
            if (id != curve.SensorId) yield return id;
    }

    /// <summary>Steigende Werte gelten sofort, fallende erst nach Unterschreiten um 'hysteresis'.</summary>
    private double ApplyHysteresis(string id, double value, double hysteresis)
    {
        if (hysteresis <= 0 || !_hysteresisState.TryGetValue(id, out var last)
            || value > last || last - value >= hysteresis)
        {
            _hysteresisState[id] = value;
            return value;
        }
        return last;
    }

    /// <summary>Lineare Interpolation; außerhalb der Punkte wird der Randwert gehalten.</summary>
    public static double Interpolate(IReadOnlyList<CurvePoint> points, double t)
    {
        if (points.Count == 0) return 100;
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i - 1].Temperature <= points[i].Temperature) continue;
            points = points.OrderBy(p => p.Temperature).ToList(); // nur bei von Hand bearbeiteter Datei
            break;
        }

        for (int i = 1; i < points.Count; i++)
            if (t <= points[i].Temperature)
                return Segment(points[i - 1].Temperature, points[i - 1].Percent,
                    points[i].Temperature, points[i].Percent, t);
        return Math.Clamp(points[^1].Percent, 0, 100);
    }

    /// <summary>Gerade zwischen zwei Punkten (t0 ≤ t1), außerhalb gilt der jeweilige Randwert.</summary>
    private static double Segment(double t0, double p0, double t1, double p1, double t)
    {
        var f = t <= t0 ? 0 : t >= t1 ? 1 : (t - t0) / (t1 - t0);
        return Math.Clamp(p0 + f * (p1 - p0), 0, 100);
    }
}
