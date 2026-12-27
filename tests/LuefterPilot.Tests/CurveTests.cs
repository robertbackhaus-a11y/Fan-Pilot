using LuefterPilot.Core.Curves;
using LuefterPilot.Core.Models;
using Xunit;

namespace LuefterPilot.Tests;

public class CurveTests
{
    private static readonly List<CurvePoint> Pts = new() { new(30, 20), new(50, 40), new(70, 100) };

    [Theory]
    [InlineData(10, 20)]
    [InlineData(30, 20)]
    [InlineData(40, 30)]
    [InlineData(60, 70)]
    [InlineData(90, 100)]
    public void Interpolates_and_clamps(double t, double expected) =>
        Assert.Equal(expected, CurveEvaluator.Interpolate(Pts, t), 3);

    [Fact]
    public void Unsorted_points_are_sorted() =>
        Assert.Equal(30, CurveEvaluator.Interpolate(new List<CurvePoint> { new(50, 40), new(30, 20) }, 40), 3);

    [Fact]
    public void Hysteresis_delays_falling_but_not_rising()
    {
        var c = new CurveConfig { Id = "c", SensorId = "t", Points = Pts, Hysteresis = 3 };
        var ev = new CurveEvaluator();
        float temp = 50;
        var all = new Dictionary<string, CurveConfig> { ["c"] = c };
        Assert.Equal(40, ev.Evaluate(c, _ => temp, all)!.Value, 3);
        temp = 48; // Abfall < 3 → bleibt bei 50
        Assert.Equal(40, ev.Evaluate(c, _ => temp, all)!.Value, 3);
        temp = 46; // Abfall 4 → greift
        Assert.Equal(36, ev.Evaluate(c, _ => temp, all)!.Value, 3);
        temp = 47; // Anstieg wirkt sofort
        Assert.Equal(37, ev.Evaluate(c, _ => temp, all)!.Value, 3);
    }

    [Fact]
    public void Missing_sensor_returns_null()
    {
        var c = new CurveConfig { SensorId = "fehlt" };
        Assert.Null(new CurveEvaluator().Evaluate(c, _ => null, new Dictionary<string, CurveConfig>()));
    }

    [Fact]
    public void Difference_uses_a_minus_b()
    {
        var c = new CurveConfig
        {
            Kind = CurveKind.Difference, SensorId = "water", SensorId2 = "air", Hysteresis = 0,
            Points = new() { new(0, 20), new(10, 100) },
        };
        var v = new Dictionary<string, float> { ["water"] = 30, ["air"] = 25 };
        Assert.Equal(60, new CurveEvaluator().Evaluate(c, id => v[id], new Dictionary<string, CurveConfig>())!.Value, 3);
    }

    [Fact]
    public void Mix_takes_max_and_is_cycle_safe()
    {
        var a = new CurveConfig { Id = "a", Kind = CurveKind.Fixed, FixedPercent = 30 };
        var b = new CurveConfig { Id = "b", Kind = CurveKind.Fixed, FixedPercent = 70 };
        var m = new CurveConfig { Id = "m", Kind = CurveKind.Mix, SourceCurveIds = { "a", "b" } };
        var all = new Dictionary<string, CurveConfig> { ["a"] = a, ["b"] = b, ["m"] = m };
        Assert.Equal(70, new CurveEvaluator().Evaluate(m, _ => null, all));

        m.SourceCurveIds.Add("m"); // Zyklus wird übersprungen
        Assert.Equal(70, new CurveEvaluator().Evaluate(m, _ => null, all));

        var only = new CurveConfig { Id = "o", Kind = CurveKind.Mix, SourceCurveIds = { "o" } };
        all["o"] = only;
        Assert.Null(new CurveEvaluator().Evaluate(only, _ => null, all));
    }

