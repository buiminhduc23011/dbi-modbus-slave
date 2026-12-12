namespace DBI.ModbusSlave.App;

/// <summary>Small in-app event log for lifecycle and configuration messages.</summary>
internal sealed class LogPanel : UserControl
{
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9f) };

    public LogPanel()
    {
        list.HorizontalScrollbar = true;
        Controls.Add(list);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 5, 6, 4) };
        var clear = new Button { Text = "Clear", AutoSize = true };
        clear.Click += (_, _) => list.Items.Clear();
        toolbar.Controls.Add(clear);
        Controls.Add(toolbar);
    }

    public void Append(string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff}  {message}";
        list.Items.Add(line);
        if (list.Items.Count > 5000) list.Items.RemoveAt(0);
        list.TopIndex = list.Items.Count - 1;
    }
}
