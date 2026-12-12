using System.Globalization;
using System.Runtime.InteropServices;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal enum GridFormat { Auto, Signed, Unsigned, Hex, Binary, Float32, Float64, Ascii }

/// <summary>Editable register/bit grid for one area of one slave device.</summary>
internal sealed class RegisterGrid : UserControl
{
    private const int MaxRows = 4096;
    private const int ValueColumn = 2;

    private int rangeStart = -1;
    private int rangeCount;
    private bool addressBaseOne;
    private bool addressInCell;
    private bool sixDigitAddresses;
    private bool hideNameColumn;
    private string filterText = "";

    internal GridFormat Format { get; set; } = GridFormat.Auto;
    internal bool AddressBaseOne
    {
        get => addressBaseOne;
        set
        {
            if (addressBaseOne == value) return;
            addressBaseOne = value;
            RefreshAddresses();
        }
    }

    /// <summary>Show "address = value" inside the value cell, like Modbus Slave's toggle.</summary>
    internal bool AddressInCell
    {
        get => addressInCell;
        set
        {
            if (addressInCell == value) return;
            addressInCell = value;
            RefreshValues();
        }
    }

    /// <summary>Display 5-digit PLC addresses with the 0x/1x/3x/4x area prefix.</summary>
    internal bool SixDigitAddresses
    {
        get => sixDigitAddresses;
        set
        {
            if (sixDigitAddresses == value) return;
            sixDigitAddresses = value;
            RefreshAddresses();
        }
    }

    internal bool HideNameColumn
    {
        get => hideNameColumn;
        set
        {
            if (hideNameColumn == value) return;
            hideNameColumn = value;
            if (grid.Columns["Name"] is { } column) column.Visible = !value;
            LayoutColumns();
        }
    }

    internal void SetFont(Font font)
    {
        grid.DefaultCellStyle.Font = font;
        grid.ColumnHeadersDefaultCellStyle.Font = font;
        grid.RowTemplate.Height = Math.Max(22, font.Height + 6);
    }

    internal void AttachMenu(ContextMenuStrip menu) => grid.ContextMenuStrip = menu;
    internal void RelayoutColumns() => LayoutColumns();

    /// <summary>Rows currently visible in the window, formatted for printing or export.</summary>
    internal List<string[]> VisibleRows()
    {
        var result = new List<string[]>(grid.Rows.Count);
        for (int i = 0; i < rows.Count && i < grid.Rows.Count; i++)
        {
            if (!grid.Rows[i].Visible) continue;
            DataGridViewRow row = grid.Rows[i];
            result.Add([
                row.Cells[0].Value?.ToString() ?? "",
                row.Cells[1].Value?.ToString() ?? "",
                row.Cells[ValueColumn].Value?.ToString() ?? "",
                row.Cells[3].Value?.ToString() ?? ""
            ]);
        }
        return result;
    }

    internal void SetFilter(string? text)
    {
        filterText = text?.Trim() ?? "";
        ApplyRange();
    }

