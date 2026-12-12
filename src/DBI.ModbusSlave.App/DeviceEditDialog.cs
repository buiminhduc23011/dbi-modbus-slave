using System.Globalization;
using System.Text.Json;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

/// <summary>Edit one slave definition, including multiple sparse blocks per area.</summary>
internal static class DeviceEditDialog
{
    public static ProfileDevice? Show(IWin32Window owner, DeviceProfile profile, ProfileDevice? existing, bool isNew)
    {
        ProfileDevice device = existing is null
            ? new ProfileDevice { UnitId = FirstFreeUnit(profile), Name = "Device", Areas = [] }
            : ProfileJson.Load(ProfileJson.Save(new DeviceProfile { Devices = [existing] })).Devices[0];

        using var dialog = new Form
        {
            Text = isNew ? "Add Device" : "Edit Device",
            Icon = MainForm.ProductIcon,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(760, 560),
            MinimumSize = new Size(620, 420),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var unit = new NumericUpDown { Minimum = 0, Maximum = 255, Value = device.UnitId, Width = 90 };
        var name = new TextBox { Text = device.Name, Width = 320 };
        var enabled = new CheckBox { Text = "Enabled", AutoSize = true, Checked = device.Enabled };
        var description = new TextBox
        {
            Text = device.Description, Width = 320, Multiline = true, Height = 48, ScrollBars = ScrollBars.Vertical
        };
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10)
        };
        header.Controls.Add(new Label { Text = "Unit ID", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        header.Controls.Add(unit, 1, 0);
        header.Controls.Add(new Label { Text = "Name", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        header.Controls.Add(name, 1, 1);
        header.Controls.Add(enabled, 1, 2);
        header.Controls.Add(new Label { Text = "Description", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
        header.Controls.Add(description, 1, 3);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var grids = new Dictionary<ModbusArea, DataGridView>();
        foreach (var area in Enum.GetValues<ModbusArea>())
        {
            var page = new TabPage(AreaTitle(area));
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Start", HeaderText = "Start", FillWeight = 50 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Length", HeaderText = "Length", FillWeight = 50 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Initial", HeaderText = "Initial", FillWeight = 55 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Fill", HeaderText = "Fill hex", FillWeight = 55 });
            var access = new DataGridViewComboBoxColumn { Name = "Access", HeaderText = "Access", FillWeight = 65 };
            access.Items.AddRange(Enum.GetValues<AccessMode>().Cast<object>().ToArray());
            grid.Columns.Add(access);
            grid.Columns.Add(new DataGridViewButtonColumn { Name = "Remove", HeaderText = "", Text = "Remove", UseColumnTextForButtonValue = true, FillWeight = 55 });
            grid.CellContentClick += (_, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == grid.Columns["Remove"]!.Index) grid.Rows.RemoveAt(e.RowIndex);
            };
            var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
            var add = new Button { Text = "Add block", AutoSize = true };
            add.Click += (_, _) => grid.Rows.Add("0", "16", BitInitial(area), "", AccessFor(area));
            toolbar.Controls.Add(add);
            page.Controls.Add(grid);
            page.Controls.Add(toolbar);
            tabs.TabPages.Add(page);
            grids[area] = grid;
        }

        foreach (var (area, grid) in grids)
        {
            IEnumerable<ProfileBlock> blocks = device.Areas
                .Where(pair => Enum.TryParse<ModbusArea>(pair.Key, true, out var parsed) && parsed == area)
                .SelectMany(pair => pair.Value.Blocks);
            foreach (var block in blocks)
                grid.Rows.Add(block.Start, block.Length, InitialText(block.Initial, SlaveDevice.IsBit(area)),
                    block.FillPattern ?? "", block.Access);
        }

        var values = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window
        };
        AddCombo(values, "Area", Enum.GetNames<ModbusArea>(), 80);
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Address", HeaderText = "Address", FillWeight = 45 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Name", FillWeight = 110 });
        AddCombo(values, "Type", Enum.GetNames<DataType>(), 65);
        AddCombo(values, "WordOrder", Enum.GetNames<WordOrder>(), 65);
        AddCombo(values, "Access", Enum.GetNames<AccessMode>(), 65);
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Scale", HeaderText = "Scale", FillWeight = 45 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Offset", HeaderText = "Offset", FillWeight = 45 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Initial", HeaderText = "Initial", FillWeight = 50 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "Unit", FillWeight = 45 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Format", HeaderText = "Format", FillWeight = 50 });
        values.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description", FillWeight = 100 });
        var removeValue = new DataGridViewButtonColumn
        {
            Name = "Remove", HeaderText = "", Text = "Remove", UseColumnTextForButtonValue = true, FillWeight = 50
        };
        values.Columns.Add(removeValue);
        values.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == removeValue.Index) values.Rows.RemoveAt(e.RowIndex);
        };
        foreach (var value in device.Values)
            values.Rows.Add(value.Area.ToString(), value.Address, value.Name, value.Type.ToString(),
                value.WordOrder.ToString(), value.Access.ToString(), value.Scale, value.Offset,
                InitialText(value.Initial, SlaveDevice.IsBit(value.Area)), value.Unit, value.Format, value.Description);
        var valuesPage = new TabPage("Values");
        var valueToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        var addValue = new Button { Text = "Add value", AutoSize = true };
        addValue.Click += (_, _) =>
        {
            int row = values.Rows.Add(ModbusArea.HoldingRegisters.ToString(), 0, "Value", DataType.UInt16.ToString(),
                WordOrder.ABCD.ToString(), AccessMode.ReadWrite.ToString(), "1", "0", "0", "", "", "");
            values.CurrentCell = values.Rows[row].Cells[0];
        };
        valueToolbar.Controls.Add(addValue);
        valuesPage.Controls.Add(values);
        valuesPage.Controls.Add(valueToolbar);
        tabs.TabPages.Add(valuesPage);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8)
        };
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        ProfileDevice? result = null;
        ok.Click += (_, _) =>
        {
            string deviceName = name.Text.Trim();
            if (deviceName.Length == 0)
            {
                MessageBox.Show(dialog, "Device name is required.", "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                name.Focus();
                return;
            }
            if ((isNew || unit.Value != device.UnitId) && profile.Devices.Any(other => other.UnitId == unit.Value))
            {
                MessageBox.Show(dialog, $"Unit ID {unit.Value} is already used by another device.", "Device",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                unit.Focus();
                return;
            }
            var areas = new Dictionary<string, ProfileArea>();
            foreach (var (area, grid) in grids)
            {
                var blocks = new List<ProfileBlock>();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (!int.TryParse(Convert.ToString(row.Cells["Start"].Value, CultureInfo.InvariantCulture), out int start) ||
                        !int.TryParse(Convert.ToString(row.Cells["Length"].Value, CultureInfo.InvariantCulture), out int length) ||
                        start is < 0 or > 65535 || length is < 1 or > 65536)
                    {
                        MessageBox.Show(dialog, $"{AreaTitle(area)}: start must be 0..65535 and length must be 1..65536.",
                            "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        tabs.SelectedTab = tabs.TabPages[AreaIndex(area)];
                        return;
                    }
                    string initial = Convert.ToString(row.Cells["Initial"].Value, CultureInfo.InvariantCulture)?.Trim() ?? "";
                    object value;
                    if (SlaveDevice.IsBit(area))
                    {
                        value = initial is "1" or "true" or "True" or "TRUE";
                    }
                    else if (uint.TryParse(initial, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint word) && word <= ushort.MaxValue)
                    {
                        value = word;
                    }
                    else
                    {
                        MessageBox.Show(dialog, $"{AreaTitle(area)}[{start}]: initial must be a 16-bit unsigned number.",
                            "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    string fill = Convert.ToString(row.Cells["Fill"].Value, CultureInfo.InvariantCulture)?.Trim() ?? "";
                    blocks.Add(new ProfileBlock
                    {
                        Start = start,
                        Length = length,
                        Access = (AccessMode)(row.Cells["Access"].Value ?? AccessFor(area)),
                        Initial = JsonSerializer.SerializeToElement(value),
                        FillPattern = fill.Length == 0 ? null : fill
                    });
                }
                if (blocks.Count == 0) continue;
                string key = AreaKey(area);
                areas[key] = new ProfileArea { Blocks = blocks, Extra = FindArea(device, area)?.Extra };
            }
            var valueDefinitions = new List<ProfileValue>();
            foreach (DataGridViewRow row in values.Rows)
            {
                if (!Enum.TryParse(Convert.ToString(row.Cells["Area"].Value, CultureInfo.InvariantCulture), true, out ModbusArea area) ||
                    !int.TryParse(Convert.ToString(row.Cells["Address"].Value, CultureInfo.InvariantCulture), out int address) ||
                    !Enum.TryParse(Convert.ToString(row.Cells["Type"].Value, CultureInfo.InvariantCulture), true, out DataType type) ||
                    !Enum.TryParse(Convert.ToString(row.Cells["WordOrder"].Value, CultureInfo.InvariantCulture), true, out WordOrder order) ||
                    !Enum.TryParse(Convert.ToString(row.Cells["Access"].Value, CultureInfo.InvariantCulture), true, out AccessMode access))
                {
                    MessageBox.Show(dialog, "Every value row needs a valid area, address, type, word order and access.",
                        "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    tabs.SelectedTab = tabs.TabPages[^1];
                    return;
                }
                string valueName = Convert.ToString(row.Cells["Name"].Value, CultureInfo.InvariantCulture)?.Trim() ?? "";
                if (valueName.Length == 0)
                {
                    MessageBox.Show(dialog, "Every value row needs a name.", "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    tabs.SelectedTab = tabs.TabPages[^1];
                    return;
                }
                string initialText = Convert.ToString(row.Cells["Initial"].Value, CultureInfo.InvariantCulture)?.Trim() ?? "";
                JsonElement initialElement;
                if (SlaveDevice.IsBit(area))
                {
                    initialElement = JsonSerializer.SerializeToElement(initialText is "1" or "true" or "True" or "TRUE");
                }
                else if (decimal.TryParse(initialText, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal initial))
                {
                    initialElement = JsonSerializer.SerializeToElement(initial);
                }
                else
                {
                    MessageBox.Show(dialog, $"Value {valueName}: initial value must be a number.",
                        "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    tabs.SelectedTab = tabs.TabPages[^1];
                    return;
                }
                decimal scale = decimal.TryParse(Convert.ToString(row.Cells["Scale"].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsedScale) ? parsedScale : 1;
                decimal offset = decimal.TryParse(Convert.ToString(row.Cells["Offset"].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsedOffset) ? parsedOffset : 0;
                valueDefinitions.Add(new ProfileValue
                {
                    Area = area,
                    Address = address,
                    Name = valueName,
                    Type = type,
                    WordOrder = order,
                    Access = access,
                    Scale = scale,
                    Offset = offset,
                    Initial = initialElement,
                    Unit = Convert.ToString(row.Cells["Unit"].Value, CultureInfo.InvariantCulture) ?? "",
                    Format = Convert.ToString(row.Cells["Format"].Value, CultureInfo.InvariantCulture) ?? "",
                    Description = Convert.ToString(row.Cells["Description"].Value, CultureInfo.InvariantCulture) ?? ""
                });
            }
            device.UnitId = (int)unit.Value;
            device.Name = deviceName;
            device.Enabled = enabled.Checked;
            device.Description = description.Text;
            device.Areas = areas;
            device.Values = valueDefinitions;
            try
            {
                ProfileJson.Validate(new DeviceProfile { Transport = profile.Transport, Devices = [device] });
            }
            catch (ProfileValidationException ex)
            {
                MessageBox.Show(dialog, ex.Message + "\n\nTip: existing value definitions must still fit the blocks.",
                    "Device", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            result = device;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        };
        cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); };

        dialog.Controls.Add(tabs);
        dialog.Controls.Add(header);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(owner);
        return result;
    }

    private static void AddCombo(DataGridView grid, string name, IEnumerable<string> items, float weight)
    {
        var column = new DataGridViewComboBoxColumn { Name = name, HeaderText = name, FillWeight = weight };
        column.Items.AddRange(items.Cast<object>().ToArray());
        grid.Columns.Add(column);
    }

    private static int FirstFreeUnit(DeviceProfile profile) =>
        Enumerable.Range(0, 256).FirstOrDefault(candidate => profile.Devices.All(device => device.UnitId != candidate));

    private static ProfileArea? FindArea(ProfileDevice device, ModbusArea area) =>
        device.Areas.Where(pair => Enum.TryParse<ModbusArea>(pair.Key, true, out var parsed) && parsed == area)
            .Select(pair => pair.Value).FirstOrDefault();

    private static string InitialText(JsonElement value, bool bit)
    {
        if (bit) return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? (value.GetBoolean() ? "1" : "0") : value.ToString();
        return value.ValueKind == JsonValueKind.Number ? value.GetRawText() : "0";
    }

    private static string BitInitial(ModbusArea area) => SlaveDevice.IsBit(area) ? "0" : "0";

    private static AccessMode AccessFor(ModbusArea area) =>
        area is ModbusArea.DiscreteInputs or ModbusArea.InputRegisters ? AccessMode.ReadOnly : AccessMode.ReadWrite;

    private static string AreaKey(ModbusArea area) => area switch
    {
        ModbusArea.Coils => "coils",
        ModbusArea.DiscreteInputs => "discreteInputs",
        ModbusArea.HoldingRegisters => "holdingRegisters",
        _ => "inputRegisters"
    };

    private static int AreaIndex(ModbusArea area) => (int)area;

    private static string AreaTitle(ModbusArea area) => area switch
    {
        ModbusArea.Coils => "Coils",
        ModbusArea.DiscreteInputs => "Discrete inputs",
        ModbusArea.HoldingRegisters => "Holding registers",
        _ => "Input registers"
    };
}
