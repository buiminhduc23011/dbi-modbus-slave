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
    private readonly ToolStripButton btnSettings = new("Connection…") { DisplayStyle = ToolStripItemDisplayStyle.Text };
    private readonly ToolStripButton btnNewWindow = new("New window") { DisplayStyle = ToolStripItemDisplayStyle.Text };
    private readonly ToolStripMenuItem menuStart = new("&Start") { ShortcutKeys = Keys.F5 };
    private readonly ToolStripMenuItem menuStop = new("S&top") { ShortcutKeys = Keys.Shift | Keys.F5 };
    private readonly ToolStripMenuItem menuPause = new("&Pause refresh") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuAutoStart = new("Start server when opening a workspace") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuListenOnly = new("&Listen only") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuAddressBase = new("Address &base 1 (PLC)") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuSixDigit = new("&6-digit addresses (PLC prefixes)") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuAddressInCell = new("Show &address in value cell") { CheckOnClick = true };
    private readonly ToolStripMenuItem menuHideNames = new("&Hide alias/name column") { CheckOnClick = true };
    private readonly ToolStripMenuItem recentMenu = new("Recent &profiles");
    private readonly ToolStripMenuItem recentWorkspaceMenu = new("Recent &workspaces");
    private readonly ToolStripMenuItem windowMenu = new("&Window");

    private readonly TrafficPanel traffic = new();
    private readonly StatisticsPanel statistics = new();
    private readonly LogPanel log = new();
    private TrafficWindow? trafficWindow;

    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer drainTimer = new() { Interval = 200 };
    private readonly ConcurrentQueue<TrafficRecord> pendingTraffic = new();

    private DeviceProfile profile = Samples.CreateBlank("Untitled");
    private string? profilePath;
    private string? workspacePath;
    private List<SlaveDevice> devices = [];
    private ModbusServerHost? host;
    private MdiClient? mdiClient;
    private bool pauseRefresh;
    private bool closing;
    private bool updatingListenOnly;
    private bool updatingAutoStart;
    private GridFormat defaultFormat = GridFormat.Auto;
    private Font dataFont = new("Segoe UI", 9f);

    private sealed record DeviceChoice(SlaveDevice Device)
    {
        public override string ToString() => $"Unit {Device.UnitId}: {Device.Name}";
    }

    private readonly bool smoke;
    private readonly WorkspaceChanges changes = new();

    internal IReadOnlyList<SlaveDevice> Devices => devices;
    internal bool AddressBaseOne => menuAddressBase.Checked;
    internal bool SixDigitAddresses => menuSixDigit.Checked;
    internal bool AddressInCellMode => menuAddressInCell.Checked;
    internal bool HideNameColumns => menuHideNames.Checked;
    internal Font DataFont => dataFont;
    internal GridFormat DefaultFormat => defaultFormat;
    internal bool IsClosing => closing;
    internal UnitStatistics UnitStatistics(int unitId) => host?.GetUnitStatistics((byte)Math.Clamp(unitId, 0, 255))
        ?? new UnitStatistics(0, 0);

    private void OnDataChanged(DataChange change) => changes.MarkChanged();

    private bool ConfirmReplacement()
    {
        foreach (var window in MdiChildren.OfType<DataWindow>()) window.CommitEdit();
        return changes.CanReplace(smoke, AskWorkspaceChoice, () => SaveWorkspace(false));
    }

    private WorkspaceChoice AskWorkspaceChoice()
    {
        var save = new TaskDialogButton("Save");
        var discard = new TaskDialogButton("Don't Save");
        var selected = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = "Unsaved workspace changes",
            Heading = "Save changes to the workspace before continuing?",
            Buttons = { save, discard, TaskDialogButton.Cancel },
            AllowCancel = true
        });
        return selected == save ? WorkspaceChoice.Save :
            selected == discard ? WorkspaceChoice.Discard : WorkspaceChoice.Cancel;
    }

    internal MainForm(bool smoke = false)
    {
        Text = AppInfo.ProductName + " " + AppInfo.VersionLabel;
        this.smoke = smoke;
        Icon = ProductIcon;
        IsMdiContainer = true;
        WindowState = FormWindowState.Maximized;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1024, 700);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildMenuToolbarAndStatus();
        BuildLayout();

        traffic.Status += SetHint;
        log.Append("DBI Modbus Slave started.");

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
        file.DropDownItems.Add(new ToolStripMenuItem("&New window", null, (_, _) => OpenNewWindow()) { ShortcutKeys = Keys.Control | Keys.N });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("New &workspace", null, (_, _) => _ = NewWorkspaceAsync()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.N });
        file.DropDownItems.Add(new ToolStripMenuItem("&Open workspace…", null, (_, _) => _ = OpenWorkspaceAsync()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("&Save workspace", null, (_, _) => SaveWorkspace(false)) { ShortcutKeys = Keys.Control | Keys.S });
        file.DropDownItems.Add(new ToolStripMenuItem("Save workspace &as…", null, (_, _) => SaveWorkspace(true)) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.S });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Open &profile…", null, (_, _) => _ = OpenProfileAsync()) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("Save profile (definitions)", null, (_, _) => SaveProfile(false)) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.S });
        file.DropDownItems.Add(recentWorkspaceMenu);
        file.DropDownItems.Add(recentMenu);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Open demo with simulation/faults", null, (_, _) => _ = LoadDemoAsync()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Import register map (CSV)…", null, (_, _) => _ = ImportRegisterMapAsync()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Export register map (CSV)…", null, (_, _) => ExportRegisterMap()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Print…", null, (_, _) => PrintActive(false)) { ShortcutKeys = Keys.Control | Keys.P });
        file.DropDownItems.Add(new ToolStripMenuItem("Print Pre&view…", null, (_, _) => PrintActive(true)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));

        var edit = new ToolStripMenuItem("&Edit");
        edit.DropDownItems.Add(new ToolStripMenuItem("&Copy", null, (_, _) => CopyActive()) { ShortcutKeys = Keys.Control | Keys.C });
        edit.DropDownItems.Add(new ToolStripMenuItem("&Paste", null, (_, _) => PasteActive()) { ShortcutKeys = Keys.Control | Keys.V });
        edit.DropDownItems.Add(new ToolStripMenuItem("Select &all", null, (_, _) => SelectAllActive()) { ShortcutKeys = Keys.Control | Keys.A });
        edit.DropDownItems.Add(new ToolStripSeparator());
        edit.DropDownItems.Add(new ToolStripMenuItem("&Find…", null, (_, _) => FindActive()) { ShortcutKeys = Keys.Control | Keys.F });

        var connection = new ToolStripMenuItem("&Connection");
        menuStart.Click += async (_, _) => await StartServerAsync();
        menuStop.Click += (_, _) => _ = StopServerAsync();
        connection.DropDownItems.Add(menuStart);
        connection.DropDownItems.Add(menuStop);
        connection.DropDownItems.Add(menuAutoStart);
        menuAutoStart.CheckedChanged += (_, _) =>
        {
            if (updatingAutoStart) return;
            profile.Transport.AutoStart = menuAutoStart.Checked;
            changes.MarkChanged();
            log.Append(menuAutoStart.Checked ? "Auto-start enabled." : "Auto-start disabled.");
        };
        connection.DropDownItems.Add(new ToolStripSeparator());
        connection.DropDownItems.Add(new ToolStripMenuItem("&Settings…", null, (_, _) => _ = EditSettingsAsync()) { ShortcutKeys = Keys.F3 });

        var setup = new ToolStripMenuItem("&Setup");
        setup.DropDownItems.Add(new ToolStripMenuItem("&Slave definition (window)…", null, (_, _) => EditWindowDefinition()) { ShortcutKeys = Keys.F8 });
        setup.DropDownItems.Add(new ToolStripMenuItem("De&vice definition…", null, (_, _) => _ = EditSelectedDeviceAsync()) { ShortcutKeys = Keys.Control | Keys.E });
        setup.DropDownItems.Add(new ToolStripMenuItem("&Device manager…", null, (_, _) => _ = ManageDevicesAsync()));
        setup.DropDownItems.Add(new ToolStripSeparator());
        setup.DropDownItems.Add(new ToolStripMenuItem("Si&mulation…", null, (_, _) => _ = EditSimulationAsync()));
        setup.DropDownItems.Add(new ToolStripMenuItem("&Fault rules…", null, (_, _) => _ = EditFaultsAsync()));

        var display = new ToolStripMenuItem("&Display");
        var formatMenu = new ToolStripMenuItem("&Format");
        foreach (var (value, label) in NewWindowDialog.Formats)
            formatMenu.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => SetActiveFormat(value)));
        display.DropDownItems.Add(formatMenu);
        display.DropDownItems.Add(new ToolStripMenuItem("&Font…", null, (_, _) => ChooseFont()));
        display.DropDownItems.Add(new ToolStripSeparator());
        display.DropDownItems.Add(menuAddressBase);
        menuAddressBase.CheckedChanged += (_, _) => ApplyDisplayOptions();
        display.DropDownItems.Add(menuSixDigit);
        menuSixDigit.CheckedChanged += (_, _) => ApplyDisplayOptions();
        display.DropDownItems.Add(menuAddressInCell);
        menuAddressInCell.CheckedChanged += (_, _) => ApplyDisplayOptions();
        display.DropDownItems.Add(menuHideNames);
        menuHideNames.CheckedChanged += (_, _) => ApplyDisplayOptions();
        display.DropDownItems.Add(new ToolStripSeparator());
        display.DropDownItems.Add(menuPause);
        menuPause.CheckedChanged += (_, _) => pauseRefresh = menuPause.Checked;
        display.DropDownItems.Add(new ToolStripSeparator());
        display.DropDownItems.Add(new ToolStripMenuItem("Communication &Traffic…", null, (_, _) => ShowTrafficWindow(0)));
        display.DropDownItems.Add(new ToolStripMenuItem("&Statistics…", null, (_, _) => ShowTrafficWindow(1)));
        display.DropDownItems.Add(new ToolStripMenuItem("&Log…", null, (_, _) => ShowTrafficWindow(2)));

        var functions = new ToolStripMenuItem("F&unctions");
        functions.DropDownItems.Add(new ToolStripMenuItem("&Clear traffic", null, (_, _) => traffic.ClearTraffic()));
        functions.DropDownItems.Add(new ToolStripMenuItem("&Reset statistics", null, (_, _) => ResetStatistics()));
        functions.DropDownItems.Add(menuListenOnly);
        menuListenOnly.CheckedChanged += (_, _) => _ = ToggleListenOnlyAsync();

        windowMenu.DropDownOpening += (_, _) => RebuildWindowMenu();
        BuildWindowMenu();

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("&Quick help", null, (_, _) => ShowQuickHelp()) { ShortcutKeys = Keys.F1 });
        help.DropDownItems.Add(new ToolStripMenuItem("DBI Website", null, (_, _) => AppInfo.OpenWebsite()));
        help.DropDownItems.Add(new ToolStripMenuItem("About " + AppInfo.ProductName, null, (_, _) => AboutDialog.Show(this)));

        menu.Items.AddRange([file, edit, connection, setup, display, functions, windowMenu, help]);
        MainMenuStrip = menu;
        RebuildRecentMenu();

        toolbar.GripStyle = ToolStripGripStyle.Hidden;
        toolbar.Padding = new Padding(4, 2, 4, 2);
        btnStart.Click += async (_, _) => await StartServerAsync();
        btnStop.Click += (_, _) => _ = StopServerAsync();
        btnSettings.Click += (_, _) => _ = EditSettingsAsync();
        btnNewWindow.Click += (_, _) => OpenNewWindow();
        toolbar.Items.AddRange([btnStart, btnStop, btnSettings, new ToolStripSeparator(), btnNewWindow,
            new ToolStripButton("Definition (F8)", null, (_, _) => EditWindowDefinition()) { DisplayStyle = ToolStripItemDisplayStyle.Text },
            new ToolStripButton("Print", null, (_, _) => PrintActive(false)) { DisplayStyle = ToolStripItemDisplayStyle.Text },
            new ToolStripSeparator(),
            new ToolStripButton("Traffic", null, (_, _) => ShowTrafficWindow(0)) { DisplayStyle = ToolStripItemDisplayStyle.Text },
            new ToolStripSeparator()]);
        toolbar.Items.Add(new ToolStripLabel("F5 start/stop · F3 connection · F8 slave definition · Ctrl+E device · Ctrl+N new window"));

        lblFooter.IsLink = true;
        lblFooter.Click += (_, _) => AppInfo.OpenWebsite();
        status.Items.AddRange([lblState, lblEndpoint, lblClients, lblRate, lblExceptions, lblHint, lblFooter]);
    }

    private void BuildWindowMenu()
    {
        windowMenu.DropDownItems.Clear();
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("&Cascade", null, (_, _) => LayoutMdi(MdiLayout.Cascade)));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("Tile &horizontal", null, (_, _) => LayoutMdi(MdiLayout.TileHorizontal)));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("Tile &vertical", null, (_, _) => LayoutMdi(MdiLayout.TileVertical)));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem("Close &all", null, (_, _) => CloseAllWindows()));
        windowMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var window in MdiChildren.OfType<DataWindow>().OrderBy(item => item.Text))
        {
            var item = new ToolStripMenuItem(window.Text, null, (_, _) => window.Activate())
            {
                Checked = ActiveMdiChild == window
            };
            windowMenu.DropDownItems.Add(item);
        }
    }

    private void RebuildWindowMenu() => BuildWindowMenu();

    private void BuildLayout()
    {
        Controls.Add(status);
        Controls.Add(toolbar);
        Controls.Add(menu);

        mdiClient = Controls.OfType<MdiClient>().FirstOrDefault();
        if (mdiClient is not null)
        {
            mdiClient.Dock = DockStyle.None;
            mdiClient.BackColor = SystemColors.AppWorkspace;
        }
        Resize += (_, _) => LayoutMdiClient();
        Layout += (_, _) => LayoutMdiClient();
    }

    private void LayoutMdiClient()
    {
        if (mdiClient is null) return;
        Rectangle work = Screen.FromControl(this).WorkingArea;
        int top = toolbar.Visible ? toolbar.Bottom : menu.Bottom;
        int right = Math.Min(ClientSize.Width, work.Width);
        int bottom = Math.Min(status.Top, work.Height);
        mdiClient.Bounds = new Rectangle(0, top, Math.Max(0, right), Math.Max(0, bottom - top));
        ConstrainMdiChildren();
    }

    private void ConstrainMdiChildren()
    {
        if (mdiClient is null) return;
        Size max = MdiLimit();
        if (max.Width <= 0 || max.Height <= 0) return;
        foreach (Form child in MdiChildren)
        {
            if (child.WindowState != FormWindowState.Normal) continue;
            int width = Math.Min(child.Width, Math.Max(child.MinimumSize.Width, max.Width - 8));
            int height = Math.Min(child.Height, Math.Max(child.MinimumSize.Height, max.Height - 8));
            bool resized = child.Width != width || child.Height != height;
            if (resized) child.Size = new Size(width, height);
            int x = Math.Clamp(child.Left, 0, Math.Max(0, max.Width - child.Width));
            int y = Math.Clamp(child.Top, 0, Math.Max(0, max.Height - child.Height));
            if (child.Left != x || child.Top != y) child.Location = new Point(x, y);
            if (resized && child is DataWindow dataWindow) dataWindow.ScheduleColumnLayout();
        }
    }

    private Size MdiLimit()
    {
        return mdiClient?.ClientSize ?? Size.Empty;
    }

    private void FitWindowToMdi(Form window)
    {
        Size max = MdiLimit();
        if (max.Width <= 0 || max.Height <= 0) return;
        int width = Math.Min(window.Width, Math.Max(window.MinimumSize.Width, max.Width - 24));
        int height = Math.Min(window.Height, Math.Max(window.MinimumSize.Height, max.Height - 24));
        window.Size = new Size(width, height);
        window.Location = new Point(Math.Max(0, (max.Width - width) / 2), Math.Max(0, (max.Height - height) / 2));
        if (window is DataWindow dataWindow) dataWindow.ScheduleColumnLayout();
    }

    private void ShowTrafficWindow(int tab)
    {
        if (trafficWindow is null || trafficWindow.IsDisposed)
            trafficWindow = new TrafficWindow(this, traffic, statistics, log);
        trafficWindow.SelectTab(tab);
        trafficWindow.Show();
        FitWindowToMdi(trafficWindow);
        BeginInvoke(new Action(() =>
        {
            FitWindowToMdi(trafficWindow);
            ConstrainMdiChildren();
        }));
        trafficWindow.Activate();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LayoutMdiClient();
        if (MdiChildren.Length > 0) LayoutMdi(MdiLayout.Cascade);
    }

    private async Task LoadInitialProfileAsync()
    {
        try
        {
            DeviceProfile initial = Samples.CreateBlank("Untitled");
            if (smoke) initial.Transport.Port = 0;
            await ApplyProfileAsync(initial, null, restart: false);
            SetHint("New blank workspace created.");
            if (profile.Transport.AutoStart) await StartServerAsync(quiet: smoke);
        }
        catch (Exception ex)
        {
            await ApplyProfileAsync(Samples.CreateBlank("Untitled"), null, restart: false);
            if (!smoke)
                MessageBox.Show(this, "The default profile could not be loaded: " + ex.Message, "DBI Modbus Slave",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task<bool> ApplyProfileAsync(DeviceProfile next, string? path, bool restart, bool replace = false,
        WorkspaceDocument? workspace = null)
    {
        IReadOnlyList<SlaveDevice> created;
        ServerOptions options;
        try
        {
            // Validate and build the replacement before touching the running profile.
            created = ProfileFactory.CreateDevices(next);
            if (workspace is not null) WorkspaceFile.ApplyData(workspace, created);
            options = DBI.ModbusSlave.Serial.SerialPortLine.CreateOptions(next.Transport);
        }
        catch (Exception ex) when (ex is ProfileValidationException or ArgumentException or NotSupportedException or IOException)
        {
            if (!smoke) MessageBox.Show(this, ex.Message, "DBI Modbus Slave", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        if (replace && !ConfirmReplacement()) return false;
        List<WorkspaceWindow> windows = workspace?.Windows is { Count: > 0 } ? [.. workspace.Windows] : CaptureWindows();
        bool wasRunning = host?.State == ServerState.Running;
        foreach (var window in MdiChildren.OfType<DataWindow>().ToArray()) window.Close();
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
        if (replace) changes.MarkSaved(changes.Revision);
        else if (restart) changes.MarkChanged();
        host = new ModbusServerHost(devices, options);
        host.Traffic += OnTraffic;
        host.StateChanged += OnHostStateChanged;
        UpdateTitle();
        UpdateServerUi();
        UpdateListenOnlyMenu();
        updatingAutoStart = true;
        menuAutoStart.Checked = profile.Transport.AutoStart;
        updatingAutoStart = false;
        RestoreWindows(windows);
        if (MdiChildren.OfType<DataWindow>().Count() == 0) OpenDefaultWindow();
        if (restart && wasRunning) await StartServerAsync(quiet: true);
        return true;
    }

    private List<WorkspaceWindow> CaptureWindows() =>
        MdiChildren.OfType<DataWindow>().Select(window => window.ToWorkspaceWindow()).ToList();

    private void RestoreWindows(IEnumerable<WorkspaceWindow> windows)
    {
        foreach (var window in windows)
        {
            SlaveDevice? device = devices.FirstOrDefault(item => item.UnitId == window.UnitId);
            if (device is null) continue;
            GridFormat format = Enum.TryParse<GridFormat>(window.Format, true, out var parsed) ? parsed : defaultFormat;
            OpenDataWindow(device, window.Area, window.Start, window.Quantity, format, activate: false);
            if (MdiChildren.OfType<DataWindow>().Count() >= 12) break;
        }
    }

    private void OpenDefaultWindow()
    {
        SlaveDevice? device = devices.FirstOrDefault(item => item.Enabled) ?? devices.FirstOrDefault();
        if (device is null) return;
        ModbusArea area = device.Areas.Any(block => block.Area == ModbusArea.HoldingRegisters)
            ? ModbusArea.HoldingRegisters
            : device.Areas.Select(block => block.Area).DefaultIfEmpty(ModbusArea.HoldingRegisters).Min();
        var block = device.Areas.Where(item => item.Area == area).OrderBy(item => item.Start).FirstOrDefault();
        int quantity = Math.Min(block?.Length ?? NewWindowDialog.DefaultQuantity, NewWindowDialog.DefaultQuantity);
        OpenDataWindow(device, area, block?.Start ?? 0, quantity, defaultFormat);
    }

    private void OpenNewWindow()
    {
        var active = ActiveMdiChild as DataWindow;
        var request = NewWindowDialog.Show(this, devices, active?.Device ?? devices.FirstOrDefault(),
            active?.Area ?? ModbusArea.HoldingRegisters, defaultFormat);
        if (request is not null) OpenDataWindow(request.Device, request.Area, request.Start, request.Quantity, request.Format);
    }

    private void OpenDataWindow(SlaveDevice device, ModbusArea area, int start, int quantity, GridFormat format, bool activate = true)
    {
        var existing = MdiChildren.OfType<DataWindow>().FirstOrDefault(window =>
            ReferenceEquals(window.Device, device) && window.Area == area &&
            window.StartAddress == start && window.Quantity == quantity);
        if (existing is not null)
        {
            existing.SetFormat(format);
            if (activate) existing.Activate();
            return;
        }
        var window = new DataWindow(this, device, area, start, quantity, format);
        window.Show();
        FitWindowToMdi(window);
        BeginInvoke(new Action(() =>
        {
            FitWindowToMdi(window);
            ConstrainMdiChildren();
            window.ScheduleColumnLayout();
        }));
        if (activate) window.Activate();
        BuildWindowMenu();
    }

    internal void OnDataWindowClosed(DataWindow window)
    {
        BuildWindowMenu();
        if (MdiChildren.OfType<DataWindow>().Count() == 0)
            SetHint("No data windows open. Use Ctrl+N to open one.");
    }

    internal void OnDataWindowActivated(DataWindow window) => BuildWindowMenu();

    private void CopyActive() => (ActiveMdiChild as DataWindow)?.CopySelection();
    private void PasteActive() => (ActiveMdiChild as DataWindow)?.PasteFromClipboard();
    private void SelectAllActive() => (ActiveMdiChild as DataWindow)?.SelectAll();

    private void SetActiveFormat(GridFormat value)
    {
        defaultFormat = value;
        foreach (var window in MdiChildren.OfType<DataWindow>()) window.SetFormat(value);
        SetHint($"Display format: {value}.");
    }

    private void ApplyDisplayOptions()
    {
        foreach (var window in MdiChildren.OfType<DataWindow>()) window.ApplyDisplayOptions();
        changes.MarkChanged();
    }

    private void ChooseFont()
    {
        using var dialog = new FontDialog { Font = dataFont, ShowEffects = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        dataFont = dialog.Font;
        ApplyDisplayOptions();
        SetHint($"Data font: {dataFont.Name} {dataFont.SizeInPoints:0.#} pt.");
    }

    private void PrintActive(bool preview) => (ActiveMdiChild as DataWindow)?.Print(preview);

    private void FindActive() => (ActiveMdiChild as DataWindow)?.FocusFind();

    private void EditWindowDefinition()
    {
        if (ActiveMdiChild is DataWindow window)
        {
            window.EditDefinition();
            return;
        }
        SetHint("Open or activate a data window before editing its slave definition.");
    }

    internal void OnWindowDefinitionChanged(DataWindow window)
    {
        changes.MarkChanged();
        BuildWindowMenu();
    }

    /// <summary>Re-fit a window after WinForms finishes DPI scaling and layout.</summary>
    internal void SettleWindow(Form window)
    {
        if (IsDisposed || closing) return;
        FitWindowToMdi(window);
        ConstrainMdiChildren();
        if (window is DataWindow dataWindow) dataWindow.ScheduleColumnLayout();
    }

    private void ResetStatistics()
    {
        host?.ResetStatistics();
        foreach (var window in MdiChildren.OfType<DataWindow>()) window.RefreshStatistics();
        log.Append("Statistics and counters reset.");
        SetHint("Statistics and counters reset.");
    }

    private async Task ToggleListenOnlyAsync()
    {
        if (updatingListenOnly) return;
        bool enabled = menuListenOnly.Checked;
        profile.Transport.ListenOnly = enabled;
        if (!await ApplyProfileAsync(profile, profilePath, restart: true))
        {
            profile.Transport.ListenOnly = !enabled;
            updatingListenOnly = true;
            menuListenOnly.Checked = !enabled;
            updatingListenOnly = false;
            return;
        }
        log.Append(enabled ? "Listen-only mode enabled: requests are recorded but not answered." : "Listen-only mode disabled.");
        SetHint(enabled ? "Listen-only mode: requests are recorded but not answered." : "Listen-only mode disabled.");
    }

    private void UpdateListenOnlyMenu()
    {
        updatingListenOnly = true;
        menuListenOnly.Checked = profile.Transport.ListenOnly;
        updatingListenOnly = false;
    }

    private static int AreaIndex(ModbusArea area) => area switch
    {
        ModbusArea.Coils => 0,
        ModbusArea.DiscreteInputs => 1,
        ModbusArea.HoldingRegisters => 2,
        _ => 3
    };

    private void OnRefreshTick()
    {
        if (!pauseRefresh)
        {
            foreach (var window in MdiChildren.OfType<DataWindow>())
            {
                window.RefreshValues();
                window.RefreshStatistics();
            }
        }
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

    private async Task StartServerAsync(bool quiet = false)
    {
        if (host is null) return;
        var starting = host;
        StartResult result = await Task.Run(starting.Start);
        if (host != starting || closing) return;
        if (!result.Success)
        {
            SetHint("Start failed: " + result.Error);
            log.Append("Start failed: " + result.Error);
            if (!quiet && !smoke)
                MessageBox.Show(this, "Cannot start server: " + result.Error, "DBI Modbus Slave",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        else
        {
            string endpoint = host.Options.Transport is TransportKind.Rtu or TransportKind.Ascii
                ? $"{host.Options.Transport} {profile.Transport.SerialPort}"
                : $"{ServerOptions.DisplayName(host.Options.Transport)} {host.Options.BindAddress}:{host.ListeningPort}";
            SetHint($"Listening on {endpoint}.");
            log.Append($"Server running: {endpoint}");
        }
        UpdateServerUi();
    }

    private async Task StopServerAsync()
    {
        if (host is null) return;
        await host.StopAsync();
        SetHint("Server stopped.");
        log.Append("Server stopped.");
        UpdateServerUi();
    }

    private void UpdateServerUi()
    {
        ServerState state = host?.State ?? ServerState.Stopped;
        lblState.Text = host is null
            ? "No server"
            : state switch
            {
                ServerState.Running => host.Options.ListenOnly ? "Running (listen only)" : "Running",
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
            : host.Options.Transport is TransportKind.Rtu or TransportKind.Ascii ? $"{host.Options.Transport} {profile.Transport.SerialPort}"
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
            SetHint("Demo profile with simulation and fault injection loaded.");
            if (profile.Transport.AutoStart && host?.State != ServerState.Running) await StartServerAsync(quiet: true);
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
        if (profile.Transport.AutoStart && host?.State != ServerState.Running) await StartServerAsync(quiet: true);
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
            if (!await ApplyProfileAsync(document.Profile, null, restart: true, replace: true, workspace: document)) return;
            workspacePath = path;
            RecentFiles.Add(path, "recent-workspaces");
            RebuildRecentMenu();
            UpdateTitle();
            SetHint($"Workspace opened: {path}");
            if (profile.Transport.AutoStart && host?.State != ServerState.Running) await StartServerAsync(quiet: true);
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
        foreach (var window in MdiChildren.OfType<DataWindow>()) window.CommitEdit();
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
            long capturedRevision = changes.Revision;
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, unit, area, CaptureWindows()));
            changes.MarkSaved(capturedRevision);
            workspacePath = path;
            RecentFiles.Add(path, "recent-workspaces");
            RebuildRecentMenu();
            UpdateTitle();
            SetHint($"Workspace saved: {path} (atomic write with .bak backup).");
            log.Append("Workspace saved: " + path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProfileValidationException)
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
            if (profile.Transport.AutoStart && host?.State != ServerState.Running) await StartServerAsync(quiet: true);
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
        log.Append("Connection settings applied.");
    }

    private async Task ManageDevicesAsync()
    {
        using var dialog = new DeviceManagerDialog(profile);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result is null) return;
        await ApplyProfileAsync(dialog.Result, profilePath, restart: true);
        SetHint("Device list updated.");
        log.Append("Device list updated.");
    }

    private SlaveDevice? ActiveDevice() => (ActiveMdiChild as DataWindow)?.Device;

    /// <summary>
    /// Device commands use the active data window's unit. When no window is open and
    /// more than one unit exists, ask which device the command applies to.
    /// </summary>
    private SlaveDevice? PickDevice()
    {
        if (ActiveDevice() is { } active) return active;
        if (devices.Count == 0)
        {
            SetHint("No devices are defined.");
            return null;
        }
        if (devices.Count == 1) return devices[0];

        using var dialog = new DialogLayout("Select device");
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        foreach (var device in devices.OrderBy(item => item.UnitId)) combo.Items.Add(new DeviceChoice(device));
        combo.SelectedIndex = 0;
        dialog.Row("Device", combo);
        SlaveDevice? result = null;
        dialog.AcceptButton = dialog.Button("Select", () =>
        {
            if (combo.SelectedItem is DeviceChoice choice) result = choice.Device;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        });
        dialog.Button("Cancel", () =>
        {
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        });
        dialog.ShowDialog(this);
        return result;
    }

    private async Task EditSelectedDeviceAsync()
    {
        SlaveDevice? device = PickDevice();
        if (device is null) return;
        ProfileDevice? existing = profile.Devices.FirstOrDefault(item => item.UnitId == device.UnitId);
        if (existing is null) return;
        var edit = DeviceEditDialog.Show(this, profile, existing, isNew: false);
        if (edit is null) return;
        DeviceProfile draft = ProfileJson.Load(ProfileJson.Save(profile));
        int index = draft.Devices.FindIndex(item => item.UnitId == device.UnitId);
        if (index < 0) return;
        draft.Devices[index] = edit;
        if (!await ApplyProfileAsync(draft, profilePath, restart: true)) return;
        SetHint($"Definition updated for unit {edit.UnitId}.");
        log.Append($"Definition updated for unit {edit.UnitId}.");
    }

    private async Task EditSimulationAsync()
    {
        SlaveDevice? device = PickDevice();
        if (device is null) return;
        var draft = SimulationEditor.Show(this, profile, device.UnitId);
        if (draft is null) return;
        if (!await ApplyProfileAsync(draft, profilePath, restart: true)) return;
        SetHint($"Simulation rules updated for unit {device.UnitId}.");
        log.Append("Simulation rules updated for unit " + device.UnitId + ".");
    }

    private async Task EditFaultsAsync()
    {
        SlaveDevice? device = PickDevice();
        if (device is null) return;
        var draft = FaultEditor.Show(this, profile, device.UnitId);
        if (draft is null) return;
        if (!await ApplyProfileAsync(draft, profilePath, restart: true)) return;
        SetHint($"Fault rules updated for unit {device.UnitId}.");
        log.Append("Fault rules updated for unit " + device.UnitId + ".");
    }

    private async Task ImportRegisterMapAsync()
    {
        SlaveDevice? device = PickDevice();
        if (device is null) return;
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
            int unit = device.UnitId;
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
        SlaveDevice? device = PickDevice();
        if (device is null) return;
        ProfileDevice? target = profile.Devices.FirstOrDefault(item => item.UnitId == device.UnitId);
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
        if (ActiveMdiChild is DataWindow window && window.Device is not null)
            return (window.Device.UnitId, window.Area);
        return (devices.FirstOrDefault()?.UnitId ?? 0, ModbusArea.HoldingRegisters);
    }

    private void CloseAllWindows()
    {
        foreach (var window in MdiChildren.OfType<DataWindow>().ToArray()) window.Close();
        BuildWindowMenu();
    }

    private void ShowQuickHelp()
    {
        MessageBox.Show(this,
            "DBI Modbus Slave\n\n" +
            "1. Connection → Start (F5) starts the server.\n" +
            "2. Ctrl+N opens a data window; F8 edits its slave definition.\n" +
            "3. Ctrl+E edits the full device definition (areas, values, simulation, faults).\n" +
            "4. Edit cells directly; values are served to the master immediately.\n" +
            "5. Display → Communication Traffic opens traffic/statistics/log in a separate window.\n" +
            "6. Display changes the format, font, PLC base, 6-digit addresses and alias column.\n" +
            "7. File → Print or Print preview prints the active window.\n" +
            "8. Functions → Listen only records requests without answering.",
            "Quick help", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    internal string SmokeSummary() =>
        $"title='{Text}'; devices={devices.Count}; windows={MdiChildren.OfType<DataWindow>().Count()}; host={host?.State.ToString() ?? "none"}; profile={profile.Name}";

    internal string SmokeWorkspace()
    {
        if (profile.Devices.Single().Values.Count != 0 || MdiChildren.OfType<DataWindow>().Single().Quantity != 10)
            throw new InvalidOperationException("Expected a blank workspace with 10 visible registers.");
        changes.MarkChanged();
        if (!ConfirmReplacement()) throw new InvalidOperationException("Smoke workspace guard failed.");
        string path = Path.Combine(Path.GetTempPath(), "dbi-modbus-slave-smoke-" + Guid.NewGuid().ToString("N") + ".dbislave");
        try
        {
            var (unit, area) = CaptureSelection();
            WorkspaceFile.Save(path, WorkspaceFile.Capture(profile, devices, unit, area, CaptureWindows()));
            WorkspaceDocument document = WorkspaceFile.Load(path);
            return $"workspaceBytes={new FileInfo(path).Length}; selection={document.Selection?.UnitId}/{document.Selection?.Area}; devices={document.Devices.Count}; windows={document.Windows.Count}";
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
            host = new ModbusServerHost(ProfileFactory.CreateDevices(profile), DBI.ModbusSlave.Serial.SerialPortLine.CreateOptions(profile.Transport));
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
            host.StopAsync().GetAwaiter().GetResult();
            ServerStatistics stats = host.GetStatistics();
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
