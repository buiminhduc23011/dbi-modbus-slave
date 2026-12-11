using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal static class AboutDialog
{
    internal static void Show(Form owner)
    {
        using var dialog = new DialogLayout("About " + AppInfo.ProductName);
        dialog.Row("", new PictureBox { Image = MainForm.ProductIcon.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize });
        var rows = new (string Label,string Value)[]
        {
            ("Product", AppInfo.ProductName), ("Version", AppInfo.VersionLabel), ("Company", AppInfo.Company),
            ("Runtime", AppInfo.RuntimeDescription), ("OS", AppInfo.OperatingSystemDescription),
            ("Protocol engine", typeof(SlaveDevice).Assembly.GetName().Name!), ("Website", AppInfo.WebsiteUrl),
            ("Copyright", AppInfo.Copyright)
        };
        foreach (var row in rows) dialog.Row(row.Label,new Label { Text = row.Value, AutoSize = true });
        dialog.AcceptButton = dialog.Button("OK", dialog.Close);
        dialog.Button("DBI Website", AppInfo.OpenWebsite);
        dialog.Button("Copy info", () => Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => r.Label + ": " + r.Value))));
        dialog.ShowDialog(owner);
    }
}
