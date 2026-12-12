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
        var add = new Button { Text = "Addâ€¦", AutoSize = true };
        var edit = new Button { Text = "Editâ€¦", AutoSize = true };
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
        var device = DeviceEditDialog.Show(this, draft, null, isNew: true);
        if (device is null) return;
        draft.Devices.Add(device);
        ApplyDraft(() => Reload(device.UnitId), delete: () => draft.Devices.Remove(device));
    }

    private void EditSelected()
    {
        var selected = Selected;
        if (selected is null) return;
        var edit = DeviceEditDialog.Show(this, draft, selected, isNew: false);
        if (edit is null) return;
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
        if (MessageBox.Show(this, $"Delete device {selected.UnitId} â€” {selected.Name}?", "Device Manager",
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

    private static ProfileDevice Clone(ProfileDevice device) =>
        ProfileJson.Load(ProfileJson.Save(new DeviceProfile { Devices = [device] })).Devices[0];
}
