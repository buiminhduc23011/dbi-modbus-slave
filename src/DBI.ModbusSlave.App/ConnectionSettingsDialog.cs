using System.Globalization;
using System.Net;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal static class ConnectionSettingsDialog
{
    public static TransportProfile? Edit(IWin32Window owner, TransportProfile current)
    {
        using var dialog = new DialogLayout("Connection Settings");
        var transport = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        foreach (var kind in Enum.GetValues<TransportKind>())
            transport.Items.Add(new KindItem(kind));
        int transportIndex = 0;
        for (int i = 0; i < transport.Items.Count; i++)
            if (((KindItem)transport.Items[i]!).Kind == current.Kind()) { transportIndex = i; break; }
        transport.SelectedIndex = transportIndex;

        var bind = new TextBox { Text = current.BindAddress, Width = 220 };
        var port = new NumericUpDown { Minimum = 0, Maximum = 65535, Value = Math.Clamp(current.Port, 0, 65535), Width = 110 };
        var maxClients = new NumericUpDown { Minimum = 1, Maximum = 256, Value = Math.Clamp(current.MaxClients, 1, 256), Width = 110 };
        var policy = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        policy.Items.AddRange(["Strict (unit must exist)", "Ignore unit ID (route to device 1)", "Map (not configured)"]);
        policy.SelectedIndex = (current.UnitIdPolicy ?? "strict").ToLowerInvariant() switch
        {
            "ignoreunitid" or "ignore" => 1,
            "map" => 2,
            _ => 0
        };
        var keepAlive = new CheckBox { Text = "Enable TCP keepalive", AutoSize = true, Checked = current.KeepAlive };
        var idle = new NumericUpDown { Minimum = 0, Maximum = 86_400_000, Value = Math.Clamp(current.IdleTimeoutMs, 0, 86_400_000), Width = 130 };
        var unitMap = new TextBox
        {
            Width = 220, Text = FormatMap(current.UnitMap),
            PlaceholderText = "42=1, 43=2"
        };
        var note = new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText,
            Text = "Port 0 asks the OS for a free port. Unit map is only used by the map policy. Serial RTU/ASCII adapters are not implemented in this build."
        };

        dialog.Row("Transport", transport);
        dialog.Row("Bind address", bind);
        dialog.Row("Port", port);
        dialog.Row("Max clients", maxClients);
        dialog.Row("Unit ID policy", policy);
        dialog.Row("Unit map", unitMap);
        dialog.Row("", keepAlive);
        dialog.Row("Idle timeout (ms)", idle);
        dialog.Row("", note);

        TransportProfile? result = null;
        dialog.AcceptButton = dialog.Button("OK", () =>
        {
            var kind = ((KindItem)transport.SelectedItem!).Kind;
            if (kind is TransportKind.Rtu or TransportKind.Ascii)
            {
                MessageBox.Show(dialog, "Serial RTU/ASCII transports are not available yet. Choose TCP, UDP, RTU over TCP or RTU over UDP.",
                    "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string address = bind.Text.Trim();
            if (address.Length > 0 && address is not ("*" or "localhost") && !IPAddress.TryParse(address, out _))
            {
                MessageBox.Show(dialog, $"'{address}' is not a valid IP address. Use 0.0.0.0, 127.0.0.1, * or localhost.",
                    "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                bind.Focus();
                return;
            }
            string policyValue = policy.SelectedIndex switch
            {
                1 => "ignoreUnitId",
                2 => "map",
                _ => "strict"
            };
            var parsedMap = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string entry in unitMap.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = entry.Split('=', 2);
                string key = parts.Length == 2 ? parts[0].Trim() : "";
                string value = parts.Length == 2 ? parts[1].Trim() : "";
                if (parts.Length != 2 || !byte.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    || !byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    MessageBox.Show(dialog, $"Unit map entry '{entry}' is invalid. Use request=served, for example 42=1.",
                        "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    unitMap.Focus();
                    return;
                }
                parsedMap[key] = int.Parse(value, CultureInfo.InvariantCulture);
            }
            if (policyValue == "map" && parsedMap.Count == 0)
            {
                MessageBox.Show(dialog, "The map policy needs at least one unit map entry, for example 42=1.",
                    "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                unitMap.Focus();
                return;
            }
            result = new TransportProfile
            {
                Type = kind switch
                {
                    TransportKind.RtuOverTcp => "rtuOverTcp",
                    TransportKind.RtuOverUdp => "rtuOverUdp",
                    TransportKind.Udp => "udp",
                    TransportKind.Rtu => "rtu",
                    TransportKind.Ascii => "ascii",
                    _ => "tcp"
                },
                BindAddress = address.Length == 0 ? "0.0.0.0" : address,
                Port = (int)port.Value,
                MaxClients = (int)maxClients.Value,
                UnitIdPolicy = policyValue,
                KeepAlive = keepAlive.Checked,
                IdleTimeoutMs = (int)idle.Value,
                UnitMap = parsedMap,
                Extra = current.Extra
            };
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        });
        dialog.Button("Cancel", () =>
        {
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        });
        dialog.ShowDialog(owner);
        return result;
    }

    private sealed record KindItem(TransportKind Kind)
    {
        public override string ToString() => ServerOptions.DisplayName(Kind) + (Kind is TransportKind.Rtu or TransportKind.Ascii ? " (not supported)" : "");
    }

    private static TransportKind Kind(this TransportProfile profile)
    {
        try { return ServerOptions.ParseTransport(profile.Type); }
        catch (ArgumentException) { return TransportKind.Tcp; }
    }

    private static string FormatMap(Dictionary<string, int>? map) =>
        map is null ? "" : string.Join(", ", map.Select(pair => $"{pair.Key}={pair.Value}"));
}
