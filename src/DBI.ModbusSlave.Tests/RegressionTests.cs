using System.Text.Json.Nodes;
using DBI.ModbusSlave.Core;
using static DBI.ModbusSlave.Core.ModbusArea;

namespace DBI.ModbusSlave.Tests;

/// <summary>Regression tests for defects found during the MVP review.</summary>
public class RegressionTests
{
    private static string Sample() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-energy-meter.json"));

    [Fact]
    public void UnsortedNonOverlappingValuesValidate()
    {
        var root = JsonNode.Parse(Sample())!;
        JsonArray values = root["devices"]![0]!["values"]!.AsArray();
        JsonNode last = values[3]!.DeepClone();
        values.RemoveAt(3);
        values.Insert(0, last);

        var profile = ProfileJson.Load(root.ToJsonString());
        Assert.Equal([10, 0, 2, 4, 0], profile.Devices[0].Values.Select(item => item.Address));
    }

    [Fact]
    public void RtuFramerReadsFc23Request()
    {
        byte[] body = [1, 0x17, 0, 0, 0, 2, 0, 0, 0, 2, 4, 0, 1, 0, 2];
        ushort crc = SerialFrame.Crc16(body);
        byte[] frame = [.. body, (byte)(crc & 0xff), (byte)(crc >> 8)];

        RtuFrameStatus status = RtuFramer.TryReadFrame(frame, out int length);
        Assert.Equal(RtuFrameStatus.Ready, status);
        Assert.Equal(frame.Length, length);
    }

    [Fact]
    public void OnlyExceptionFaultActionsAreApplied()
    {
        SlaveDevice device = new(1, "Device 1",
            [new AreaBlock(HoldingRegisters, 0, 100), new AreaBlock(InputRegisters, 0, 100)],
            faults:
            [
                new FaultRule(3, 90, 99, 2, "exception"),
                new FaultRule(4, 90, 99, 4, "delay")
            ]);

        byte[] faulted = PduDispatcher.Dispatch(device, [3, 0, 90, 0, 1]);
        Assert.Equal([0x83, 2], faulted);

        byte[] delayed = PduDispatcher.Dispatch(device, [4, 0, 90, 0, 1]);
        Assert.Equal(4, delayed[0]);
        Assert.Equal(2, delayed[1]);
    }

    [Fact]
    public async Task RestartWhileStoppingIsRejectedOrKeepsTheNewPort()
    {
        await using var host = new ModbusServerHost([new SlaveDevice(1, "Device 1",
            [new AreaBlock(HoldingRegisters, 0, 10)])],
            new ServerOptions { BindAddress = "127.0.0.1", Port = 0 });
        Assert.True(host.Start().Success);

        Task stopping = host.StopAsync();
        StartResult restart = host.Start();
        await stopping;

        if (restart.Success)
        {
            Assert.Equal(ServerState.Running, host.State);
            Assert.True(host.ListeningPort > 0);
            await host.StopAsync();
        }
        else
        {
            Assert.Contains("stopping", restart.Error!, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(ServerState.Stopped, host.State);
    }
}
