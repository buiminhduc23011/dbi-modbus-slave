using System.Drawing.Printing;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

/// <summary>
/// MDI data window in the Modbus Slave style: one slave unit, one data area and a
/// visible address range, with the Tx/Err/ID/function status line at the top.
/// </summary>
internal sealed class DataWindow : Form
{
    private readonly MainForm owner;
    private readonly Label header = new()
    {
        AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(2, 5, 12, 0),
        Font = new Font("Segoe UI", 9f, FontStyle.Regular)
    };
    private readonly TextBox find = new() { Width = 210, PlaceholderText = "Find address, name or value" };
    private readonly NumericUpDown goTo = new() { Minimum = 0, Maximum = 65535, Width = 78 };
    private readonly Button goButton = new() { Text = "Go", AutoSize = true };
    private readonly Button definitionButton = new() { Text = "Definition (F8)…", AutoSize = true };
    private readonly Label rangeHint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(6, 5, 0, 0) };
    private readonly RegisterGrid grid = new();
    private readonly System.Windows.Forms.Timer settleTimer = new() { Interval = 350 };
    private SlaveDevice? device;
    private ModbusArea area;
    private int startAddress;
    private int quantity;
    private GridFormat displayFormat;

    internal DataWindow(MainForm owner, SlaveDevice device, ModbusArea area, int address, int count, GridFormat displayFormat)
    {
        this.owner = owner;
        this.device = device;
        this.area = area;
        startAddress = address;
        quantity = count;
        this.displayFormat = displayFormat;
        MdiParent = owner;
        Icon = MainForm.ProductIcon;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(760, 430);
        MinimumSize = new Size(520, 260);
        AutoScaleMode = AutoScaleMode.Dpi;
        BuildBody();
        BuildFilters();
        BuildHeader();
        BuildContextMenu();
        BindGrid();
        ClientSizeChanged += (_, _) => ScheduleColumnLayout();
        Shown += (_, _) => ScheduleColumnLayout();
        settleTimer.Tick += (_, _) =>
        {
            settleTimer.Stop();
            if (!IsDisposed) owner.SettleWindow(this);
        };
        settleTimer.Start();
        FormClosed += (_, _) =>
        {
            settleTimer.Dispose();
            owner.OnDataWindowClosed(this);
        };
        Activated += (_, _) => owner.OnDataWindowActivated(this);
    }

    internal SlaveDevice? Device => device;
    internal ModbusArea Area => area;
    internal int StartAddress => startAddress;
    internal int Quantity => quantity;
    internal GridFormat DisplayFormat => displayFormat;

    private void BuildHeader()
    {
        var statusPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 3, 6, 1),
            FlowDirection = FlowDirection.LeftToRight
        };
        definitionButton.Click += (_, _) => EditDefinition();
        statusPanel.Controls.AddRange([header, definitionButton, rangeHint]);
        Controls.Add(statusPanel);
    }

    private void BuildFilters()
    {
        var filterPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 3, 6, 3),
            FlowDirection = FlowDirection.LeftToRight
        };
        find.TextChanged += (_, _) => grid.SetFilter(find.Text);
        goButton.Click += (_, _) => grid.GoToAddress((int)goTo.Value);
        goTo.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            grid.GoToAddress((int)goTo.Value);
        };
        filterPanel.Controls.AddRange([
            new Label { Text = "Find:", AutoSize = true, Padding = new Padding(0, 5, 2, 0) }, find,
            new Label { Text = "Go to:", AutoSize = true, Padding = new Padding(10, 5, 2, 0) }, goTo, goButton
        ]);
        Controls.Add(filterPanel);
    }

    private void BuildBody()
    {
        grid.Dock = DockStyle.Fill;
        grid.Status += message => rangeHint.Text = message;
        grid.SetFilter("");
        Controls.Add(grid);
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Slave Definition (F8)…", null, (_, _) => EditDefinition());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Copy", null, (_, _) => grid.CopySelection());
        menu.Items.Add("Paste", null, (_, _) => grid.PasteFromClipboard());
        menu.Items.Add("Select All", null, (_, _) => grid.SelectAll());
        menu.Items.Add(new ToolStripSeparator());
        var formatMenu = new ToolStripMenuItem("Display Format");
        foreach (var (value, label) in NewWindowDialog.Formats)
        {
            var captured = value;
            formatMenu.DropDownItems.Add(label, null, (_, _) => SetFormat(captured));
        }
        menu.Items.Add(formatMenu);
        grid.AttachMenu(menu);
    }

    private void BindGrid()
    {
        if (device is null)
        {
            grid.Bind(null, area);
            UpdateTitle();
            UpdateHeader(new UnitStatistics(0, 0));
            return;
        }
        ClampRange();
        grid.Format = displayFormat;
        ApplyDisplayOptions();
        grid.Bind(device, area);
        grid.SetRange(startAddress, quantity);
        rangeHint.Text = $"{grid.VisibleRowCount:N0} row(s)";
        UpdateTitle();
        RefreshStatistics();
    }

    private void ClampRange()
    {
        if (device is null) return;
        var blocks = device.Areas.Where(block => block.Area == area).OrderBy(block => block.Start).ToArray();
        if (blocks.Length == 0) return;
        int first = blocks[0].Start;
        int last = blocks.Max(block => block.Start + block.Length) - 1;
        startAddress = Math.Clamp(startAddress, first, last);
        quantity = Math.Clamp(quantity, 1, last - startAddress + 1);
    }

    /// <summary>Reload the window after the definition dialog changes unit/function/range/format.</summary>
    internal void ApplyDefinition(WindowRequest request)
    {
        device = request.Device;
        area = request.Area;
        startAddress = request.Start;
        quantity = request.Quantity;
        displayFormat = request.Format;
        find.Text = "";
        grid.SetFilter("");
        BindGrid();
        owner.OnWindowDefinitionChanged(this);
    }

    internal void EditDefinition()
    {
        if (device is null) return;
        var current = new WindowRequest(device, area, startAddress, quantity, displayFormat);
        var request = NewWindowDialog.Show(owner, owner.Devices, device, area, displayFormat, current,
            "Slave Definition", "OK");
        if (request is not null) ApplyDefinition(request);
    }

    private void UpdateTitle()
    {
        string unitText = device is null ? "No unit" : $"Unit {device.UnitId}: {device.Name}";
        Text = $"{unitText} [ID={device?.UnitId ?? 0}, {FunctionCode(area)} {AreaName(area)}] " +
               $"{startAddress}..{startAddress + quantity - 1}";
    }

    private void UpdateHeader(UnitStatistics stats)
    {
        string format = NewWindowDialog.Formats.FirstOrDefault(item => item.Format == displayFormat).Label ?? "Auto";
        header.Text =
            $"Tx = {stats.Requests:N0}   Err = {stats.Exceptions:N0}   " +
            $"ID = {device?.UnitId ?? 0}   F = {FunctionCode(area)}   " +
            $"Addr = {startAddress}   Qty = {quantity}   Format = {format}";
    }

    internal void RefreshStatistics()
    {
        if (device is null)
        {
            UpdateHeader(new UnitStatistics(0, 0));
            return;
        }
        UnitStatistics stats = owner.UnitStatistics(device.UnitId);
        UpdateHeader(stats);
    }

    internal void RefreshValues() => grid.RefreshValues();
    internal void CommitEdit() => grid.CommitEdit();

    /// <summary>Recalculate column widths after the MDI layout has finished resizing this window.</summary>
    internal void ScheduleColumnLayout()
    {
        if (!IsHandleCreated)
        {
            grid.RelayoutColumns();
            return;
        }
        BeginInvoke(new Action(() => grid.RelayoutColumns()));
    }

    /// <summary>Re-apply the global font, address base, 6-digit, address-in-cell and name toggles.</summary>
    internal void ApplyDisplayOptions()
    {
        grid.AddressBaseOne = owner.AddressBaseOne;
        grid.SixDigitAddresses = owner.SixDigitAddresses;
        grid.AddressInCell = owner.AddressInCellMode;
        grid.HideNameColumn = owner.HideNameColumns;
        grid.SetFont(owner.DataFont);
    }

    internal void SetFormat(GridFormat value)
    {
        displayFormat = value;
        grid.Format = value;
        grid.RefreshValues();
        RefreshStatistics();
        owner.OnWindowDefinitionChanged(this);
    }

    internal void FocusFind() => find.Focus();

    internal void CopySelection() => grid.CopySelection();
    internal void PasteFromClipboard() => grid.PasteFromClipboard();
    internal void SelectAll() => grid.SelectAll();

    internal void Print(bool preview)
    {
        using var document = new PrintDocument { DocumentName = Text };
        var rows = grid.VisibleRows();
        int next = 0;
        document.PrintPage += (_, e) =>
        {
            using var titleFont = new Font("Segoe UI", 11, FontStyle.Bold);
            using var bodyFont = new Font("Consolas", 9.5f);
            float y = e.MarginBounds.Top;
            e.Graphics!.DrawString($"{Text}   {header.Text}", titleFont, Brushes.Black,
                e.MarginBounds.Left, y);
            y += 28;
            while (next < rows.Count)
            {
                string[] row = rows[next];
                e.Graphics.DrawString($"{row[0],-12} {row[1],-26} {row[2],-22} {row[3]}", bodyFont,
                    Brushes.Black, e.MarginBounds.Left, y);
                y += 18;
                next++;
                if (y + 20 > e.MarginBounds.Bottom)
                {
                    e.HasMorePages = true;
                    return;
                }
            }
            e.HasMorePages = false;
        };

        if (preview)
        {
            using var previewDialog = new PrintPreviewDialog { Document = document, Width = 800, Height = 600 };
            previewDialog.ShowDialog(this);
        }
        else
        {
            using var printDialog = new PrintDialog { Document = document };
            if (printDialog.ShowDialog(this) == DialogResult.OK) document.Print();
        }
    }

    internal WorkspaceWindow ToWorkspaceWindow() => new()
    {
        UnitId = device?.UnitId ?? 0,
        Area = area,
        Start = startAddress,
        Quantity = quantity,
        Format = displayFormat.ToString()
    };

    private static string FunctionCode(ModbusArea value) => value switch
    {
        ModbusArea.Coils => "01",
        ModbusArea.DiscreteInputs => "02",
        ModbusArea.HoldingRegisters => "03",
        _ => "04"
    };

    private static string AreaName(ModbusArea value) => value switch
    {
        ModbusArea.Coils => "Coils",
        ModbusArea.DiscreteInputs => "Discrete",
        ModbusArea.HoldingRegisters => "Holding",
        _ => "Input"
    };
}
