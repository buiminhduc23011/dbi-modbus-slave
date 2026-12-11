using System.Globalization;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal sealed class StatisticsPanel : UserControl
{
    private readonly Label summary = new()
    {
        Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 8, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold)
    };
    private readonly DataGridView grid = new();
    private string signature = "";

    public StatisticsPanel()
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
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Function", HeaderText = "FC", FillWeight = 30 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Function name", FillWeight = 130 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Requests", HeaderText = "Requests", FillWeight = 45 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Exceptions", HeaderText = "Exceptions", FillWeight = 45 });
        Controls.Add(grid);
        Controls.Add(summary);
        summary.Text = "No requests yet.";
    }

    public void Update(ServerStatistics stats, IReadOnlyList<FunctionStatistic> functions)
    {
        summary.Text = string.Create(CultureInfo.InvariantCulture,
            $"Requests {stats.Requests:N0}   ·   Responses {stats.Responses:N0}   ·   Exceptions {stats.Exceptions:N0}   ·   Drops {stats.Drops:N0}   ·   Avg {stats.AverageLatencyMs:0.###} ms   ·   Clients {stats.Clients}   ·   {stats.RequestsPerSecond:0} req/s");
        string next = string.Join('|', functions.Select(item => $"{item.Function}:{item.Requests}:{item.Exceptions}"));
        if (next == signature) return;
        signature = next;
        grid.Rows.Clear();
        foreach (var item in functions.OrderBy(item => item.Function))
        {
            int index = grid.Rows.Add($"0x{item.Function:X2}", item.Name,
                item.Requests.ToString("N0", CultureInfo.InvariantCulture),
                item.Exceptions.ToString("N0", CultureInfo.InvariantCulture));
            if (item.Exceptions > 0) grid.Rows[index].DefaultCellStyle.ForeColor = Color.Firebrick;
        }
    }
}
