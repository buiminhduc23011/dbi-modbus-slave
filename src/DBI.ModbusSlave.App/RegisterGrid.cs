using System.Globalization;
using System.Runtime.InteropServices;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

/// <summary>Editable register/bit grid for one area of one slave device.</summary>
internal sealed class RegisterGrid : UserControl
{
    private const int MaxRows = 4096;
    private const int ValueColumn = 2;

    private sealed record RowInfo(int Address, int BlockStart, int BlockLength, ValueDefinition? Definition,
        bool Continuation, bool IsBit);

    private readonly DataGridView grid = new();
    private readonly Label banner = new()
    {
        Dock = DockStyle.Top, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 6, 0), ForeColor = SystemColors.GrayText, Visible = false
    };
    private readonly List<RowInfo> rows = [];
    private SlaveDevice? device;
    private ModbusArea area;
    private bool refreshing;
    private object? editStartValue;

    internal void CommitEdit() => grid.EndEdit();

    public event Action<string>? Status;

    public RegisterGrid()
    {
        grid.Dock = DockStyle.Fill;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        grid.RowTemplate.Height = 22;
        grid.BackgroundColor = SystemColors.Window;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        grid.CellBeginEdit += (_, e) => editStartValue = grid[e.ColumnIndex, e.RowIndex].Value;
        grid.CellEndEdit += OnCellEndEdit;
        grid.CellValueChanged += OnCellValueChanged;
        grid.KeyDown += OnKeyDown;
        Controls.Add(grid);
        Controls.Add(banner);
    }

    public void Bind(SlaveDevice? value, ModbusArea targetArea)
    {
        device = value;
        area = targetArea;
        rows.Clear();
        grid.Rows.Clear();
        grid.Columns.Clear();
        bool bits = SlaveDevice.IsBit(targetArea);
        ConfigureColumns(bits);
        banner.Visible = false;
        if (device is null)
        {
            banner.Text = "No device selected.";
            banner.Visible = true;
            return;
        }

        var definitions = device.Values
            .Where(item => item.Area == targetArea)
            .GroupBy(item => item.Address)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(item => item.Width).First());
        // Continuation addresses are precomputed once: scanning every definition per row froze the UI
        // on devices with many multi-register values.
        var simulated = device.Simulation.Where(rule => rule.Area == targetArea && rule.Behavior != "manual")
            .ToLookup(rule => rule.Address);
        var continuationAddresses = new HashSet<int>();
        foreach (var (startAddress, definition) in definitions)
            for (int offset = 1; offset < definition.Width; offset++)
                continuationAddresses.Add(startAddress + offset);
        var blocks = device.Areas.Where(block => block.Area == targetArea).OrderBy(block => block.Start).ToArray();
        int total = blocks.Sum(block => block.Length);
        int created = 0;
        foreach (var block in blocks)
        {
            int count = Math.Min(block.Length, MaxRows - created);
            for (int i = 0; i < count; i++)
            {
                int address = block.Start + i;
                ValueDefinition? definition = null;
                bool isDefinitionStart = definitions.TryGetValue(address, out var found);
                if (isDefinitionStart) definition = found;
                bool continuation = !isDefinitionStart && continuationAddresses.Contains(address);
                if (continuation) definition = null;
                var info = new RowInfo(address, block.Start, block.Length, isDefinitionStart ? definition : null,
                    continuation, bits);
                rows.Add(info);
                int index = grid.Rows.Add();
                DataGridViewRow row = grid.Rows[index];
                row.Cells[0].Value = address.ToString(CultureInfo.InvariantCulture);
                row.Cells[0].ReadOnly = true;
                if (bits)
                {
                    row.Cells[1].Value = isDefinitionStart ? definition!.Name : "";
                    row.Cells[1].ReadOnly = true;
                    row.Cells[ValueColumn].ReadOnly = false;
                    row.Cells[3].Value = (isDefinitionStart ? definition!.Access : block.Access).ToString();
                    row.Cells[3].ReadOnly = true;
                }
                else
                {
                    row.Cells[1].Value = isDefinitionStart
                        ? definition!.Name + (definition.Unit.Length > 0 ? $" [{definition.Unit}]" : "")
                        : continuation ? "→" : "";
                    row.Cells[1].ReadOnly = true;
                    row.Cells[ValueColumn].ReadOnly = continuation;
                    row.Cells[3].ReadOnly = true;
                    row.Cells[4].ReadOnly = true;
                    row.Cells[5].Value = isDefinitionStart ? definition!.Type.ToString() : "";
                    row.Cells[5].ReadOnly = true;
                    row.Cells[6].Value = (isDefinitionStart ? definition!.Access : block.Access).ToString();
                    row.Cells[6].ReadOnly = true;
                }
                if (simulated[address].FirstOrDefault() is { } rule)
                {
                    row.Cells[ValueColumn].Style.BackColor = Color.LightCyan;
                    row.Cells[ValueColumn].ToolTipText = $"Simulation: {rule.Behavior}, every {rule.IntervalMs} ms while running";
                }
                if (continuation) row.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
            created += count;
        }
        if (total > created)
        {
            banner.Text = $"Showing the first {created:N0} of {total:N0} addresses. Use a profile with smaller blocks to see them all.";
            banner.Visible = true;
        }
        RefreshValues();
    }

    private void ConfigureColumns(bool bits)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Address", HeaderText = "Address", ReadOnly = true, FillWeight = 55,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name", HeaderText = "Name", ReadOnly = true, FillWeight = 130,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        if (bits)
        {
            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Value", HeaderText = "Value", FillWeight = 50,
                SortMode = DataGridViewColumnSortMode.NotSortable, FalseValue = false, TrueValue = true
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Access", HeaderText = "Access", ReadOnly = true, FillWeight = 50,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }
        else
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Value", HeaderText = "Value", FillWeight = 100,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Signed", HeaderText = "Signed", ReadOnly = true, FillWeight = 55,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Hex", HeaderText = "Hex", ReadOnly = true, FillWeight = 55,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Type", HeaderText = "Type", ReadOnly = true, FillWeight = 55,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Access", HeaderText = "Access", ReadOnly = true, FillWeight = 55,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }
    }

    public void RefreshValues()
    {
        if (device is null || rows.Count == 0) return;
        refreshing = true;
        try
        {
            var cache = new Dictionary<(int Start, int Length), ushort[]>();
            for (int index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                if (!cache.TryGetValue((row.BlockStart, row.BlockLength), out ushort[]? data))
                {
                    if (!device.TryRead(area, row.BlockStart, row.BlockLength, out data, local: true))
                        continue;
                    cache[(row.BlockStart, row.BlockLength)] = data;
                }
                DataGridViewRow viewRow = grid.Rows[index];
                bool editing = grid.IsCurrentCellInEditMode && grid.CurrentCell?.RowIndex == index;
                int offset = row.Address - row.BlockStart;
                if (row.IsBit)
                {
                    if (!editing) viewRow.Cells[ValueColumn].Value = data[offset] != 0;
                    continue;
                }
                ushort word = data[offset];
                viewRow.Cells[3].Value = ValueCodec.FormatSigned(word);
                viewRow.Cells[4].Value = ValueCodec.FormatHex(word);
                if (row.Definition is not null && !row.Continuation)
                {
                    if (!editing)
                    {
                        try { viewRow.Cells[ValueColumn].Value = FormatEngineering(row.Definition, data.AsSpan(offset, row.Definition.Width)); }
                        catch (Exception ex) when (ex is ArgumentException or OverflowException) { viewRow.Cells[ValueColumn].Value = "?"; }
                    }
                }
                else if (!row.Continuation && !editing)
                {
                    viewRow.Cells[ValueColumn].Value = ValueCodec.FormatUnsigned(word);
                }
            }
        }
        finally
        {
            refreshing = false;
        }
    }

    private static string FormatEngineering(ValueDefinition definition, ReadOnlySpan<ushort> registers)
    {
        decimal value = ValueCodec.Decode(definition, registers);
        string format = definition.Format;
        if (string.IsNullOrWhiteSpace(format))
            format = definition.Type switch
            {
                DataType.Float32 => "0.######",
                DataType.Float64 => "0.############",
                _ => ""
            };
        if (format.Length > 0)
        {
            try { return value.ToString(format, CultureInfo.InvariantCulture); }
            catch (FormatException) { /* Fall back to an invariant representation. */ }
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private void OnCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (refreshing || e.RowIndex < 0 || e.RowIndex >= rows.Count) return;
        var info = rows[e.RowIndex];
        if (info.IsBit || info.Continuation) return;
        object? value = grid.Rows[e.RowIndex].Cells[ValueColumn].Value;
        if (Equals(value, editStartValue)) return;
        if (info.Definition is not null)
        {
            if (!decimal.TryParse(value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal engineering))
            {
                Status?.Invoke($"'{value}' is not a valid number for {info.Definition.Name}.");
                RefreshValues();
                return;
            }
            try
            {
                ushort[] words = ValueCodec.Encode(info.Definition, engineering);
                if (!device!.TryWrite(area, info.Address, words, local: true))
                    Status?.Invoke("The value is outside the configured block.");
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidCastException)
            {
                Status?.Invoke(ex.Message);
            }
        }
        else if (TryParseRegister(value, out ushort register))
        {
            if (!device!.TryWrite(area, info.Address, [register], local: true))
                Status?.Invoke("The register is outside the configured block.");
        }
        else
        {
            Status?.Invoke($"'{value}' is not a valid register value (use decimal or 0xHEX).");
        }
        RefreshValues();
    }

    private void OnCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (refreshing || e.RowIndex < 0 || e.RowIndex >= rows.Count || e.ColumnIndex != ValueColumn) return;
        var info = rows[e.RowIndex];
        if (!info.IsBit) return;
        bool value = grid.Rows[e.RowIndex].Cells[ValueColumn].Value is true;
        device!.TryWrite(area, info.Address, [value ? (ushort)1 : (ushort)0], local: true);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.V) PasteFromClipboard();
    }

    private void PasteFromClipboard()
    {
        if (device is null || rows.Count == 0 || grid.CurrentCell is null) return;
        string text;
        try { text = Clipboard.GetText(); } catch (ExternalException) { return; }
        string[] lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int startRow = grid.CurrentCell.RowIndex;
        bool bits = SlaveDevice.IsBit(area);
        if (bits && grid.CurrentCell.ColumnIndex != ValueColumn) return;
        int pasted = 0;
        for (int i = 0; i < lines.Length && startRow + i < rows.Count; i++)
        {
            string cell = lines[i].Split('\t')[0].Trim();
            if (cell.Length == 0) continue;
            var info = rows[startRow + i];
            if (info.Continuation) continue;
            if (bits)
            {
                bool bit = cell is "1" or "true" or "True" or "TRUE";
                if (device.TryWrite(area, info.Address, [bit ? (ushort)1 : (ushort)0], local: true)) pasted++;
            }
            else if (info.Definition is not null && decimal.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal engineering))
            {
                try
                {
                    if (device.TryWrite(area, info.Address, ValueCodec.Encode(info.Definition, engineering), local: true)) pasted++;
                }
                catch (Exception ex) when (ex is ArgumentException or OverflowException) { }
            }
            else if (TryParseRegister(cell, out ushort register) &&
                     device.TryWrite(area, info.Address, [register], local: true))
            {
                pasted++;
            }
        }
        Status?.Invoke($"Pasted {pasted} value(s) starting at row {startRow + 1}.");
        RefreshValues();
    }

    private static bool TryParseRegister(object? value, out ushort result)
    {
        string text = value?.ToString()?.Trim() ?? "";
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ushort.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
        if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out result)) return true;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int signed))
        {
            result = unchecked((ushort)signed);
            return true;
        }
        return false;
    }
}