    [Fact]
    public void Mix_skips_missing_sources_but_fails_if_all_missing()
    {
        var a = new CurveConfig { Id = "a", SensorId = "cpu", Hysteresis = 0, Points = new() { new(0, 30), new(100, 30) } };
        var b = new CurveConfig { Id = "b", SensorId = "ram", Hysteresis = 0, Points = new() { new(0, 90), new(100, 90) } };
        var m = new CurveConfig { Id = "m", Kind = CurveKind.Mix, SourceCurveIds = { "a", "b" } };
        var all = new Dictionary<string, CurveConfig> { ["a"] = a, ["b"] = b, ["m"] = m };
        Assert.Equal(90, new CurveEvaluator().Evaluate(m, _ => 50, all));
        Assert.Equal(30, new CurveEvaluator().Evaluate(m, id => id == "cpu" ? 50 : null, all));
        Assert.Null(new CurveEvaluator().Evaluate(m, _ => null, all));
    }

    [Fact]
    public void Multiple_sensors_use_highest_value()
    {
        var c = new CurveConfig { SensorId = "dimm1", ExtraSensorIds = { "dimm2", "dimm3" }, Hysteresis = 0,
            Points = new() { new(40, 20), new(60, 60) } };
        var v = new Dictionary<string, float?> { ["dimm1"] = 42, ["dimm2"] = 50, ["dimm3"] = null };
        Assert.Equal(40, new CurveEvaluator().Evaluate(c, id => v[id], new Dictionary<string, CurveConfig>())!.Value, 3);
    }

    [Fact]
    public void Auto_sensor_type_picks_all_matching_temperatures()
    {
        var hw = new FakeBackend
        {
            Sensors = new List<LuefterPilot.Core.Hardware.SensorInfo>
            {
                new("/nvme/0/temperature/0", "Composite Temperature", "Samsung 990 Pro", LuefterPilot.Core.Hardware.SensorKind.Temperature, "Storage"),
                new("/nvme/0/temperature/1", "Warning Temperature", "Samsung 990 Pro", LuefterPilot.Core.Hardware.SensorKind.Temperature, "Storage"),
                new("/nvme/1/temperature/0", "Temperature", "WD SN850X", LuefterPilot.Core.Hardware.SensorKind.Temperature, "Storage"),
                new("/memory/dimm/0/temperature/0", "DIMM #1", "DIMM", LuefterPilot.Core.Hardware.SensorKind.Temperature, "Memory"),
            },
        };
        var cfg = new AppConfig { Curves = { new CurveConfig { Name = "M.2", AutoSensorType = "Storage" } } };
        LuefterPilot.Core.Config.ConfigStore.ResolveAutoSensors(cfg, hw);
        var c = cfg.Curves[0];
        Assert.Equal("/nvme/0/temperature/0", c.SensorId);
        Assert.Equal(new[] { "/nvme/1/temperature/0" }, c.ExtraSensorIds);
    }

    [Fact]
    public void Curves_mixing_each_other_stay_fast_and_defined()
    {
        var all = new Dictionary<string, CurveConfig> { ["fest"] = new() { Id = "fest", Kind = CurveKind.Fixed, FixedPercent = 42 } };
        var ids = Enumerable.Range(0, 5).Select(i => "m" + i).ToList();
        foreach (var id in ids)
            all[id] = new() { Id = id, Kind = CurveKind.Mix, SourceCurveIds = ids.Append("fest").ToList() };

        int calls = 0;
        all["sensor"] = new() { Id = "sensor", SensorId = "t", Hysteresis = 0 };
        all["m0"].SourceCurveIds.Add("sensor");
        var result = new CurveEvaluator().Evaluate(all["m0"], _ => { calls++; return 30f; }, all);
        Assert.Equal(42, result);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Linear_curve_and_unsorted_points()
    {
        var all = new Dictionary<string, CurveConfig>();
        var falling = new CurveConfig { Kind = CurveKind.Linear, SensorId = "t", Hysteresis = 0, MinTemp = 60, MinPercent = 80, MaxTemp = 20, MaxPercent = 20 };
        var e = new CurveEvaluator();
        Assert.Equal(50, e.Evaluate(falling, _ => 40f, all)!.Value, 6);
        Assert.Equal(20, e.Evaluate(falling, _ => 0f, all)!.Value, 6);
        Assert.Equal(80, e.Evaluate(falling, _ => 90f, all)!.Value, 6);

        var points = new List<CurvePoint> { new(70, 100), new(30, 20), new(50, 40) };
        Assert.Equal(30, CurveEvaluator.Interpolate(points, 40), 6);
        Assert.Equal(70, points[0].Temperature); // Eingabe bleibt unverändert
    }
}
