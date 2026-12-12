namespace DBI.ModbusSlave.App;

/// <summary>
/// Separate MDI window for communication traffic, statistics and the application log,
/// matching Modbus Poll's "Communication Traffic" window instead of docking a panel
/// under the data area.
/// </summary>
internal sealed class TrafficWindow : Form
{
    private readonly MainForm owner;
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };

    internal TrafficWindow(MainForm owner, TrafficPanel traffic, StatisticsPanel statistics, LogPanel log)
    {
        this.owner = owner;
        Text = "Communication Traffic";
        Icon = MainForm.ProductIcon;
        MdiParent = owner;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(900, 430);
        MinimumSize = new Size(560, 260);
        AutoScaleMode = AutoScaleMode.Dpi;

        traffic.Dock = DockStyle.Fill;
        statistics.Dock = DockStyle.Fill;
        log.Dock = DockStyle.Fill;
        tabs.TabPages.Add(Page("Traffic", traffic));
        tabs.TabPages.Add(Page("Statistics", statistics));
        tabs.TabPages.Add(Page("Log", log));
        Controls.Add(tabs);

        FormClosing += (_, e) =>
        {
            if (owner.IsClosing) return;
            e.Cancel = true;
            Hide();
        };
    }

    internal void SelectTab(int index)
    {
        if (index >= 0 && index < tabs.TabPages.Count) tabs.SelectedIndex = index;
    }

    private static TabPage Page(string title, Control control)
    {
        var page = new TabPage(title);
        page.Controls.Add(control);
        return page;
    }
}
