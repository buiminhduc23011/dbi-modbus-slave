using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal sealed partial class MainForm : Form
{
    internal static Icon ProductIcon { get; } = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
    private readonly MenuStrip menu = new();
    private readonly StatusStrip status = new();
    private readonly ToolStripMenuItem file = new("&File");

    internal MainForm()
    {
        Text = AppInfo.ProductName + " " + AppInfo.VersionLabel;
        Icon = ProductIcon;
        ClientSize = new Size(960,620);
        var help = new ToolStripMenuItem("&Help");
        file.DropDownItems.Add("E&xit", null, (_, _) => Close());
        help.DropDownItems.Add("DBI Website", null, (_, _) => AppInfo.OpenWebsite());
        help.DropDownItems.Add("About " + AppInfo.ProductName, null, (_, _) => AboutDialog.Show(this));
        menu.Items.AddRange([file, help]);
        MainMenuStrip = menu;
        var footer = new ToolStripStatusLabel(AppInfo.VersionLabel + "  •  " + AppInfo.WebsiteDisplay) { IsLink = true };
        footer.Click += (_, _) => AppInfo.OpenWebsite();
        status.Items.Add(footer);
        Controls.Add(menu);
        Controls.Add(status);
    }
}
