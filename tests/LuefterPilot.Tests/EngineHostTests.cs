using LuefterPilot.Core.Engine;
using LuefterPilot.Core.Hardware;
using LuefterPilot.Core.Models;
using Xunit;

namespace LuefterPilot.Tests;

public class EngineHostTests
{
    private static (FakeBackend hw, AppConfig cfg) Setup()
    {
        var hw = new FakeBackend
        {
            Sensors = new List<SensorInfo> { new("t", "Temp", "Test", SensorKind.Temperature) },
        };
        hw.Values["t"] = 50;
        var cfg = new AppConfig
        {
            Curves = { new CurveConfig { Id = "c", SensorId = "t", Hysteresis = 0, Points = new() { new(30, 0), new(50, 40), new(70, 100) } } },
            Fans = { new FanConfig { ControlId = "ctl", Enabled = true, CurveId = "c", StepUpPerSecond = 0, StepDownPerSecond = 0 } },
        };
        return (hw, cfg);
    }

    [Fact]
    public void Works_on_a_copy_until_config_is_handed_over()
    {
        var (hw, cfg) = Setup();
        using var host = new EngineHost(hw, cfg);
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.Equal(40, hw.Set["ctl"], 3);

        cfg.Fans[0].Enabled = false; // Änderung in der Oberfläche, noch nicht übergeben
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.Equal(40, hw.Set["ctl"], 3);

        host.UpdateConfig(cfg);
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.False(hw.Set.ContainsKey("ctl"));
    }

    [Fact]
    public void Status_snapshot_contains_values_fans_and_curves()
    {
        var (hw, cfg) = Setup();
        using var host = new EngineHost(hw, cfg);
        Assert.Equal(DateTime.MinValue, host.Status.TimeUtc);
        host.TickOnce(TimeSpan.FromSeconds(1));

        var s = host.Status;
        Assert.Equal(50f, s.GetValue("t"));
        Assert.Equal(40, s.GetFan("ctl")!.Output!.Value, 3);
        Assert.Equal(40, s.GetCurveOutput("c")!.Value, 3);
        Assert.Null(s.Error);

        hw.Values["t"] = 70; // Schnappschuss bleibt unverändert
        Assert.Equal(50f, s.GetValue("t"));
    }

    [Fact]
    public void Repeated_errors_pause_and_return_fans_to_bios()
    {
        var (hw, cfg) = Setup();
        var failing = new FailingBackend(hw);
        using var host = new EngineHost(failing, cfg);
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.Equal(40, hw.Set["ctl"], 3);

        failing.Fail = true;
        for (int i = 1; i < EngineHost.MaxConsecutiveErrors; i++)
        {
            host.TickOnce(TimeSpan.FromSeconds(1));
            Assert.NotNull(host.Status.Error);
            Assert.False(host.Paused);
        }
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.True(host.Status.PausedByErrors);
        Assert.True(host.Paused);
        Assert.False(hw.Set.ContainsKey("ctl"));
    }

    [Fact]
    public void Alarm_delay_survives_config_updates()
    {
        var (hw, cfg) = Setup();
        hw.Values["flow"] = 3;
        cfg.Alarms.Add(new AlarmRule { SensorId = "flow", Above = false, Threshold = 20, DelaySeconds = 3 });
        using var host = new EngineHost(hw, cfg);
        for (int i = 0; i < 4; i++)
        {
            host.UpdateConfig(cfg); // z. B. Tippen in der Oberfläche
            host.TickOnce(TimeSpan.FromSeconds(1));
        }
        Assert.True(host.Status.AlarmActive);
        Assert.Equal(100, hw.Set["ctl"], 3);
    }

    [Fact]
    public void Background_thread_regulates_and_stop_releases()
    {
        var (hw, cfg) = Setup();
        cfg.UpdateIntervalMs = 250;
        var host = new EngineHost(hw, cfg);
        using var ticked = new ManualResetEventSlim();
        host.Ticked += _ => ticked.Set();
        host.Start();
        Assert.True(ticked.Wait(TimeSpan.FromSeconds(5)));
        host.StopAndRelease(TimeSpan.FromSeconds(5));
        Assert.False(hw.Set.ContainsKey("ctl"));
        Assert.Contains("ctl", hw.ResetCalls);
        host.Dispose();
    }

    [Fact]
    public void Pause_and_resume_apply_with_the_next_tick()
    {
        var (hw, cfg) = Setup();
        using var host = new EngineHost(hw, cfg);
        host.TickOnce(TimeSpan.FromSeconds(1));
        host.SetPaused(true);
        Assert.True(host.Paused);
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.True(host.Status.Paused);
        Assert.False(hw.Set.ContainsKey("ctl"));

        host.SetPaused(false);
        host.StartTest("ctl");
        host.TickOnce(TimeSpan.FromSeconds(1));
        Assert.Equal(100, hw.Set["ctl"], 3);
        Assert.True(host.Status.GetFan("ctl")!.Testing);
    }

    [Fact]
    public void Hanging_hardware_blocks_neither_pause_nor_exit()
    {
        var (hw, cfg) = Setup();
        using var entered = new ManualResetEventSlim();
        using var unblock = new ManualResetEventSlim();
        var failing = new FailingBackend(hw) { OnUpdate = () => { entered.Set(); unblock.Wait(); } };
        var host = new EngineHost(failing, cfg);
        var tick = new Thread(() => host.TickOnce(TimeSpan.FromSeconds(1)));
        tick.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));

        var pause = new Thread(() => host.SetPaused(true)) { IsBackground = true };
        pause.Start();
        Assert.True(pause.Join(TimeSpan.FromSeconds(2)));

        host.StopAndRelease(TimeSpan.FromMilliseconds(100));
        unblock.Set();
        Assert.True(tick.Join(TimeSpan.FromSeconds(5)));
        Assert.False(hw.Set.ContainsKey("ctl")); // der verspätete Durchlauf setzt nichts mehr
    }

    private sealed class FailingBackend : IHardwareBackend
    {
        private readonly FakeBackend _inner;
        public FailingBackend(FakeBackend inner) => _inner = inner;
        public bool Fail { get; set; }
        public IReadOnlyList<SensorInfo> Sensors => _inner.Sensors;
        public IReadOnlyList<ControlInfo> Controls => _inner.Controls;
        public void Open() { }
        public Action? OnUpdate { get; set; }
        public void Update() { OnUpdate?.Invoke(); if (Fail) throw new InvalidOperationException("Sensorbus antwortet nicht"); }
        public float? GetValue(string sensorId) => _inner.GetValue(sensorId);
        public void SetControl(string controlId, float percent) => _inner.SetControl(controlId, percent);
        public void ResetControl(string controlId) => _inner.ResetControl(controlId);
        public void ResetAll() => _inner.ResetAll();
        public void Dispose() => _inner.Dispose();
    }
}
