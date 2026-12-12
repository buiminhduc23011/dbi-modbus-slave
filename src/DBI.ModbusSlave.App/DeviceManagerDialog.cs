using System.Text.Json;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

/// <summary>Add, edit, duplicate or remove devices. Works on a validated draft profile.</summary>
internal sealed class DeviceManagerDialog : Form
{
    private readonly DeviceProfile draft;
    private readonly DataGridView grid = new();
    private readonly List<ProfileDevice> devices = [];

    public DeviceProfile? Result { get; private set; }

    public DeviceManagerDialog(DeviceProfile source)
    {
        draft = ProfileJson.Load(ProfileJson.Save(source));
        Text = "Device Manager";
        Icon = MainForm.ProductIcon;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 500);
        MinimumSize = new Size(620, 360);
        AutoScaleMode = AutoScaleMode.Dpi;
        BuildLayout();
        Reload();
    }

    private void BuildLayout()
    {
        grid.Dock = DockStyle.Fill;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.BackgroundColor = SystemColors.Window;
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Enabled", HeaderText = "Enabled", FillWeight = 45 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "Unit", FillWeight = 40 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Name", FillWeight = 150 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Areas", HeaderText = "Areas", FillWeight = 180 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Values", HeaderText = "Values", FillWeight = 45 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", FillWeight = 60 });
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditSelected(); };

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 4) };
        var add = new Button { Text = "Add…", AutoSize = true };
        var edit = new Button { Text = "Edit…", AutoSize = true };
        var duplicate = new Button { Text = "Duplicate", AutoSize = true };
        var delete = new Button { Text = "Delete", AutoSize = true };
        add.Click += (_, _) => AddDevice();
        edit.Click += (_, _) => EditSelected();
        duplicate.Click += (_, _) => DuplicateSelected();
        delete.Click += (_, _) => DeleteSelected();
        toolbar.Controls.AddRange([add, edit, duplicate, delete]);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8, 6, 8, 8)
        };
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true };
        ok.Click += (_, _) =>
        {
            try
            {
                ProfileJson.Validate(draft);
                Result = draft;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (ProfileValidationException ex)
            {
                MessageBox.Show(this, ex.Message, "Device Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        buttons.Controls.AddRange([cancel, ok]);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(grid);
        Controls.Add(toolbar);
        Controls.Add(buttons);
    }

    private void Reload(int selectUnit = -1)
    {
        devices.Clear();
        devices.AddRange(draft.Devices.OrderBy(item => item.UnitId));
        grid.Rows.Clear();
        foreach (var device in devices)
        {
            int index = grid.Rows.Add(device.Enabled ? "Yes" : "No", device.UnitId.ToString(),
                device.Name, DescribeAreas(device), device.Values.Count.ToString(), "OK");
            grid.Rows[index].Tag = device;
            if (!device.Enabled) grid.Rows[index].DefaultCellStyle.ForeColor = SystemColors.GrayText;
        }
        int target = devices.FindIndex(item => item.UnitId == selectUnit);
        if (target >= 0)
        {
            grid.Rows[target].Selected = true;
            grid.CurrentCell = grid.Rows[target].Cells[0];
        }
    }

    private static string DescribeAreas(ProfileDevice device)
    {
        static int Count(ProfileDevice value, ModbusArea area) =>
            value.Areas.Where(pair => Enum.TryParse<ModbusArea>(pair.Key, true, out var parsed) && parsed == area)
                .Sum(pair => pair.Value.Blocks.Sum(block => block.Length));
        return $"C{Count(device, ModbusArea.Coils)}  DI{Count(device, ModbusArea.DiscreteInputs)}  " +
               $"HR{Count(device, ModbusArea.HoldingRegisters)}  IR{Count(device, ModbusArea.InputRegisters)}";
    }

    private ProfileDevice? Selected =>
        grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as ProfileDevice : null;

    private void AddDevice()
    {
        int unit = Enumerable.Range(0, 256).FirstOrDefault(candidate => draft.Devices.All(device => device.UnitId != candidate));
        var device = new ProfileDevice
        {
            UnitId = unit,
            Name = $"Device {unit}",
            Areas = DefaultAreas()
        };
        if (!EditDevice(device, isNew: true)) return;
        draft.Devices.Add(device);
        ApplyDraft(() => Reload(device.UnitId), delete: () => draft.Devices.Remove(device));
    }

    private void EditSelected()
    {
        var selected = Selected;
        if (selected is null) return;
        var edit = Clone(selected);
        if (!EditDevice(edit, isNew: false)) return;
        int index = draft.Devices.IndexOf(selected);
        draft.Devices[index] = edit;
        ApplyDraft(() => Reload(edit.UnitId), delete: () => draft.Devices[index] = selected);
    }

    private void DuplicateSelected()
    {
        var selected = Selected;
        if (selected is null) return;
        int unit = Enumerable.Range(0, 256).FirstOrDefault(candidate => draft.Devices.All(device => device.UnitId != candidate));
        var copy = Clone(selected);
        copy.UnitId = unit;
        copy.Name = selected.Name + " copy";
        draft.Devices.Add(copy);
        ApplyDraft(() => Reload(copy.UnitId), delete: () => draft.Devices.Remove(copy));
    }

    private void DeleteSelected()
    {
        var selected = Selected;
        if (selected is null) return;
        if (MessageBox.Show(this, $"Delete device {selected.UnitId} — {selected.Name}?", "Device Manager",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        draft.Devices.Remove(selected);
        Reload();
    }

    private void ApplyDraft(Action apply, Action delete)
    {
        try { ProfileJson.Validate(draft); }
        catch (ProfileValidationException ex)
        {
            delete();
            MessageBox.Show(this, ex.Message, "Device Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        apply();
    }

    private bool EditDevice(ProfileDevice device, bool isNew)
    {
        using var dialog = new DialogLayout(isNew ? "Add Device" : "Edit Device");
        var unit = new NumericUpDown { Minimum = 0, Maximum = 255, Value = device.UnitId, Width = 90 };
        var name = new TextBox { Text = device.Name, Width = 300 };
        var enabled = new CheckBox { Text = "Enabled", AutoSize = true, Checked = device.Enabled };
        var description = new TextBox { Text = device.Description, Multiline = true, Width = 300, Height = 48, ScrollBars = ScrollBars.Vertical };
        dialog.Row("Unit ID", unit);
        dialog.Row("Name", name);
        dialog.Row("", enabled);
        dialog.Row("Description", description);

        var editors = new Dictionary<ModbusArea, (NumericUpDown Start, NumericUpDown Length, ComboBox Access)>();
        foreach (var area in Enum.GetValues<ModbusArea>())
        {
            ProfileBlock? block = device.Areas
                .Where(pair => Enum.TryParse<ModbusArea>(pair.Key, true, out var parsed) && parsed == area)
                .SelectMany(pair => pair.Value.Blocks).FirstOrDefault();
            var start = new NumericUpDown { Minimum = 0, Maximum = 65535, Value = Math.Clamp(block?.Start ?? 0, 0, 65535), Width = 100 };
            var length = new NumericUpDown { Minimum = 0, Maximum = 65536, Value = Math.Clamp(block?.Length ?? 0, 0, 65536), Width = 100 };
            var access = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            access.Items.AddRange(Enum.GetValues<AccessMode>().Cast<object>().ToArray());
            access.SelectedItem = block?.Access ?? (area is ModbusArea.DiscreteInputs or ModbusArea.InputRegisters ? AccessMode.ReadOnly : AccessMode.ReadWrite);
            string label = area switch
            {
                ModbusArea.Coils => "Coils",
                ModbusArea.DiscreteInputs => "Discrete inputs",
                ModbusArea.HoldingRegisters => "Holding registers",
                _ => "Input registers"
            };
            dialog.Row(label + " start", start);
            dialog.Row(label + " length", length);
            dialog.Row(label + " access", access);
            editors[area] = (start, length, access);
        }
        var note = new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText,
            Text = "Length 0 removes the area. Saving replaces each area with a single block at the given start address; existing value definitions must still fit."
        };
        dialog.Row("", note);

        bool accepted = false;
        dialog.AcceptButton = dialog.Button("OK", () =>
        {
            string deviceName = name.Text.Trim();
            if (deviceName.Length == 0)
            {
                MessageBox.Show(dialog, "Device name is required.", "Device Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                name.Focus();
                return;
            }
            if ((isNew || unit.Value != device.UnitId) && draft.Devices.Any(other => other.UnitId == unit.Value))
            {
                MessageBox.Show(dialog, $"Unit ID {unit.Value} is already used by another device.", "Device Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                unit.Focus();
                return;
            }
            bool collapsed = device.Areas.Values.Any(area => area.Blocks.Count > 1);
            if (collapsed && MessageBox.Show(dialog, "This device has multiple blocks in at least one area. Saving will collapse each area to one block. Continue?",
                    "Device Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var areas = new Dictionary<string, ProfileArea>();
            foreach (var (area, editor) in editors)
            {
                int length = (int)editor.Length.Value;
                if (length == 0) continue;
                string key = area switch
                {
                    ModbusArea.Coils => "coils",
                    ModbusArea.DiscreteInputs => "discreteInputs",
                    ModbusArea.HoldingRegisters => "holdingRegisters",
                    _ => "inputRegisters"
                };
                // Preserve the existing initial/fill pattern and extension data when the area survives.
                ProfileArea? previousArea = device.Areas
                    .Where(pair => Enum.TryParse<ModbusArea>(pair.Key, true, out var parsed) && parsed == area)
                    .Select(pair => pair.Value)
                    .FirstOrDefault();
                ProfileBlock? previousBlock = previousArea?.Blocks.FirstOrDefault();
                areas[key] = new ProfileArea
                {
                    Extra = previousArea?.Extra,
                    Blocks = [new ProfileBlock
                    {
                        Start = (int)editor.Start.Value,
                        Length = length,
                        Access = (AccessMode)editor.Access.SelectedItem!,
                        Initial = previousBlock?.Initial ?? (SlaveDevice.IsBit(area)
                            ? JsonSerializer.SerializeToElement(false)
                            : JsonSerializer.SerializeToElement(0)),
                        FillPattern = previousBlock?.FillPattern,
                        Extra = previousBlock?.Extra
                    }]
                };
            }
            device.Name = deviceName;
            device.UnitId = (int)unit.Value;
            device.Enabled = enabled.Checked;
            device.Description = description.Text;
            device.Areas = areas;
            try
            {
                ProfileJson.Validate(new DeviceProfile { Transport = draft.Transport, Devices = [device] });
            }
            catch (ProfileValidationException ex)
            {
                MessageBox.Show(dialog, ex.Message + "\n\nTip: existing value definitions may no longer fit the new blocks.",
                    "Device Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            accepted = true;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        });
        dialog.Button("Cancel", () => { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); });
        dialog.ShowDialog(this);
        return accepted;
    }

    private static ProfileDevice Clone(ProfileDevice device) =>
        ProfileJson.Load(ProfileJson.Save(new DeviceProfile { Devices = [device] })).Devices[0];

    private static Dictionary<string, ProfileArea> DefaultAreas() => new()
    {
        ["coils"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 32 }] },
        ["discreteInputs"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 32, Access = AccessMode.ReadOnly }] },
        ["holdingRegisters"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 100 }] },
        ["inputRegisters"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 100, Access = AccessMode.ReadOnly }] }
    };
}
