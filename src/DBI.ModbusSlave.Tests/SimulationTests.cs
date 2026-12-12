using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class SimulationTests
{
    private const ModbusArea Area = ModbusArea.HoldingRegisters;

    private static SlaveDevice Device(SimulationRule rule) =>
        new(1, "meter", [new(Area, 0, 2, 5)], simulation: [rule]);

    private static ushort Read(SlaveDevice device)
    {
        Assert.True(device.TryRead(Area, 0, 1, out var words));
        return words[0];
    }

    [Theory]
    [InlineData("increment", 6, 7, 8)]
    [InlineData("decrement", 4, 3, 2)]
    [InlineData("toggle", 0, 1, 0)]
    [InlineData("constant", 2, 2, 2)]
    [InlineData("manual", 5, 100, 100)]
    [InlineData("ramp", 2, 3, 2)]
    [InlineData("pattern", 3, 7, 3)]
    [InlineData("sine", 12, 10, 8)]
    [InlineData("square", 12, 8, 8)]
    [InlineData("triangle", 10, 12, 10)]
    public void ClockAndMasterWrite(string behavior, int first, int second, int third)
    {
        var device = Device(new(Area, 0, behavior, 50, From: 2, To: 3, PeriodMs: 200,
            Offset: 10, Amplitude: 2, Pattern: [3, 7]));
        var engine = new SimulationEngine([device]);
        engine.Advance(49);
        Assert.Equal(5, Read(device));
        engine.Advance(50);
        Assert.Equal(first, Read(device));
        Assert.True(device.TryWrite(Area, 0, [100]));
        engine.Advance(99);
        Assert.Equal(100, Read(device));
        engine.Advance(100);
        Assert.Equal(second, Read(device));
        engine.Advance(150);
        Assert.Equal(third, Read(device));
    }

    [Fact]
    public void SeedReproducesRandomSeries()
    {
        static ushort[] Sample()
        {
            var device = Device(new(Area, 0, "random", 50, Min: 15, Max: 80, Seed: 13));
            var engine = new SimulationEngine([device]);
            return Enumerable.Range(1, 16).Select(n => { engine.Advance(n * 50); return Read(device); }).ToArray();
        }
        var values = Sample();
        Assert.True(values.Distinct().Count() > 1);
        Assert.All(values, value => Assert.InRange(value, (ushort)15, (ushort)80));
        Assert.Equal(values, Sample());
    }

    [Fact]
    public async Task HostStopsSimulationBeforeReturning()
    {
        var device = Device(new(Area, 0, "increment", 50));
        await using var host = new ModbusServerHost([device], new() { Port = 0, BindAddress = "127.0.0.1" });
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        device.Changed += _ => changed.TrySetResult();
        Assert.True(host.Start().Success);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await host.StopAsync();
        var stopped = Read(device);
        Assert.True(stopped > 5);
        await Task.Delay(120);
        Assert.Equal(stopped, Read(device));
    }
}
