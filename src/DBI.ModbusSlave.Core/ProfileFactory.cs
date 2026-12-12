namespace DBI.ModbusSlave.Core;

/// <summary>Converts a validated <see cref="DeviceProfile"/> into runtime slave devices.</summary>
public static class ProfileFactory
{
    public static IReadOnlyList<SlaveDevice> CreateDevices(DeviceProfile profile)
    {
        ProfileJson.Validate(profile);
        return profile.Devices.Select(CreateDevice).ToArray();
    }

    public static SlaveDevice CreateDevice(ProfileDevice profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var areas = new List<AreaBlock>();
        foreach (var (name, area) in profile.Areas)
        {
            if (!Enum.TryParse<ModbusArea>(name, true, out var areaId) || !Enum.IsDefined(areaId))
                throw new ProfileValidationException("$.device.areas." + name, "Unknown area.");
            bool bits = SlaveDevice.IsBit(areaId);
            for (int i = 0; i < area.Blocks.Count; i++)
            {
                ProfileBlock block = area.Blocks[i];
                string path = $"$.device.areas.{name}.blocks[{i}]";
                areas.Add(new AreaBlock(areaId, block.Start, block.Length,
                    ProfileJson.ReadBlockInitial(block.Initial, bits, path + ".initial"), block.Access, block.FillPattern));
            }
        }
        var values = profile.Values.Select(value => new ValueDefinition(value.Area, value.Address, value.Type,
            value.Name, value.WordOrder, value.Scale, value.Offset, value.Unit, value.Format, value.Access,
            ProfileJson.ReadEngineeringInitial(value.Initial, value.Type, "$.device.values.initial"), value.Description));
        var simulation = profile.Simulation.Select(rule => new SimulationRule(rule.Target.Area,
            rule.Target.Address, rule.Behavior.ToLowerInvariant(), rule.IntervalMs, rule.Min, rule.Max,
            rule.Amplitude, rule.Offset, rule.PeriodMs, rule.From, rule.To, rule.Step, rule.Loop ?? true,
            rule.Seed, rule.Pattern?.ToArray()));
        var faults = profile.Faults.Select(fault => new FaultRule(fault.FunctionCode, fault.AddressStart,
            fault.AddressEnd, (byte)(fault.ExceptionCode ?? 4), fault.Action.ToLowerInvariant(), fault.Probability, fault.DelayMs ?? 0));
        return new SlaveDevice(profile.UnitId, profile.Name, areas, profile.Enabled, profile.Description,
            values, simulation, faults);
    }
}
