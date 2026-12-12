using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal sealed partial class MainForm : Form
{
    internal static Icon ProductIcon { get; } = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;

    private readonly MenuStrip menu = new();
    private readonly ToolStrip toolbar = new();
    private readonly StatusStrip status = new();
    private readonly ToolStripStatusLabel lblState = new("Stopped") { BorderSides = ToolStripStatusLabelBorderSides.Right };
    private readonly ToolStripStatusLabel lblEndpoint = new("") { BorderSides = ToolStripStatusLabelBorderSides.Right };
    private readonly ToolStripStatusLabel lblClients = new("Clients: 0") { BorderSides = ToolStripStatusLabelBorderSides.Right };
    private readonly ToolStripStatusLabel lblRate = new("0 req/s") { BorderSides = ToolStripStatusLabelBorderSides.Right };
    private readonly ToolStripStatusLabel lblExceptions = new("Exceptions: 0") { BorderSides = ToolStripStatusLabelBorderSides.Right };
    private readonly ToolStripStatusLabel lblHint = new("") { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly ToolStripStatusLabel lblFooter = new(AppInfo.VersionLabel + "  •  " + AppInfo.WebsiteDisplay) { IsLink = true };

    private readonly ToolStripButton btnStart = new("Start") { DisplayStyle = ToolStripItemDisplayStyle.Text };
    private readonly ToolStripButton btnStop = new("Stop") { DisplayStyle = ToolStripItemDisplayStyle.Text };
    private readonly ToolStripButton btnSettings = new("Settings…") { DisplayStyle = ToolStripItemDisplayStyle.Text };
    private readonly ToolStripMenuItem menuStart = new("&Start") { ShortcutKeys = Keys.F5 };
    private readonly ToolStripMenuItem menuStop = new("S&top") { ShortcutKeys = Keys.Shift | Keys.F5 };
    private readonly ToolStripMenuItem menuPause = new("&Pause refresh") { CheckOnClick = true };
    private readonly ToolStripMenuItem recentMenu = new("Recent &profiles");
    private readonly ToolStripMenuItem recentWorkspaceMenu = new("Recent &workspaces");

    private readonly TreeView tree = new();
    private readonly TabControl areaTabs = new();
    private readonly RegisterGrid gridCoils = new();
    private readonly RegisterGrid gridDiscrete = new();
    private readonly RegisterGrid gridHolding = new();
    private readonly RegisterGrid gridInput = new();
    private readonly TabControl bottomTabs = new();
    private readonly TrafficPanel traffic = new();
    private readonly StatisticsPanel statistics = new();

    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer drainTimer = new() { Interval = 200 };
    private readonly ConcurrentQueue<TrafficRecord> pendingTraffic = new();

    private DeviceProfile profile = Samples.CreateBlank("Untitled");
    private string? profilePath;
    private string? workspacePath;
    private List<SlaveDevice> devices = [];
    private ModbusServerHost? host;
    private SlaveDevice? boundDevice;
    private SplitContainer? mainSplit;
    private SplitContainer? rightSplit;
    private bool pauseRefresh;
    private bool closing;

    private sealed record DeviceSelection(SlaveDevice Device);
    private sealed record AreaSelection(SlaveDevice Device, ModbusArea Area);

    private readonly bool smoke;
    private long revision;
    private long savedRevision;

    private void OnDataChanged(DataChange change) => Interlocked.Increment(ref revision);

    private bool ConfirmReplacement()
    {
        foreach (var grid in new[] { gridCoils, gridDiscrete, gridHolding, gridInput })
            grid.CommitEdit();
        if (smoke || savedRevision == Interlocked.Read(ref revision)) return true;
        var choice = MessageBox.Show(this, "Save changes to the workspace before continuing?",
            "Unsaved changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return choice == DialogResult.No || choice == DialogResult.Yes && SaveWorkspace(false);
    }

    internal MainForm(bool smoke = false)
    {
        Text = AppInfo.ProductName + " " + AppInfo.VersionLabel;
        this.smoke = smoke;
        Icon = ProductIcon;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1024, 700);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildMenuToolbarAndStatus();
        BuildLayout();

        gridCoils.Status += SetHint;
        gridDiscrete.Status += SetHint;
        gridHolding.Status += SetHint;
        gridInput.Status += SetHint;
        traffic.Status += SetHint;

        refreshTimer.Tick += (_, _) => OnRefreshTick();
        drainTimer.Tick += (_, _) => DrainTraffic();
        refreshTimer.Start();
        drainTimer.Start();

        Load += async (_, _) => await LoadInitialProfileAsync();
        FormClosing += OnFormClosing;
    }

    private void BuildMenuToolbarAndStatus()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&New workspace", null, (_, _) => _ = NewWorkspaceAsync()) { ShortcutKeys = Keys.Control | Keys.N });
        file.DropDownItems.Add(new ToolStripMenuItem("&Open workspace…", null, (_, _) => _ = OpenWorkspaceAsync()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("&Save workspace", null, (_, _) => SaveWorkspace(false)) { ShortcutKeys = Keys.Control | Keys.S });
        file.DropDownItems.Add(new ToolStripMenuItem("Save workspace &as…", null, (_, _) => SaveWorkspace(true)) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.S });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Open &profile…", null, (_, _) => _ = OpenProfileAsync()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("Save profile (definitions)", null, (_, _) => SaveProfile(false)) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.S });
        file.DropDownItems.Add(recentWorkspaceMenu);
        file.DropDownItems.Add(recentMenu);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Open &demo profile", null, (_, _) => _ = LoadDemoAsync()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Import register map (CSV)…", null, (_, _) => _ = ImportRegisterMapAsync()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Export register map (CSV)…", null, (_, _) => ExportRegisterMap()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));

        var connection = new ToolStripMenuItem("&Connection");
        menuStart.Click += (_, _) => StartServer();
        menuStop.Click += (_, _) => _ = StopServerAsync();
        connection.DropDownItems.Add(menuStart);
        connection.DropDownItems.Add(menuStop);
        connection.DropDownItems.Add(new ToolStripSeparator());
        connection.DropDownItems.Add(new ToolStripMenuItem("&Settings…", null, (_, _) => _ = EditSettingsAsync()) { ShortcutKeys = Keys.F3 });

        var setup = new ToolStripMenuItem("&Setup");
        setup.DropDownItems.Add(new ToolStripMenuItem("&Device manager…", null, (_, _) => _ = ManageDevicesAsync()));

        var view = new ToolStripMenuItem("&View");
        menuPause.CheckedChanged += (_, _) => pauseRefresh = menuPause.Checked;
        view.DropDownItems.Add(menuPause);
        view.DropDownItems.Add(new ToolStripMenuItem("&Clear traffic", null, (_, _) => traffic.ClearTraffic()));
        view.DropDownItems.Add(new ToolStripMenuItem("&Traffic tab", null, (_, _) => bottomTabs.SelectedTab = bottomTabs.TabPages[0]));
        view.DropDownItems.Add(new ToolStripMenuItem("S&tatistics tab", null, (_, _) => bottomTabs.SelectedTab = bottomTabs.TabPages[1]));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("DBI Website", null, (_, _) => AppInfo.OpenWebsite()));
        help.DropDownItems.Add(new ToolStripMenuItem("About " + AppInfo.ProductName, null, (_, _) => AboutDialog.Show(this)));

        menu.Items.AddRange([file, connection, setup, view, help]);
        MainMenuStrip = menu;
        RebuildRecentMenu();

        toolbar.GripStyle = ToolStripGripStyle.Hidden;
        toolbar.Padding = new Padding(4, 2, 4, 2);
        btnStart.Click += (_, _) => StartServer();
        btnStop.Click += (_, _) => _ = StopServerAsync();
        btnSettings.Click += (_, _) => _ = EditSettingsAsync();
        toolbar.Items.AddRange([btnStart, btnStop, btnSettings, new ToolStripSeparator()]);
        toolbar.Items.Add(new ToolStripLabel("F5 start/stop · F3 settings · Edit cells directly to change slave data"));

        lblFooter.IsLink = true;
        lblFooter.Click += (_, _) => AppInfo.OpenWebsite();
        status.Items.AddRange([lblState, lblEndpoint, lblClients, lblRate, lblExceptions, lblHint, lblFooter]);
    }

    private void BuildLayout()
    {
        tree.Dock = DockStyle.Fill;
        tree.HideSelection = false;
        tree.ShowLines = true;
        tree.ShowRootLines = true;
        tree.AfterSelect += (_, _) => OnTreeSelectionChanged();

        areaTabs.Dock = DockStyle.Fill;
        AddAreaTab("Coils (0x)", gridCoils);
        AddAreaTab("Discrete Inputs (1x)", gridDiscrete);
        AddAreaTab("Holding Registers (4x)", gridHolding);
        AddAreaTab("Input Registers (3x)", gridInput);
        areaTabs.SelectedIndexChanged += (_, _) => RefreshCurrentGrid();

        bottomTabs.Dock = DockStyle.Fill;
        var trafficTab = new TabPage("Traffic");
        trafficTab.Controls.Add(traffic);
        var statisticsTab = new TabPage("Statistics");
        statisticsTab.Controls.Add(statistics);
        bottomTabs.TabPages.Add(trafficTab);
        bottomTabs.TabPages.Add(statisticsTab);

        var right = new SplitContainer
        {
            Dock = DockStyle.Fill, Orientation = Orientation.Horizontal
        };
        right.Panel1.Controls.Add(areaTabs);
        right.Panel2.Controls.Add(bottomTabs);

        var main = new SplitContainer
        {
            Dock = DockStyle.Fill, Orientation = Orientation.Vertical
        };
        main.Panel1.Controls.Add(tree);
        main.Panel2.Controls.Add(right);
        mainSplit = main;
        rightSplit = right;

        Controls.Add(main);
        Controls.Add(status);
        Controls.Add(toolbar);
        Controls.Add(menu);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (mainSplit is not null)
        {
            mainSplit.Panel1MinSize = 200;
            mainSplit.Panel2MinSize = 500;
            mainSplit.SplitterDistance = SafeDistance(mainSplit, 280, vertical: true);
        }
        if (rightSplit is not null)
        {
            rightSplit.Panel1MinSize = 200;
            rightSplit.Panel2MinSize = 150;
            rightSplit.SplitterDistance = SafeDistance(rightSplit, 470, vertical: false);
        }
    }

    private static int SafeDistance(SplitContainer container, int desired, bool vertical)
    {
        int available = vertical ? container.Width : container.Height;
        int maximum = Math.Max(container.Panel1MinSize, available - container.Panel2MinSize);
        return Math.Clamp(desired, container.Panel1MinSize, maximum);
    }

    private void AddAreaTab(string title, RegisterGrid grid)
    {
        var page = new TabPage(title);
        page.Controls.Add(grid);
        areaTabs.TabPages.Add(page);
    }

    private async Task LoadInitialProfileAsync()
    {
        try
        {
            await ApplyProfileAsync(Samples.LoadDemo(), null, restart: false);
            SetHint("Demo profile loaded. Press F5 to start the server.");
        }
        catch (Exception ex)
        {
            await ApplyProfileAsync(Samples.CreateBlank("Untitled"), null, restart: false);
            MessageBox.Show(this, "The demo profile could not be loaded: " + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task<bool> ApplyProfileAsync(DeviceProfile next, string? path, bool restart, bool replace = false, WorkspaceDocument? workspace = null)
    {
        IReadOnlyList<SlaveDevice> created;
        ServerOptions options;
        try
        {
            // Validate and build the replacement before touching the running profile.
            created = ProfileFactory.CreateDevices(next);
            if (workspace is not null) WorkspaceFile.ApplyData(workspace, created);
            options = CreateOptions(next.Transport);
        }
        catch (Exception ex) when (ex is ProfileValidationException or ArgumentException or NotSupportedException or IOException)
        {
            MessageBox.Show(this, ex.Message, "DBI Modbus Slave", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        if (replace && !ConfirmReplacement()) return false;
        bool wasRunning = host?.State == ServerState.Running;
        (int Unit, ModbusArea Area) previous = CaptureSelection();
        if (host is not null)
        {
            var old = host;
            host = null;
            await old.DisposeAsync();
        }
        profile = next;
        profilePath = path;
        foreach (var device in devices) device.Changed -= OnDataChanged;
        devices = created.ToList();
        foreach (var device in devices) device.Changed += OnDataChanged;
        if (replace) savedRevision = Interlocked.Read(ref revision);
        else if (restart) Interlocked.Increment(ref revision);
        host = new ModbusServerHost(devices, options);
        host.Traffic += OnTraffic;
        host.StateChanged += OnHostStateChanged;
        RebuildTree();
        if (devices.Any(device => device.UnitId == previous.Unit))
            RestoreSelection(new WorkspaceSelection { UnitId = previous.Unit, Area = previous.Area });
        UpdateTitle();
        UpdateServerUi();
        if (restart && wasRunning) StartServer();
        return true;
    }

    private static ServerOptions CreateOptions(TransportProfile transport)
    {
        var map = new Dictionary<byte, byte>();
        foreach (var (key, value) in transport.UnitMap ?? [])
            if (byte.TryParse(key, out byte source) && value is >= 0 and <= 255)
                map[source] = (byte)value;
        string policy = (transport.UnitIdPolicy ?? "strict").Replace("-", "").ToLowerInvariant();
        return new ServerOptions
        {
            Transport = ServerOptions.ParseTransport(transport.Type),
            BindAddress = transport.BindAddress ?? "0.0.0.0",
            Port = transport.Port,
            MaxClients = transport.MaxClients,
            IdleTimeoutMs = transport.IdleTimeoutMs,
            KeepAlive = transport.KeepAlive,
            UnitPolicy = policy switch
            {
                "ignoreunitid" or "ignore" => UnitPolicy.IgnoreUnitId,
                "map" => UnitPolicy.Map,
                _ => UnitPolicy.Strict
            },
            UnitMap = map.Count > 0 ? map : null
        };
    }

    private void RebuildTree()
    {
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            if (profile is null) return;
            var root = new TreeNode(profile.Name.Length > 0 ? profile.Name : "Profile");
            foreach (var device in devices.OrderBy(item => item.UnitId))
            {
                string text = $"{device.UnitId}: {device.Name}" + (device.Enabled ? "" : " (disabled)");
                var node = new TreeNode(text) { Tag = new DeviceSelection(device) };
                foreach (var area in Enum.GetValues<ModbusArea>())
                {
                    int length = device.Areas.Where(block => block.Area == area).Sum(block => block.Length);
                    if (length == 0) continue;
                    node.Nodes.Add(new TreeNode($"{AreaTitle(area)} ({length:N0})")
                    {
                        Tag = new AreaSelection(device, area)
                    });
                }
                root.Nodes.Add(node);
            }
            tree.Nodes.Add(root);
            root.ExpandAll();
            if (root.Nodes.Count > 0) tree.SelectedNode = root.Nodes[0];
            else BindDevice(null);
        }
        finally
        {
            tree.EndUpdate();
        }
    }

    private void OnTreeSelectionChanged()
    {
        switch (tree.SelectedNode?.Tag)
        {
            case AreaSelection selection:
                BindDevice(selection.Device);
                areaTabs.SelectedIndex = AreaIndex(selection.Area);
                break;
            case DeviceSelection selection:
                BindDevice(selection.Device);
                int preferred = selection.Device.Areas.Any(block => block.Area == ModbusArea.HoldingRegisters)
                    ? AreaIndex(ModbusArea.HoldingRegisters)
                    : selection.Device.Areas.Select(block => AreaIndex(block.Area)).DefaultIfEmpty(0).Min();
                areaTabs.SelectedIndex = preferred;
                break;
            default:
                BindDevice(null);
                break;
        }
    }

    private void BindDevice(SlaveDevice? device)
    {
        if (ReferenceEquals(boundDevice, device)) return;
        boundDevice = device;
        gridCoils.Bind(device, ModbusArea.Coils);
        gridDiscrete.Bind(device, ModbusArea.DiscreteInputs);
        gridHolding.Bind(device, ModbusArea.HoldingRegisters);
        gridInput.Bind(device, ModbusArea.InputRegisters);
    }

    private static int AreaIndex(ModbusArea area) => area switch
    {
        ModbusArea.Coils => 0,
        ModbusArea.DiscreteInputs => 1,
        ModbusArea.HoldingRegisters => 2,
        _ => 3
    };

    private static string AreaTitle(ModbusArea area) => area switch
    {
        ModbusArea.Coils => "Coils",
        ModbusArea.DiscreteInputs => "Discrete Inputs",
        ModbusArea.HoldingRegisters => "Holding Registers",
        _ => "Input Registers"
    };

    private void RefreshCurrentGrid()
    {
        if (pauseRefresh) return;
        if (areaTabs.SelectedIndex < 0) return;
        switch (areaTabs.SelectedIndex)
        {
            case 0: gridCoils.RefreshValues(); break;
            case 1: gridDiscrete.RefreshValues(); break;
            case 2: gridHolding.RefreshValues(); break;
            default: gridInput.RefreshValues(); break;
        }
    }

    private void OnRefreshTick()
    {
        RefreshCurrentGrid();
        if (host is null) return;
        ServerStatistics stats = host.GetStatistics();
        statistics.Update(stats, host.GetFunctionStatistics());
        lblClients.Text = $"Clients: {stats.Clients}";
        lblRate.Text = $"{stats.RequestsPerSecond:0} req/s";
        lblExceptions.Text = $"Exceptions: {stats.Exceptions:N0}";
    }

    private void DrainTraffic()
    {
        if (pendingTraffic.IsEmpty) return;
        var batch = new List<TrafficRecord>(512);
        while (batch.Count < 2000 && pendingTraffic.TryDequeue(out var record))
            batch.Add(record);
        traffic.Append(batch);
    }

    private void OnTraffic(object? sender, TrafficRecord record) => pendingTraffic.Enqueue(record);

    private void OnHostStateChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) BeginInvoke(UpdateServerUi);
        else UpdateServerUi();
    }

    private void StartServer()
    {
        if (host is null) return;
        StartResult result = host.Start();
        if (!result.Success)
        {
            SetHint("Start failed: " + result.Error);
            MessageBox.Show(this, "Cannot start server: " + result.Error, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        else
        {
            SetHint($"Listening on {ServerOptions.DisplayName(host.Options.Transport)} port {host.ListeningPort}.");
        }
        UpdateServerUi();
    }

    private async Task StopServerAsync()
    {
        if (host is null) return;
        await host.StopAsync();
        SetHint("Server stopped.");
        UpdateServerUi();
    }

    private void UpdateServerUi()
    {
        ServerState state = host?.State ?? ServerState.Stopped;
        lblState.Text = host is null
            ? "No server"
            : state switch
            {
                ServerState.Running => "Running",
                ServerState.Starting => "Starting",
                ServerState.Stopping => "Stopping",
                ServerState.Faulted => "Faulted: " + (host.LastError ?? "unknown error"),
                _ => "Stopped"
            };
        lblState.ForeColor = state switch
        {
            ServerState.Running => Color.DarkGreen,
            ServerState.Faulted => Color.Firebrick,
            _ => SystemColors.ControlText
        };
        lblEndpoint.Text = host is null
            ? ""
            : $"{ServerOptions.DisplayName(host.Options.Transport)} {host.Options.BindAddress}:{(state == ServerState.Running ? host.ListeningPort : host.Options.Port)}";
        bool running = state == ServerState.Running;
        bool canStart = host is not null && (state is ServerState.Stopped or ServerState.Faulted);
        bool canConfigure = host is not null && (state is ServerState.Stopped or ServerState.Faulted);
        btnStart.Enabled = canStart;
        btnStop.Enabled = running;
        btnSettings.Enabled = canConfigure;
        menuStart.Enabled = canStart;
        menuStop.Enabled = running;
    }

    private async Task LoadDemoAsync()
    {
        try
        {
            DeviceProfile demo = Samples.LoadDemo();
            if (!await ApplyProfileAsync(demo, null, restart: true, replace: true)) return;
            workspacePath = null;
            UpdateTitle();
            SetHint("Demo profile loaded.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Cannot load the demo profile: " + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task NewWorkspaceAsync()
    {
        DeviceProfile blank = Samples.CreateBlank("Untitled " + DateTime.Now.ToString("HHmm"));
        if (!await ApplyProfileAsync(blank, null, restart: true, replace: true)) return;
        workspacePath = null;
        UpdateTitle();
        SetHint("New blank workspace created.");
    }

    private async Task OpenWorkspaceAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "DBI Modbus Slave workspace (*.dbislave)|*.dbislave|All files (*.*)|*.*",
            Title = "Open DBI Modbus Slave workspace"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await LoadWorkspaceFileAsync(dialog.FileName);
    }

    private async Task LoadWorkspaceFileAsync(string path)
    {
        try
        {
            WorkspaceDocument document = WorkspaceFile.Load(path);
            // Validate the runtime snapshot before replacing the live profile.
            if (!await ApplyProfileAsync(document.Profile, null, restart: true, replace: true, workspace: document)) return;
            workspacePath = path;
            RecentFiles.Add(path, "recent-workspaces");
            RebuildRecentMenu();
            RestoreSelection(document.Selection);
            UpdateTitle();
            SetHint($"Workspace opened: {path}");
        }
        catch (Exception ex) when (ex is WorkspaceFormatException or IOException or UnauthorizedAccessException
                                       or ProfileValidationException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, "Cannot open workspace:\n" + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SaveWorkspace(bool saveAs)
    {
        foreach (var grid in new[] { gridCoils, gridDiscrete, gridHolding, gridInput }) grid.CommitEdit();
        string? path = workspacePath;
        if (saveAs || string.IsNullOrEmpty(path))
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "DBI Modbus Slave workspace (*.dbislave)|*.dbislave|All files (*.*)|*.*",
                FileName = (string.IsNullOrWhiteSpace(profile.Name) ? "modbus-slave" : profile.Name) + ".dbislave",
                Title = "Save DBI Modbus Slave workspace"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            path = dialog.FileName;
        }
        try
        {
            var (unit, area) = CaptureSelection();
            long capturedRevision = Interlocked.Read(ref revision);
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, unit, area));
            savedRevision = capturedRevision;
            workspacePath = path;
            RecentFiles.Add(path, "recent-workspaces");
            RebuildRecentMenu();
            UpdateTitle();
            SetHint($"Workspace saved: {path} (atomic write with .bak backup).");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Cannot save workspace:\n" + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private async Task OpenProfileAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "DBI Modbus Slave profile (*.json)|*.json|All files (*.*)|*.*",
            Title = "Open DBI Modbus Slave profile"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await LoadProfileFileAsync(dialog.FileName);
    }

    private async Task LoadProfileFileAsync(string path)
    {
        try
        {
            DeviceProfile loaded = ProfileJson.Load(File.ReadAllText(path, Encoding.UTF8));
            if (!await ApplyProfileAsync(loaded, path, restart: true, replace: true)) return;
            workspacePath = null;
            RecentFiles.Add(path);
            RebuildRecentMenu();
            UpdateTitle();
            SetHint($"Opened {path}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileValidationException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, "Cannot open profile:\n" + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveProfile(bool saveAs)
    {
        string? path = profilePath;
        if (saveAs || string.IsNullOrEmpty(path))
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "DBI Modbus Slave profile (*.json)|*.json|All files (*.*)|*.*",
                FileName = string.IsNullOrWhiteSpace(profile.Name) ? "modbus-slave.json" : profile.Name + ".json",
                Title = "Save DBI Modbus Slave profile"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            path = dialog.FileName;
        }
        try
        {
            string json = ProfileJson.Save(profile);
            File.WriteAllText(path, json, new UTF8Encoding(false));
            profilePath = path;
            RecentFiles.Add(path);
            RebuildRecentMenu();
            UpdateTitle();
            SetHint($"Saved {path}. Runtime register values are not part of the profile.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileValidationException)
        {
            MessageBox.Show(this, "Cannot save profile:\n" + ex.Message, "DBI Modbus Slave",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RebuildRecentMenu()
    {
        FillRecentMenu(recentMenu, "recent", "profiles", LoadProfileFileAsync);
        FillRecentMenu(recentWorkspaceMenu, "recent-workspaces", "workspaces", LoadWorkspaceFileAsync);
    }

    private static void FillRecentMenu(ToolStripMenuItem menu, string scope, string label, Func<string, Task> open)
    {
        menu.DropDownItems.Clear();
        var files = RecentFiles.Load(scope);
        if (files.Count == 0)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem($"(no recent {label})") { Enabled = false });
            return;
        }
        foreach (string file in files)
            menu.DropDownItems.Add(new ToolStripMenuItem(file, null, (_, _) => _ = open(file)));
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem($"Clear recent {label}", null, (_, _) =>
        {
            RecentFiles.Clear(scope);
            menu.DropDownItems.Clear();
            menu.DropDownItems.Add(new ToolStripMenuItem($"(no recent {label})") { Enabled = false });
        }));
    }

    private async Task EditSettingsAsync()
    {
        TransportProfile? updated = ConnectionSettingsDialog.Edit(this, profile.Transport);
        if (updated is null) return;
        TransportProfile backup = profile.Transport;
        profile.Transport = updated;
        try
        {
            ProfileJson.Validate(profile);
        }
        catch (ProfileValidationException ex)
        {
            profile.Transport = backup;
            MessageBox.Show(this, ex.Message, "Connection Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!await ApplyProfileAsync(profile, profilePath, restart: true))
        {
            profile.Transport = backup;
            return;
        }
        SetHint("Connection settings applied.");
    }

    private async Task ManageDevicesAsync()
    {
        using var dialog = new DeviceManagerDialog(profile);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result is null) return;
        await ApplyProfileAsync(dialog.Result, profilePath, restart: true);
        SetHint("Device list updated.");
    }

    private async Task ImportRegisterMapAsync()
    {
        if (boundDevice is null)
        {
            SetHint("Select a device in the tree before importing a register map.");
            return;
        }
        using var dialog = new OpenFileDialog
        {
            Filter = "Register map CSV (*.csv)|*.csv|All files (*.*)|*.*",
            Title = "Import register map"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            IReadOnlyList<ProfileValue> imported = RegisterMapCsv.Parse(File.ReadAllText(dialog.FileName, Encoding.UTF8));
            var draft = ProfileJson.Load(ProfileJson.Save(profile));
            int unit = boundDevice.UnitId;
            ProfileDevice? target = draft.Devices.FirstOrDefault(item => item.UnitId == unit);
            if (target is null)
            {
                MessageBox.Show(this, $"Unit {unit} no longer exists in the profile.", "Import Register Map",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (target.Values.Count > 0 && MessageBox.Show(this,
                    $"Replace {target.Values.Count} value definition(s) of unit {unit} with {imported.Count} row(s) from the CSV?",
                    "Import Register Map", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            target.Values = [.. imported];
            ProfileJson.Validate(draft);
            await ApplyProfileAsync(draft, profilePath, restart: true);
            SetHint($"Imported {imported.Count} value definition(s) into unit {unit}.");
        }
        catch (CsvFormatException ex)
        {
            MessageBox.Show(this, ex.Message, "Import Register Map", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (ProfileValidationException ex)
        {
            MessageBox.Show(this, "The CSV values do not fit the device configuration:\n" + ex.Message,
                "Import Register Map", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Cannot read the CSV file:\n" + ex.Message, "Import Register Map",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportRegisterMap()
    {
        if (boundDevice is null)
        {
            SetHint("Select a device in the tree before exporting a register map.");
            return;
        }
        ProfileDevice? target = profile.Devices.FirstOrDefault(item => item.UnitId == boundDevice.UnitId);
        if (target is null) return;
        using var dialog = new SaveFileDialog
        {
            Filter = "Register map CSV (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = (string.IsNullOrWhiteSpace(target.Name) ? "device" : target.Name) + "-registers.csv",
            Title = "Export register map"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, RegisterMapCsv.Export(target), new UTF8Encoding(false));
            SetHint($"Exported {target.Values.Count} value definition(s) to {dialog.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Cannot write the CSV file:\n" + ex.Message, "Export Register Map",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateTitle()
    {
        string file = workspacePath is not null ? Path.GetFileName(workspacePath)
            : profilePath is not null ? Path.GetFileName(profilePath)
            : "(unsaved workspace)";
        Text = $"{AppInfo.ProductName} {AppInfo.VersionLabel} — {profile.Name} — {file}";
    }

    private (int Unit, ModbusArea Area) CaptureSelection()
    {
        if (tree.SelectedNode?.Tag is AreaSelection area) return (area.Device.UnitId, area.Area);
        if (tree.SelectedNode?.Tag is DeviceSelection device)
            return (device.Device.UnitId, device.Device.Areas.Any(block => block.Area == ModbusArea.HoldingRegisters)
                ? ModbusArea.HoldingRegisters
                : device.Device.Areas.Select(block => block.Area).DefaultIfEmpty(ModbusArea.HoldingRegisters).Min());
        return (devices.FirstOrDefault()?.UnitId ?? 0, ModbusArea.HoldingRegisters);
    }

    private void RestoreSelection(WorkspaceSelection? selection)
    {
        if (selection is null) return;
        TreeNode? target = FindNode(tree.Nodes, node => node.Tag is AreaSelection area &&
                                                         area.Device.UnitId == selection.UnitId && area.Area == selection.Area)
            ?? FindNode(tree.Nodes, node => node.Tag is DeviceSelection device && device.Device.UnitId == selection.UnitId);
        if (target is not null) tree.SelectedNode = target;
    }

    private static TreeNode? FindNode(TreeNodeCollection nodes, Func<TreeNode, bool> predicate)
    {
        foreach (TreeNode node in nodes)
        {
            if (predicate(node)) return node;
            TreeNode? child = FindNode(node.Nodes, predicate);
            if (child is not null) return child;
        }
        return null;
    }

    internal string SmokeSummary() =>
        $"title='{Text}'; devices={devices.Count}; treeNodes={tree.GetNodeCount(true)}; host={host?.State.ToString() ?? "none"}; profile={profile.Name}";

    internal string SmokeWorkspace()
    {
        Interlocked.Increment(ref revision);
        if (!ConfirmReplacement()) throw new InvalidOperationException("Smoke workspace guard failed.");
        string path = Path.Combine(Path.GetTempPath(), "dbi-modbus-slave-smoke-" + Guid.NewGuid().ToString("N") + ".dbislave");
        try
        {
            var (unit, area) = CaptureSelection();
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, unit, area));
            WorkspaceDocument document = WorkspaceFile.Load(path);
            return $"workspaceBytes={new FileInfo(path).Length}; selection={document.Selection?.UnitId}/{document.Selection?.Area}; devices={document.Devices.Count}";
        }
        catch (Exception ex)
        {
            return "workspace failed: " + ex.Message;
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
            try { File.Delete(path + ".bak"); } catch (IOException) { }
        }
    }

    internal string SmokeRoundTrip()
    {
        if (host is null) return "no host";
        int originalPort = profile.Transport.Port;
        try
        {
            profile.Transport.Port = 0;
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            host = new ModbusServerHost(ProfileFactory.CreateDevices(profile), CreateOptions(profile.Transport));
            StartResult start = host.Start();
            if (!start.Success) return "start failed: " + start.Error;
            int port = host.ListeningPort;
            using var client = new System.Net.Sockets.TcpClient();
            client.Connect(System.Net.IPAddress.Loopback, port);
            using NetworkStream stream = client.GetStream();
            stream.ReadTimeout = 2000;
            stream.Write(Mbap.Encode(0x42, 1, [3, 0, 0, 0, 2]));
            byte[] reply = new byte[13];
            int offset = 0;
            while (offset < reply.Length)
            {
                int read = stream.Read(reply, offset, reply.Length - offset);
                if (read <= 0) break;
                offset += read;
            }
            ServerStatistics stats = host.GetStatistics();
            host.StopAsync().GetAwaiter().GetResult();
            return $"port={port} reply={Convert.ToHexString(reply)} requests={stats.Requests} responses={stats.Responses}";
        }
        catch (Exception ex)
        {
            return "roundtrip failed: " + ex.Message;
        }
        finally
        {
            profile.Transport.Port = originalPort;
        }
    }

    private void SetHint(string message) => lblHint.Text = message;

    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (closing) return;
        e.Cancel = true;
        if (!ConfirmReplacement()) return;
        closing = true;
        Enabled = false;
        refreshTimer.Stop();
        drainTimer.Stop();
        try
        {
            if (host is not null)
            {
                var old = host;
                host = null;
                await old.DisposeAsync();
            }
        }
        finally
        {
            Close();
        }
    }
}
