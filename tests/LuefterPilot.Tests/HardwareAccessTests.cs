using LuefterPilot.Core.Hardware;
using Xunit;

namespace LuefterPilot.Tests;

public class HardwareAccessTests
{
    [Fact]
    public void Failing_device_is_marked_and_retried_with_delay()
    {
        double now = 0;
        var guard = new UpdateGuard(() => now);
        object usb = new(), board = new();
        int calls = 0;
        void Fail() { calls++; throw new TimeoutException(); }

        Assert.NotNull(guard.Run(usb, Fail));
        Assert.Null(guard.Run(board, () => { }));
        Assert.True(guard.IsFailed(usb));
        Assert.False(guard.IsFailed(board));

        now = 1; // einzelner Aussetzer: sofort neuer Versuch
        Assert.NotNull(guard.Run(usb, Fail));
        now = 2; // danach Wartezeit, das Gerät bleibt als ausgefallen markiert
        Assert.Null(guard.Run(usb, Fail));
        Assert.Equal(2, calls);
        Assert.True(guard.IsFailed(usb));

        now = 1 + UpdateGuard.RetrySeconds;
        Assert.Null(guard.Run(usb, () => { }));
        Assert.False(guard.IsFailed(usb));
    }

    [Fact]
    public void Constant_value_is_rewritten_periodically()
    {
        var r = new ControlRefresher();
        var first = r.Next("pump", 70, 0);
        Assert.Equal(70f, first);
        Assert.Equal(first, r.Next("pump", 70, 1)); // unverändert: kein neuer Schreibzugriff

        var second = r.Next("pump", 70, ControlRefresher.RefreshSeconds);
        Assert.NotEqual(first, second);             // LHM erkennt einen neuen Wert und schreibt
        Assert.Equal(second, r.Next("pump", 70, ControlRefresher.RefreshSeconds + 1));
        Assert.NotEqual(second, r.Next("pump", 70, 2 * ControlRefresher.RefreshSeconds));

        Assert.Equal(80f, r.Next("pump", 80, 11));  // echte Änderung sofort
    }

    [Fact]
    public void Rewritten_value_never_lowers_the_register_or_overflows()
    {
        for (int p = 0; p <= 100; p++)
        {
            // Umrechnung wie in LibreHardwareMonitor (SuperIOHardware)
            var plain = p * 2.55f;
            var nudged = (p + ControlRefresher.Nudge) * 2.55f;
            Assert.True(nudged < 256);
            Assert.InRange((byte)nudged - (byte)plain, 0, 1);
        }
    }
}
