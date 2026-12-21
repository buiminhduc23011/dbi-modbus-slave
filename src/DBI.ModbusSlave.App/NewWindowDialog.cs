using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal sealed record WindowRequest(SlaveDevice Device, ModbusArea Area, int Start, int Quantity, GridFormat Format);

internal static class NewWindowDialog
{
    internal const int DefaultQuantity = 10;

    private sealed record UnitItem(SlaveDevice Device)
    {
        public override string ToString() => $"{Device.UnitId}: {Device.Name}";
    }

    private sealed record AreaItem(ModbusArea Area)
    {
        public override string ToString() => AreaTitle(Area);
    }

    private sealed record FormatItem(GridFormat Format, string Label)
    {
        public override string ToString() => Label;
    }

    public static WindowRequest? Show(IWin32Window owner, IReadOnlyList<SlaveDevice> devices,
        SlaveDevice? selected, ModbusArea selectedArea, GridFormat defaultFormat = GridFormat.Auto,
        WindowRequest? current = null, string title = "New Data Window", string acceptText = "Open")
    {
        if (devices.Count == 0) return null;
        using var dialog = new DialogLayout(title);
        var unit = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        foreach (var device in devices.OrderBy(item => item.UnitId)) unit.Items.Add(new UnitItem(device));
        unit.SelectedItem = unit.Items.Cast<UnitItem>().FirstOrDefault(item => item.Device == (current?.Device ?? selected))
            ?? unit.Items.Cast<UnitItem>().FirstOrDefault();
        var function = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        foreach (var area in Enum.GetValues<ModbusArea>()) function.Items.Add(new AreaItem(area));
        function.SelectedItem = function.Items.Cast<AreaItem>().FirstOrDefault(item => item.Area == (current?.Area ?? selectedArea))
            ?? function.Items.Cast<AreaItem>().FirstOrDefault();
        var start = new NumericUpDown { Minimum = 0, Maximum = 65535, Width = 150 };
        var quantity = new NumericUpDown { Minimum = 1, Maximum = 65536, Value = DefaultQuantity, Width = 150 };
        var format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        foreach (var (value, label) in Formats) format.Items.Add(new FormatItem(value, label));
        format.SelectedItem = format.Items.Cast<FormatItem>()
            .FirstOrDefault(item => item.Format == (current?.Format ?? defaultFormat))
            ?? format.Items.Cast<FormatItem>().FirstOrDefault();
        dialog.Row("Slave ID", unit);
        dialog.Row("Function", function);
        dialog.Row("Start address", start);
        dialog.Row("Quantity", quantity);
        dialog.Row("Format", format);

        void RefreshRange()
        {
            var device = (unit.SelectedItem as UnitItem)?.Device;
            var area = (function.SelectedItem as AreaItem)?.Area ?? ModbusArea.HoldingRegisters;
            var blocks = device?.Areas.Where(block => block.Area == area).OrderBy(block => block.Start).ToArray() ?? [];
            if (blocks.Length == 0)
            {
                start.Minimum = 0;
                start.Maximum = 65535;
                quantity.Maximum = 1;
                return;
            }
            int first = blocks[0].Start;
            int last = blocks.Max(block => block.Start + block.Length) - 1;
            start.Minimum = first;
            start.Maximum = last;
            if (start.Value < first || start.Value > last) start.Value = first;
            quantity.Maximum = Math.Max(1, last - (int)start.Value + 1);
            if (quantity.Value > quantity.Maximum) quantity.Value = quantity.Maximum;
        }
        unit.SelectedIndexChanged += (_, _) => RefreshRange();
        function.SelectedIndexChanged += (_, _) => RefreshRange();
        start.ValueChanged += (_, _) => RefreshRange();
        RefreshRange();
        if (current is not null)
        {
            start.Value = Math.Clamp(current.Start, (int)start.Minimum, (int)start.Maximum);
            quantity.Value = Math.Clamp(current.Quantity, 1, (int)quantity.Maximum);
        }

        WindowRequest? result = null;
        dialog.AcceptButton = dialog.Button(acceptText, () =>
        {
            var device = (unit.SelectedItem as UnitItem)?.Device;
            if (device is null) return;
            var area = (function.SelectedItem as AreaItem)?.Area ?? ModbusArea.HoldingRegisters;
            result = new WindowRequest(device, area, (int)start.Value, (int)quantity.Value,
                (format.SelectedItem as FormatItem)?.Format ?? GridFormat.Auto);
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        });
        dialog.Button("Cancel", () =>
        {
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        });
        dialog.ShowDialog(owner);
        return result;
    }

    internal static readonly (GridFormat Format, string Label)[] Formats =
    [
        (GridFormat.Auto, "Auto"), (GridFormat.Unsigned, "Unsigned"), (GridFormat.Signed, "Signed"),
        (GridFormat.Hex, "Hexadecimal"), (GridFormat.Binary, "Binary"), (GridFormat.Float32, "Float 32-bit"),
        (GridFormat.Float64, "Float 64-bit"), (GridFormat.Ascii, "ASCII")
    ];

    private static string AreaTitle(ModbusArea value) => value switch
    {
        ModbusArea.Coils => "Coils (01)",
        ModbusArea.DiscreteInputs => "Discrete inputs (02)",
        ModbusArea.HoldingRegisters => "Holding registers (03)",
        _ => "Input registers (04)"
    };
}
