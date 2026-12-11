namespace DBI.ModbusSlave.App;

internal sealed class DialogLayout : Form
{
    internal TableLayoutPanel Fields { get; } = new()
    {
        ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10)
    };
    internal FlowLayoutPanel Buttons { get; } = new()
    {
        Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6)
    };

    internal DialogLayout(string title)
    {
        Text = title;
        Icon = MainForm.ProductIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        AutoScaleMode = AutoScaleMode.Dpi;
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        viewport.Controls.Add(Fields);
        Controls.Add(viewport);
        Controls.Add(Buttons);
        ClientSize = new Size(560,340);
    }

    internal void Row(string label, Control field)
    {
        int row = Fields.RowCount++;
        Fields.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        Fields.Controls.Add(field, 1, row);
    }

    internal Button Button(string label, Action action)
    {
        var button = new Button { Text = label, AutoSize = true };
        button.Click += (_, _) => action();
        Buttons.Controls.Add(button);
        return button;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(Owner ?? this).WorkingArea;
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
    }
}
