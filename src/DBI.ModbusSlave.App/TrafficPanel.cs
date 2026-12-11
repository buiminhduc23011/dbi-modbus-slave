using System.Globalization;
using System.Text;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

/// <summary>Ring-buffered live traffic table with filtering, pause, copy and CSV export.</summary>
internal sealed class TrafficPanel : UserControl
{
    private const int Capacity = 5000;
    private const int SourceCapacity = 20000;

    private readonly DataGridView grid = new();
    private readonly TextBox filter = new() { Width = 230, PlaceholderText = "Filter text, unit, FC, address…" };
    private readonly ComboBox resultFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly Button pause = new() { Text = "Pause", AutoSize = true };
    private readonly Button clear = new() { Text = "Clear", AutoSize = true };
    private readonly Button copy = new() { Text = "Copy", AutoSize = true };
    private readonly Button save = new() { Text = "Save CSV…", AutoSize = true };

    private readonly List<TrafficRecord> source = new(SourceCapacity);
    private readonly List<TrafficRecord> visible = new(Capacity);
    private bool paused;

    public event Action<string>? Status;

    public TrafficPanel()
    {
        grid.Dock = DockStyle.Fill;
        grid.VirtualMode = true;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        grid.BackgroundColor = SystemColors.Window;
        grid.RowTemplate.Height = 20;
        grid.Font = new Font("Consolas", 9f);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = "Time", Width = 90 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dir", HeaderText = "Dir", Width = 40 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Endpoint", HeaderText = "Endpoint", Width = 145 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "Unit", Width = 45 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Function", HeaderText = "FC", Width = 55 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Decode", HeaderText = "Decode", Width = 170 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Address", HeaderText = "Address", Width = 65 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Quantity", HeaderText = "Qty", Width = 50 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Result", HeaderText = "Result", Width = 110 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Latency", HeaderText = "Latency", Width = 70 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Hex", HeaderText = "Hex", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 220 });
        grid.CellValueNeeded += OnCellValueNeeded;
        grid.CellFormatting += OnCellFormatting;

        resultFilter.Items.AddRange(["All", "Errors", "Requests (Rx)", "Responses (Tx)"]);
        resultFilter.SelectedIndex = 0;
        resultFilter.SelectedIndexChanged += (_, _) => Rebuild();
        filter.TextChanged += (_, _) => Rebuild();
        pause.Click += (_, _) => TogglePause();
        clear.Click += (_, _) => Clear();
        copy.Click += (_, _) => CopyToClipboard();
        save.Click += (_, _) => SaveCsv();

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 5, 6, 4),
            WrapContents = false, FlowDirection = FlowDirection.LeftToRight
        };
        toolbar.Controls.AddRange([pause, clear, copy, save, new Label { Text = "Filter:", AutoSize = true, Padding = new Padding(10, 6, 0, 0) }, filter, resultFilter]);

        Controls.Add(grid);
        Controls.Add(toolbar);
    }

    public void Append(IEnumerable<TrafficRecord> records)
    {
        bool wasAtBottom = IsAtBottom();
        int added = 0;
        foreach (var record in records)
        {
            source.Add(record);
            if (source.Count > SourceCapacity) source.RemoveRange(0, source.Count - SourceCapacity);
            if (paused || !Matches(record)) continue;
            visible.Add(record);
            added++;
        }
        if (visible.Count > Capacity) visible.RemoveRange(0, visible.Count - Capacity);
        if (added == 0) return;
        grid.RowCount = visible.Count;
        if (wasAtBottom && visible.Count > 0)
            grid.FirstDisplayedScrollingRowIndex = visible.Count - 1;
    }

    private bool IsAtBottom()
    {
        if (grid.RowCount == 0 || grid.FirstDisplayedScrollingRowIndex < 0) return true;
        return grid.FirstDisplayedScrollingRowIndex + grid.DisplayedRowCount(false) >= grid.RowCount - 1;
    }

    public void ClearTraffic()
    {
        source.Clear();
        visible.Clear();
        grid.RowCount = 0;
        Status?.Invoke("Traffic cleared.");
    }

    private void TogglePause()
    {
        paused = !paused;
        pause.Text = paused ? "Resume" : "Pause";
        if (!paused) Rebuild();
        Status?.Invoke(paused ? "Traffic display paused; capture continues." : "Traffic display resumed.");
    }

    private void Clear()
    {
        ClearTraffic();
    }

    private void Rebuild()
    {
        visible.Clear();
        foreach (var record in source)
            if (Matches(record)) visible.Add(record);
        if (visible.Count > Capacity) visible.RemoveRange(0, visible.Count - Capacity);
        grid.RowCount = visible.Count;
        if (visible.Count > 0) grid.FirstDisplayedScrollingRowIndex = visible.Count - 1;
    }

    private bool Matches(TrafficRecord record)
    {
        switch (resultFilter.SelectedIndex)
        {
            case 1 when !IsError(record.Result): return false;
            case 2 when record.IsTransmit: return false;
            case 3 when !record.IsTransmit: return false;
        }
        string text = filter.Text.Trim();
        if (text.Length == 0) return true;
        return record.Hex.Contains(text, StringComparison.OrdinalIgnoreCase)
            || record.Endpoint.Contains(text, StringComparison.OrdinalIgnoreCase)
            || record.Result.Contains(text, StringComparison.OrdinalIgnoreCase)
            || record.FunctionText.Contains(text, StringComparison.OrdinalIgnoreCase)
            || record.Unit.ToString(CultureInfo.InvariantCulture) == text
            || record.StartAddress.ToString(CultureInfo.InvariantCulture) == text;
    }

    private static bool IsError(string result) =>
        result.StartsWith("Exception", StringComparison.OrdinalIgnoreCase)
        || result.Contains("No response", StringComparison.OrdinalIgnoreCase)
        || result.Contains("Invalid", StringComparison.OrdinalIgnoreCase)
        || result.Contains("Broadcast", StringComparison.OrdinalIgnoreCase);

    private void OnCellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= visible.Count) return;
        var record = visible[e.RowIndex];
        e.Value = grid.Columns[e.ColumnIndex].Name switch
        {
            "Time" => record.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
            "Dir" => record.Direction,
            "Endpoint" => record.Endpoint,
            "Unit" => record.Unit.ToString(CultureInfo.InvariantCulture),
            "Function" => $"0x{record.Function:X2}",
            "Decode" => ModbusFunctions.Name(record.Function),
            "Address" => record.StartAddress < 0 ? "" : record.StartAddress.ToString(CultureInfo.InvariantCulture),
            "Quantity" => record.Quantity < 0 ? "" : record.Quantity.ToString(CultureInfo.InvariantCulture),
            "Result" => record.Result,
            "Latency" => record.IsTransmit ? record.LatencyMs.ToString("0.###", CultureInfo.InvariantCulture) + " ms" : "",
            "Hex" => record.Hex,
            _ => ""
        };
    }

    private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= visible.Count) return;
        var record = visible[e.RowIndex];
        if (e.CellStyle is not null && IsError(record.Result)) e.CellStyle.ForeColor = Color.Firebrick;
    }

    private void CopyToClipboard()
    {
        var records = grid.SelectedRows.Count > 0
            ? grid.SelectedRows.Cast<DataGridViewRow>().Where(row => row.Index < visible.Count).OrderBy(row => row.Index).Select(row => visible[row.Index]).ToArray()
            : visible.ToArray();
        if (records.Length == 0)
        {
            Status?.Invoke("There is no traffic to copy.");
            return;
        }
        var text = new StringBuilder();
        text.AppendLine("Time\tDir\tEndpoint\tUnit\tFC\tDecode\tAddress\tQty\tResult\tLatency\tHex");
        foreach (var record in records)
            text.AppendLine(string.Join('\t', record.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                record.Direction, record.Endpoint, record.Unit, $"0x{record.Function:X2}",
                ModbusFunctions.Name(record.Function), record.StartAddress, record.Quantity, record.Result,
                record.LatencyMs.ToString("0.###", CultureInfo.InvariantCulture), record.Hex));
        try
        {
            Clipboard.SetText(text.ToString());
            Status?.Invoke($"Copied {records.Length:N0} traffic row(s) to the clipboard.");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException)
        {
            Status?.Invoke("The clipboard is busy; try again.");
        }
    }

    private void SaveCsv()
    {
        if (visible.Count == 0)
        {
            Status?.Invoke("There is no traffic to save.");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = $"traffic-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            var text = new StringBuilder("Time,Dir,Endpoint,Unit,FC,Decode,Address,Qty,Result,LatencyMs,Hex\r\n");
            foreach (var record in visible)
            {
                string[] values =
                [
                    record.Timestamp.ToLocalTime().ToString("O", CultureInfo.InvariantCulture), record.Direction,
                    record.Endpoint, record.Unit.ToString(CultureInfo.InvariantCulture), $"0x{record.Function:X2}",
                    ModbusFunctions.Name(record.Function), record.StartAddress.ToString(CultureInfo.InvariantCulture),
                    record.Quantity.ToString(CultureInfo.InvariantCulture), record.Result,
                    record.LatencyMs.ToString("0.###", CultureInfo.InvariantCulture), record.Hex
                ];
                text.AppendLine(string.Join(',', values.Select(Csv)));
            }
            File.WriteAllText(dialog.FileName, text.ToString(), new UTF8Encoding(false));
            Status?.Invoke($"Saved {visible.Count:N0} traffic row(s) to {dialog.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(FindForm(), "Cannot save traffic: " + ex.Message, "Traffic Export", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string Csv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? '"' + value.Replace("\"", "\"\"") + '"' : value;
}