    internal void GoToAddress(int address)
    {
        int index = rows.FindIndex(row => row.Address == address);
        if (index < 0) return;
        if (!grid.Rows[index].Visible) SetFilter("");
        grid.FirstDisplayedScrollingRowIndex = index;
        grid.CurrentCell = grid.Rows[index].Cells[ValueColumn];
        grid.Rows[index].Selected = true;
    }
    internal int VisibleRowCount => grid.Rows.Cast<DataGridViewRow>().Count(row => row.Visible);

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
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        grid.RowTemplate.Height = 22;
        grid.BackgroundColor = SystemColors.Window;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        grid.Resize += (_, _) => LayoutColumns();
        grid.CellBeginEdit += (_, e) =>
        {
            if (e.ColumnIndex == ValueColumn && addressInCell && e.RowIndex >= 0 && e.RowIndex < rows.Count &&
                !rows[e.RowIndex].IsBit)
            {
                string text = grid[e.ColumnIndex, e.RowIndex].Value?.ToString() ?? "";
                grid[e.ColumnIndex, e.RowIndex].Value = StripAddressPrefix(text);
            }
            editStartValue = grid[e.ColumnIndex, e.RowIndex].Value;
        };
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
                row.Cells[0].Value = DisplayAddress(address);
                row.Cells[0].ReadOnly = true;
                row.Cells[1].Value = isDefinitionStart
                    ? definition!.Name + (!bits && definition.Unit.Length > 0 ? $" [{definition.Unit}]" : "")
                    : continuation ? "→" : "";
                row.Cells[1].ReadOnly = true;
                row.Cells[ValueColumn].ReadOnly = continuation;
                row.Cells[3].Value = RowFormatLabel(info, definition);
                row.Cells[3].ReadOnly = true;
                row.Cells[1].ToolTipText = (isDefinitionStart ? definition!.Access : block.Access).ToString()
                    + (isDefinitionStart && definition!.Description.Length > 0 ? " · " + definition.Description : "");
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
        ApplyRange();
    }

    internal void SetRange(int start, int count)
    {
        rangeStart = start < 0 ? -1 : start;
        rangeCount = Math.Max(0, count);
        ApplyRange();
    }

    private void ApplyRange()
    {
        if (rows.Count == 0) return;
        for (int i = 0; i < rows.Count; i++)
        {
            int address = rows[i].Address;
            bool inRange = rangeStart < 0 || (address >= rangeStart && address < rangeStart + rangeCount);
            grid.Rows[i].Visible = inRange && MatchesFilter(i);
        }
        if (grid.Rows.Count > 0)
        {
            var first = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Visible);
            if (first is not null) grid.FirstDisplayedScrollingRowIndex = first.Index;
        }
    }

    private bool MatchesFilter(int index)
    {
        if (filterText.Length == 0) return true;
        DataGridViewRow row = grid.Rows[index];
        for (int column = 0; column <= 3 && column < row.Cells.Count; column++)
        {
            if (row.Cells[column].Value?.ToString()?.Contains(filterText, StringComparison.OrdinalIgnoreCase) == true)
                return true;
        }
        return false;
    }

    private string DisplayAddress(int address)
    {
        if (sixDigitAddresses)
        {
            char prefix = area switch
            {
                ModbusArea.Coils => '0',
                ModbusArea.DiscreteInputs => '1',
                ModbusArea.InputRegisters => '3',
                _ => '4'
            };
            return prefix + (address + 1).ToString("D5", CultureInfo.InvariantCulture);
        }
        return (addressBaseOne ? address + 1 : address).ToString(CultureInfo.InvariantCulture);
    }

    private string RowFormatLabel(RowInfo info, ValueDefinition? definition)
    {
        if (info.IsBit) return "Bit";
        if (info.Continuation) return "→";
        if (Format != GridFormat.Auto) return Format switch
        {
            GridFormat.Unsigned => "UInt16",
            GridFormat.Signed => "Int16",
            GridFormat.Hex => "Hex",
            GridFormat.Binary => "Binary",
            GridFormat.Float32 => "Float32",
            GridFormat.Float64 => "Float64",
            _ => "ASCII"
        };
        return definition?.Type.ToString() ?? "UInt16";
    }

    private void RefreshAddresses()
    {
        for (int i = 0; i < rows.Count && i < grid.Rows.Count; i++)
            grid.Rows[i].Cells[0].Value = DisplayAddress(rows[i].Address);
    }

    private void ConfigureColumns(bool bits)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Address", HeaderText = "Address", ReadOnly = true, FillWeight = 45,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name", HeaderText = "Alias / Name", ReadOnly = true, FillWeight = 130,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        if (bits)
        {
            grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Value", HeaderText = "Value", FillWeight = 50,
                SortMode = DataGridViewColumnSortMode.NotSortable, FalseValue = false, TrueValue = true
            });
        }
        else
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Value", HeaderText = "Value", FillWeight = 100,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Format", HeaderText = "Format", ReadOnly = true, FillWeight = 45,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns["Name"]!.Visible = !hideNameColumn;
        LayoutColumns();
    }

    /// <summary>
    /// Size the four columns explicitly. DataGridView fill mode kept the widths from
    /// the window's pre-DPI/large size and pushed the Format column off-screen.
    /// </summary>
    private void LayoutColumns()
    {
        if (grid.Columns.Count < 4) return;
        int available = grid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
        if (available <= 0) return;
        int address = Math.Max(80, (int)(available * 0.16));
        int format = Math.Max(80, (int)(available * 0.15));
        int name = hideNameColumn ? 0 : Math.Max(120, (int)(available * 0.44));
        int value = Math.Max(120, available - address - name - format);
        grid.Columns["Address"]!.Width = address;
        if (grid.Columns["Name"] is { } nameColumn)
        {
            nameColumn.Visible = !hideNameColumn;
            nameColumn.Width = name;
        }
        grid.Columns["Value"]!.Width = value;
        grid.Columns["Format"]!.Width = format;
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
                viewRow.Cells[3].Value = RowFormatLabel(row, row.Definition);
                bool editing = grid.IsCurrentCellInEditMode && grid.CurrentCell?.RowIndex == index;
                int offset = row.Address - row.BlockStart;
                if (row.IsBit)
                {
                    if (!editing) viewRow.Cells[ValueColumn].Value = data[offset] != 0;
                    viewRow.Cells[ValueColumn].ToolTipText = data[offset] != 0 ? "1 (ON)" : "0 (OFF)";
                    continue;
                }
                ushort word = data[offset];
                viewRow.Cells[ValueColumn].ToolTipText = $"raw {word:X4} · signed {ValueCodec.FormatSigned(word)}";
                if (row.Continuation)
                {
                    if (!editing) viewRow.Cells[ValueColumn].Value = "→";
                    continue;
                }
                if (!editing)
                {
                    string display;
                    try { display = FormatCell(row, data, offset); }
                    catch (Exception ex) when (ex is ArgumentException or OverflowException) { display = "?"; }
                    if (addressInCell) display = $"{DisplayAddress(row.Address)} = {display}";
                    viewRow.Cells[ValueColumn].Value = display;
                }
            }
            if (filterText.Length > 0) ApplyRange();
        }
        finally
        {
            refreshing = false;
        }
    }

    private string FormatCell(RowInfo row, ushort[] data, int offset)
    {
        if (row.IsBit) return data[offset] != 0 ? "1" : "0";
        if (Format == GridFormat.Auto)
        {
            if (row.Definition is not null)
                return FormatEngineering(row.Definition, data.AsSpan(offset, row.Definition.Width));
            return ValueCodec.FormatUnsigned(data[offset]);
        }
        int width = Format switch { GridFormat.Float64 => 4, GridFormat.Float32 => 2, _ => 1 };
        if (offset + width > data.Length) return "—";
        ushort word = data[offset];
        return Format switch
        {
            GridFormat.Signed => ValueCodec.FormatSigned(word),
            GridFormat.Hex => ValueCodec.FormatHex(word),
            GridFormat.Binary => ValueCodec.FormatBinary(word),
            GridFormat.Ascii => ValueCodec.FormatAscii(word),
            GridFormat.Float32 => ValueCodec.Decode(new ValueDefinition(row.Definition?.Area ?? area, row.Address,
                DataType.Float32, "raw", WordOrder.ABCD), data.AsSpan(offset, 2)).ToString(CultureInfo.InvariantCulture),
            GridFormat.Float64 => ValueCodec.Decode(new ValueDefinition(row.Definition?.Area ?? area, row.Address,
                DataType.Float64, "raw", WordOrder.ABCD), data.AsSpan(offset, 4)).ToString(CultureInfo.InvariantCulture),
            _ => ValueCodec.FormatUnsigned(word)
        };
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
        if (!TryEncodeFormatted(info, value?.ToString(), out ushort[] words, out string? error))
        {
            Status?.Invoke(error ?? "The value is not valid for the selected format.");
            RefreshValues();
            return;
        }
        try
        {
            if (!device!.TryWrite(area, info.Address, words, local: true))
                Status?.Invoke("The value is outside the configured block.");
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidCastException)
        {
            Status?.Invoke(ex.Message);
        }
        RefreshValues();
    }

    private bool TryEncodeFormatted(RowInfo info, string? text, out ushort[] words, out string? error)
    {
        words = [];
        error = null;
        string value = StripAddressPrefix(text?.Trim() ?? "");
        if (info.Definition is not null && Format == GridFormat.Auto)
        {
            if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal engineering))
            {
                error = $"'{text}' is not a valid number for {info.Definition.Name}.";
                return false;
            }
            try
            {
                words = ValueCodec.Encode(info.Definition, engineering);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidCastException)
            {
                error = ex.Message;
                return false;
            }
        }
        if (Format == GridFormat.Float32)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
            {
                error = $"'{text}' is not a valid 32-bit float.";
                return false;
            }
            uint bits = BitConverter.SingleToUInt32Bits(number);
            words = [(ushort)(bits >> 16), (ushort)bits];
            return true;
        }
        if (Format == GridFormat.Float64)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                error = $"'{text}' is not a valid 64-bit float.";
                return false;
            }
            ulong bits = BitConverter.DoubleToUInt64Bits(number);
            words = [(ushort)(bits >> 48), (ushort)(bits >> 32), (ushort)(bits >> 16), (ushort)bits];
            return true;
        }
        if (Format == GridFormat.Ascii)
        {
            if (value.Length is < 1 or > 2)
            {
                error = "ASCII format accepts one or two characters.";
                return false;
            }
            char first = value[0];
            char second = value.Length > 1 ? value[1] : '\0';
            words = [(ushort)((first << 8) | second)];
            return true;
        }
        if (Format == GridFormat.Binary)
        {
            if (value.Length > 16 || value.Any(bit => bit is not ('0' or '1')) ||
                !ushort.TryParse(value, NumberStyles.BinaryNumber, CultureInfo.InvariantCulture, out ushort binary))
            {
                error = $"'{text}' is not a valid 16-bit binary value.";
                return false;
            }
            words = [binary];
            return true;
        }
        if (Format == GridFormat.Hex)
        {
            string hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hexWord))
            {
                error = $"'{text}' is not a valid 16-bit hexadecimal value.";
                return false;
            }
            words = [hexWord];
            return true;
        }
        if (Format == GridFormat.Signed)
        {
            if (!short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out short signed))
            {
                error = $"'{text}' is not a valid signed 16-bit value.";
                return false;
            }
            words = [unchecked((ushort)signed)];
            return true;
        }
        if (!TryParseRegister(value, out ushort register))
        {
            error = $"'{text}' is not a valid register value (use decimal or 0xHEX).";
            return false;
        }
        words = [register];
        return true;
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
        if (!e.Control) return;
        if (e.KeyCode == Keys.V) { PasteFromClipboard(); e.Handled = true; }
        else if (e.KeyCode == Keys.C) { CopySelection(); e.Handled = true; }
        else if (e.KeyCode == Keys.A) { SelectAll(); e.Handled = true; }
    }

    internal void SelectAll()
    {
        grid.SelectAll();
        Status?.Invoke($"{VisibleRowCount:N0} visible row(s).");
    }

    internal void CopySelection()
    {
        var selected = grid.SelectedCells.Cast<DataGridViewCell>()
            .Where(cell => cell.RowIndex >= 0 && cell.RowIndex < rows.Count && cell.OwningRow.Visible)
            .OrderBy(cell => cell.RowIndex).ThenBy(cell => cell.ColumnIndex).ToArray();
        if (selected.Length == 0)
        {
            Status?.Invoke("Select one or more cells to copy.");
            return;
        }
        var text = new System.Text.StringBuilder();
        int currentRow = -1;
        foreach (var cell in selected)
        {
            if (cell.RowIndex != currentRow)
            {
                if (currentRow >= 0) text.AppendLine();
                currentRow = cell.RowIndex;
            }
            else text.Append('\t');
            text.Append(cell.Value?.ToString() ?? "");
        }
        try
        {
            Clipboard.SetText(text.ToString());
            Status?.Invoke($"Copied {selected.Length:N0} cell(s).");
        }
        catch (ExternalException) { Status?.Invoke("The clipboard is busy; try again."); }
    }

    internal void PasteFromClipboard()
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
            string cell = StripAddressPrefix(lines[i].Split('\t')[0].Trim());
            if (cell.Length == 0) continue;
            var info = rows[startRow + i];
            if (info.Continuation) continue;
            if (bits)
            {
                bool bit = cell is "1" or "true" or "True" or "TRUE";
                if (device.TryWrite(area, info.Address, [bit ? (ushort)1 : (ushort)0], local: true)) pasted++;
            }
            else if (TryEncodeFormatted(info, cell, out ushort[] words, out _) &&
                     device.TryWrite(area, info.Address, words, local: true))
            {
                pasted++;
            }
        }
        Status?.Invoke($"Pasted {pasted} value(s) starting at row {startRow + 1}.");
        RefreshValues();
    }

    private string StripAddressPrefix(string text)
    {
        if (!addressInCell) return text;
        int separator = text.IndexOf(" = ", StringComparison.Ordinal);
        return separator >= 0 ? text[(separator + 3)..] : text;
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
