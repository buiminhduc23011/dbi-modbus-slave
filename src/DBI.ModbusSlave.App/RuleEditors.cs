using System.Globalization;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal static class SimulationEditor
{
    public static DeviceProfile? Show(IWin32Window owner, DeviceProfile source, int unitId)
    {
        DeviceProfile draft = ProfileJson.Load(ProfileJson.Save(source));
        ProfileDevice? target = draft.Devices.FirstOrDefault(item => item.UnitId == unitId);
        if (target is null)
        {
            MessageBox.Show(owner, "Select a device before editing simulation rules.", "Simulation",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        using var dialog = new Form
        {
            Text = $"Simulation — unit {unitId} {target.Name}",
            Icon = MainForm.ProductIcon,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(980, 500),
            MinimumSize = new Size(720, 380),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var grid = RuleGrid();
        AddCombo(grid, "Area", Enum.GetNames<ModbusArea>(), 80);
        AddText(grid, "Address", 60);
        AddCombo(grid, "Behavior", ProfileJson.SimulationBehaviors, 100);
        AddText(grid, "IntervalMs", 65);
        AddText(grid, "Min", 55);
        AddText(grid, "Max", 55);
        AddText(grid, "Amplitude", 60);
        AddText(grid, "Offset", 60);
        AddText(grid, "PeriodMs", 60);
        AddText(grid, "From", 55);
        AddText(grid, "To", 55);
        AddText(grid, "Step", 55);
        AddText(grid, "Seed", 55);
        AddText(grid, "Loop", 45);
        AddText(grid, "Pattern", 100);
        var remove = new DataGridViewButtonColumn
        {
            Name = "Remove", HeaderText = "", Text = "Remove", UseColumnTextForButtonValue = true, Width = 70
        };
        grid.Columns.Add(remove);
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == remove.Index) grid.Rows.RemoveAt(e.RowIndex);
        };

        foreach (var rule in target.Simulation)
        {
            grid.Rows.Add(rule.Target.Area.ToString(), rule.Target.Address, rule.Behavior, rule.IntervalMs,
                Text(rule.Min), Text(rule.Max), Text(rule.Amplitude), Text(rule.Offset), Text(rule.PeriodMs),
                Text(rule.From), Text(rule.To), Text(rule.Step), Text(rule.Seed), rule.Loop ?? true,
                rule.Pattern is null ? "" : string.Join(",", rule.Pattern));
        }

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var add = new Button { Text = "Add rule", AutoSize = true };
        add.Click += (_, _) =>
        {
            int row = grid.Rows.Add(ModbusArea.HoldingRegisters.ToString(), 0, "increment", 1000,
                "", "", "", "", "", "", "", "", "", "True", "");
            grid.CurrentCell = grid.Rows[row].Cells[0];
        };
        toolbar.Controls.Add(add);

        var buttons = Buttons(dialog);
        var ok = (Button)buttons.Controls[1];
        var cancel = (Button)buttons.Controls[0];
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        DeviceProfile? result = null;
        ok.Click += (_, _) =>
        {
            var rules = new List<ProfileSimulation>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!Enum.TryParse(Convert.ToString(row.Cells["Area"].Value, CultureInfo.InvariantCulture), true, out ModbusArea area) ||
                    !int.TryParse(Convert.ToString(row.Cells["Address"].Value, CultureInfo.InvariantCulture), out int address) ||
                    !int.TryParse(Convert.ToString(row.Cells["IntervalMs"].Value, CultureInfo.InvariantCulture), out int interval))
                {
                    MessageBox.Show(dialog, "Simulation rows need a valid area, address and interval.", "Simulation",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var rule = new ProfileSimulation
                {
                    Target = new ProfileTarget { Area = area, Address = address },
                    Behavior = Convert.ToString(row.Cells["Behavior"].Value, CultureInfo.InvariantCulture) ?? "manual",
                    IntervalMs = interval,
                    Min = Decimal(row.Cells["Min"].Value), Max = Decimal(row.Cells["Max"].Value),
                    Amplitude = Decimal(row.Cells["Amplitude"].Value), Offset = Decimal(row.Cells["Offset"].Value),
                    PeriodMs = Int(row.Cells["PeriodMs"].Value), From = Decimal(row.Cells["From"].Value),
                    To = Decimal(row.Cells["To"].Value), Step = Decimal(row.Cells["Step"].Value),
                    Seed = Int(row.Cells["Seed"].Value),
                    Loop = Bool(row.Cells["Loop"].Value),
                    Pattern = Pattern(row.Cells["Pattern"].Value)
                };
                rules.Add(rule);
            }
            target.Simulation = rules;
            try { ProfileJson.Validate(draft); }
            catch (ProfileValidationException ex)
            {
                MessageBox.Show(dialog, ex.Message, "Simulation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            result = draft;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        };
        cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); };
        dialog.Controls.Add(grid);
        dialog.Controls.Add(toolbar);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(owner);
        return result;
    }

    private static DataGridView RuleGrid() => new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, BackgroundColor = SystemColors.Window
    };

    private static void AddText(DataGridView grid, string name, int width) =>
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = name, Width = width });

    private static void AddCombo(DataGridView grid, string name, IEnumerable<string> values, int width)
    {
        var column = new DataGridViewComboBoxColumn { Name = name, HeaderText = name, Width = width };
        column.Items.AddRange(values.Cast<object>().ToArray());
        grid.Columns.Add(column);
    }

    private static FlowLayoutPanel Buttons(Form dialog)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8)
        };
        panel.Controls.Add(new Button { Text = "Cancel", AutoSize = true });
        panel.Controls.Add(new Button { Text = "OK", AutoSize = true });
        return panel;
    }

    private static string Text(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static decimal? Decimal(object? value) =>
        decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) ? parsed : null;
    private static int? Int(object? value) =>
        int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
    private static bool Bool(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) is "True" or "true" or "1";
    private static List<decimal>? Pattern(object? value)
    {
        string text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (text.Length == 0) return null;
        var result = new List<decimal>();
        foreach (string part in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!decimal.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed)) return null;
            result.Add(parsed);
        }
        return result;
    }
}

