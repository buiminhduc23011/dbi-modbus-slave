using System.Globalization;
using System.Net;
using System.Net.Sockets;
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
        var autoStart = new CheckBox { Text = "Start server when this workspace opens", AutoSize = true, Checked = current.AutoStart };
        var idle = new NumericUpDown { Minimum = 0, Maximum = 86_400_000, Value = Math.Clamp(current.IdleTimeoutMs, 0, 86_400_000), Width = 130 };
        var unitMap = new TextBox
        {
            Width = 220, Text = FormatMap(current.UnitMap),
            PlaceholderText = "42=1, 43=2"
        };
        var note = new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText,
            Text = "Port 0 asks the OS for a free port. Unit map is only used by the map policy."
        };

        dialog.Row("Transport", transport);
        dialog.Row("Bind address", bind);
        dialog.Row("Port", port);
        dialog.Row("Max clients", maxClients);
        dialog.Row("Unit ID policy", policy);
        dialog.Row("Unit map", unitMap);
        dialog.Row("", keepAlive);
        dialog.Row("", autoStart);
        dialog.Row("Idle timeout (ms)", idle);
        var serialPort = new TextBox { Text = current.SerialPort, Width = 160 };
        var baud = new NumericUpDown { Minimum = 300, Maximum = 921600, Value = Math.Clamp(current.BaudRate, 300, 921600) };
        var dataBits = new NumericUpDown { Minimum = 7, Maximum = 8, Value = Math.Clamp(current.DataBits, 7, 8) };
        var stopBits = new NumericUpDown { Minimum = 1, Maximum = 2, Value = Math.Clamp(current.StopBits, 1, 2) };
        var parity = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        parity.Items.AddRange(["none", "even", "odd"]);
        parity.SelectedItem = current.Parity?.ToLowerInvariant() ?? "none";
        var rts = new CheckBox { Text = "Toggle RTS during transmission", Checked = current.RtsToggle, AutoSize = true };
        var echo = new CheckBox { Text = "Remove local echo", Checked = current.RemoveEcho, AutoSize = true };
        dialog.Row("Serial port", serialPort);
        dialog.Row("Baud rate", baud);
        dialog.Row("Data bits", dataBits);
        dialog.Row("Parity", parity);
        dialog.Row("Stop bits", stopBits);
        dialog.Row("", rts);
        dialog.Row("", echo);
        void UpdateFields()
        {
            bool serial = ((KindItem)transport.SelectedItem!).Kind is TransportKind.Rtu or TransportKind.Ascii;
            foreach (Control control in new Control[] { serialPort, baud, dataBits, parity, stopBits, rts, echo }) control.Enabled = serial;
            foreach (Control control in new Control[] { bind, port, maxClients, keepAlive, idle, policy, unitMap }) control.Enabled = !serial;
        }
        transport.SelectedIndexChanged += (_, _) => UpdateFields();
        UpdateFields();
        dialog.Row("", note);

        TransportProfile? Build()
        {
            var kind = ((KindItem)transport.SelectedItem!).Kind;
            string address = bind.Text.Trim();
            if (address.Length > 0 && address is not ("*" or "localhost") && !IPAddress.TryParse(address, out _))
            {
                MessageBox.Show(dialog, $"'{address}' is not a valid IP address. Use 0.0.0.0, 127.0.0.1, * or localhost.",
                    "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                bind.Focus();
                return null;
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
                    return null;
                }
                parsedMap[key] = int.Parse(value, CultureInfo.InvariantCulture);
            }
            if (policyValue == "map" && parsedMap.Count == 0)
            {
                MessageBox.Show(dialog, "The map policy needs at least one unit map entry, for example 42=1.",
                    "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                unitMap.Focus();
                return null;
            }
            return new TransportProfile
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
                AutoStart = autoStart.Checked,
                ListenOnly = current.ListenOnly,
                UnitMap = parsedMap,
                SerialPort = serialPort.Text.Trim(), BaudRate = (int)baud.Value, StopBits = (int)stopBits.Value,
                DataBits = (int)dataBits.Value, Parity = parity.SelectedItem?.ToString() ?? "none",
                RtsToggle = rts.Checked, RemoveEcho = echo.Checked, AsciiCharTimeoutMs = current.AsciiCharTimeoutMs,
                Extra = current.Extra
            };
        }

        TransportProfile? result = null;
        dialog.AcceptButton = dialog.Button("OK", () =>
        {
            result = Build();
            if (result is null) return;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        });
        dialog.Button("Test", () =>
        {
            var candidate = Build();
            if (candidate is not null) TestConnection(dialog, candidate);
        });
        dialog.Button("Cancel", () =>
        {
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        });
        dialog.ShowDialog(owner);
        return result;
    }

    private static void TestConnection(IWin32Window owner, TransportProfile candidate)
    {
        try
        {
            TransportKind kind = ServerOptions.ParseTransport(candidate.Type);
            if (kind is TransportKind.Rtu or TransportKind.Ascii)
            {
                using var line = new DBI.ModbusSlave.Serial.SerialPortLine(candidate);
            }
            else if (kind is TransportKind.Udp or TransportKind.RtuOverUdp)
            {
                using var udp = new UdpClient(new IPEndPoint(Resolve(candidate.BindAddress), candidate.Port));
            }
            else
            {
                var listener = new TcpListener(Resolve(candidate.BindAddress), candidate.Port);
                listener.Start();
                listener.Stop();
            }
            MessageBox.Show(owner, "Connection test succeeded. The endpoint is available.",
                "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException
                                       or InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(owner, "Connection test failed:\n" + ex.Message,
                "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static IPAddress Resolve(string? bindAddress)
    {
        string text = (bindAddress ?? "").Trim();
        if (text is "" or "*" or "0.0.0.0") return IPAddress.Any;
        if (text.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
        return IPAddress.Parse(text);
    }

    private sealed record KindItem(TransportKind Kind)
    {
        public override string ToString() => ServerOptions.DisplayName(Kind);
    }

    private static TransportKind Kind(this TransportProfile profile)
    {
        try { return ServerOptions.ParseTransport(profile.Type); }
        catch (ArgumentException) { return TransportKind.Tcp; }
    }

    private static string FormatMap(Dictionary<string, int>? map) =>
        map is null ? "" : string.Join(", ", map.Select(pair => $"{pair.Key}={pair.Value}"));
}
