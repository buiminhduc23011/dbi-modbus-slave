using DBI.ModbusSlave.Core;
using static DBI.ModbusSlave.Core.ModbusArea;

namespace DBI.ModbusSlave.Tests;

public class WorkspaceTests
{
    private static string Sample() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-energy-meter.json"));

    private static string TempPath() => Path.Combine(Path.GetTempPath(), "dbislave-tests", Guid.NewGuid() + ".dbislave");

    private static void Cleanup(string path)
    {
        foreach (string candidate in new[] { path, path + ".bak", path + ".tmp" })
            try { File.Delete(candidate); } catch (IOException) { }
    }

    [Fact]
    public void WorkspaceRoundTripsProfileValuesAndSelection()
    {
        string path = TempPath();
        try
        {
            var profile = ProfileJson.Load(Sample());
            var devices = ProfileFactory.CreateDevices(profile).ToList();
            Assert.True(devices[0].TryWrite(HoldingRegisters, 0, [0x1111, 0x2222], local: true));
            Assert.True(devices[0].TryWrite(Coils, 0, [1], local: true));
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, 2, InputRegisters));

            WorkspaceDocument loaded = WorkspaceFile.Load(path);
            Assert.Equal(1, loaded.SchemaVersion);
            Assert.Equal(2, loaded.Devices.Count);
            Assert.NotNull(loaded.Selection);
            Assert.Equal(2, loaded.Selection!.UnitId);
            Assert.Equal(InputRegisters, loaded.Selection.Area);

            var recreated = ProfileFactory.CreateDevices(loaded.Profile).ToList();
            WorkspaceFile.ApplyData(loaded, recreated);
            Assert.True(recreated[0].TryRead(HoldingRegisters, 0, 2, out ushort[] registers, local: true));
            Assert.Equal(0x1111, registers[0]);
            Assert.Equal(0x2222, registers[1]);
            Assert.True(recreated[0].TryRead(Coils, 0, 1, out ushort[] coils, local: true));
            Assert.Equal(1, coils[0]);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void CorruptWorkspaceFallsBackToBackup()
    {
        string path = TempPath();
        try
        {
            var profile = ProfileJson.Load(Sample());
            var devices = ProfileFactory.CreateDevices(profile).ToList();
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, 1, HoldingRegisters));
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, 2, InputRegisters));
            Assert.True(File.Exists(path + ".bak"));
            File.WriteAllText(path, "{ this is not json");

            WorkspaceDocument loaded = WorkspaceFile.Load(path);
            Assert.NotNull(loaded.Selection);
            Assert.Equal(1, loaded.Selection!.UnitId);
            Assert.Equal(HoldingRegisters, loaded.Selection.Area);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void CorruptWorkspaceWithoutBackupThrows()
    {
        string path = TempPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ broken");
            var error = Assert.Throws<WorkspaceFormatException>(() => WorkspaceFile.Load(path));
            Assert.Contains("corrupted", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void ApplyDataRejectsUnknownUnitsAndOutOfRangeBlocks()
    {
        var profile = ProfileJson.Load(Sample());
        var devices = ProfileFactory.CreateDevices(profile).ToList();
        WorkspaceDocument document = WorkspaceFile.Capture(profile, devices, 1, HoldingRegisters);

        WorkspaceDocument unknown = WorkspaceFile.Capture(profile, devices, 1, HoldingRegisters);
        unknown.Devices[0].UnitId = 99;
        var error = Assert.Throws<WorkspaceFormatException>(() => WorkspaceFile.ApplyData(unknown, devices));
        Assert.Contains("unit 99", error.Message);

        WorkspaceBlockData block = document.Devices[0].Areas.First(area => area.Area == HoldingRegisters).Blocks[0];
        block.Start = 65000;
        var range = Assert.Throws<WorkspaceFormatException>(() => WorkspaceFile.ApplyData(document, devices));
        Assert.Contains("does not fit", range.Message);
    }

    [Fact]
    public void UnsupportedSchemaIsRejected()
    {
        string path = TempPath();
        try
        {
            var profile = ProfileJson.Load(Sample());
            var devices = ProfileFactory.CreateDevices(profile).ToList();
            WorkspaceDocument document = WorkspaceFile.Capture(profile, devices, 1, HoldingRegisters);
            document.SchemaVersion = 2;
            WorkspaceFile.Save(path, document);
            File.Delete(path + ".bak");
            var error = Assert.Throws<WorkspaceFormatException>(() => WorkspaceFile.Load(path));
            Assert.Contains("schema", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void WorkspacePersistsDataWindowDescriptors()
    {
        string path = TempPath();
        try
        {
            var profile = ProfileJson.Load(Sample());
            var devices = ProfileFactory.CreateDevices(profile).ToList();
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, 1, HoldingRegisters,
            [
                new WorkspaceWindow { UnitId = 2, Area = InputRegisters, Start = 4, Quantity = 20, Format = "Float32" }
            ]));

            WorkspaceDocument loaded = WorkspaceFile.Load(path);
            WorkspaceWindow window = Assert.Single(loaded.Windows);
            Assert.Equal(2, window.UnitId);
            Assert.Equal(InputRegisters, window.Area);
            Assert.Equal(4, window.Start);
            Assert.Equal(20, window.Quantity);
            Assert.Equal("Float32", window.Format);
        }
        finally
        {
            Cleanup(path);
        }
    }
}