internal static class FaultEditor
{
    public static DeviceProfile? Show(IWin32Window owner, DeviceProfile source, int unitId)
    {
        DeviceProfile draft = ProfileJson.Load(ProfileJson.Save(source));
        ProfileDevice? target = draft.Devices.FirstOrDefault(item => item.UnitId == unitId);
        if (target is null)
        {
            MessageBox.Show(owner, "Select a device before editing fault rules.", "Fault rules",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        using var dialog = new Form
        {
            Text = $"Fault rules — unit {unitId} {target.Name}",
            Icon = MainForm.ProductIcon,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(900, 460),
            MinimumSize = new Size(680, 360),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, BackgroundColor = SystemColors.Window
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FC", HeaderText = "FC", Width = 60 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Start", HeaderText = "Start", Width = 70 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "End", HeaderText = "End", Width = 70 });
        var action = new DataGridViewComboBoxColumn { Name = "Action", HeaderText = "Action", Width = 100 };
        action.Items.AddRange(ProfileJson.FaultActions.Cast<object>().ToArray());
        grid.Columns.Add(action);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Exception", HeaderText = "Exception", Width = 75 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Probability", HeaderText = "Probability", Width = 80 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DelayMs", HeaderText = "Delay ms", Width = 75 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description", Width = 250 });
        var remove = new DataGridViewButtonColumn { Name = "Remove", HeaderText = "", Text = "Remove", UseColumnTextForButtonValue = true, Width = 70 };
        grid.Columns.Add(remove);
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == remove.Index) grid.Rows.RemoveAt(e.RowIndex);
        };
        foreach (var rule in target.Faults)
            grid.Rows.Add(rule.FunctionCode, rule.AddressStart, rule.AddressEnd, rule.Action,
                rule.ExceptionCode ?? 4, rule.Probability, rule.DelayMs ?? 0, rule.Description);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var add = new Button { Text = "Add rule", AutoSize = true };
        add.Click += (_, _) => grid.Rows.Add(3, 0, 0, "exception", 4, 1.0m, 0, "");
        toolbar.Controls.Add(add);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8)
        };
        var cancel = new Button { Text = "Cancel", AutoSize = true };
        var ok = new Button { Text = "OK", AutoSize = true };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        DeviceProfile? result = null;
        ok.Click += (_, _) =>
        {
            var rules = new List<ProfileFault>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!byte.TryParse(Convert.ToString(row.Cells["FC"].Value, CultureInfo.InvariantCulture), out byte function) ||
                    !int.TryParse(Convert.ToString(row.Cells["Start"].Value, CultureInfo.InvariantCulture), out int start) ||
                    !int.TryParse(Convert.ToString(row.Cells["End"].Value, CultureInfo.InvariantCulture), out int end) ||
                    !decimal.TryParse(Convert.ToString(row.Cells["Probability"].Value, CultureInfo.InvariantCulture), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out decimal probability))
                {
                    MessageBox.Show(dialog, "Fault rows need a valid function code, range and probability.", "Fault rules",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                rules.Add(new ProfileFault
                {
                    FunctionCode = function,
                    AddressStart = start,
                    AddressEnd = end,
                    Action = Convert.ToString(row.Cells["Action"].Value, CultureInfo.InvariantCulture) ?? "exception",
                    ExceptionCode = byte.TryParse(Convert.ToString(row.Cells["Exception"].Value, CultureInfo.InvariantCulture), out byte code) ? code : (byte)4,
                    Probability = probability,
                    DelayMs = int.TryParse(Convert.ToString(row.Cells["DelayMs"].Value, CultureInfo.InvariantCulture), out int delay) ? delay : 0,
                    Description = Convert.ToString(row.Cells["Description"].Value, CultureInfo.InvariantCulture) ?? ""
                });
            }
            target.Faults = rules;
            try { ProfileJson.Validate(draft); }
            catch (ProfileValidationException ex)
            {
                MessageBox.Show(dialog, ex.Message, "Fault rules", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            result = draft;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        };
        cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); };
        dialog.Controls.Add(grid);
        dialog.Controls.Add(toolbar);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(owner);
        return result;
    }
}
