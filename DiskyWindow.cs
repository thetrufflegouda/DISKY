using System.Media;
using System.Runtime.InteropServices;

namespace Disky;

internal sealed class DiskyWindow : Form, IMessageFilter
{
    private const int NonClientCalcSize = 0x0083;
    internal const int NonClientHitTest = 0x0084;
    private const int NonClientActivate = 0x0086;
    private const int NonClientDoubleClick = 0x00A3;
    private const int SystemCommand = 0x0112;
    private const int SystemMaximize = 0xF030;
    private readonly SensorCatalog catalog = new();
    private readonly SensorLog sensorLog = new();
    private readonly System.Windows.Forms.Timer? studyLogTimer;
    private readonly ReportNavigation navigation;
    private readonly InstrumentKey speaker = new("Button sounds", KeyFace.Speaker);
    private readonly GlassDisplay display;
    private readonly FaceplateArt faceplate = new();
    private readonly SoundPlayer detent;
    private readonly Stream soundAsset;
    private readonly InstrumentKey[] commands;
    private readonly (InstrumentKey Key, ValueMode Mode)[] valueKeys;
    private readonly (InstrumentKey Key, Filter Filter)[] lamps;
    private readonly ToolTip hints = new() { InitialDelay = 625 };
    private MountedFaceplate? mounted;
    private string sensorWarning = "";
    private string accessNotice = "";
    private bool layingOut;
    private bool soundAvailable;
    private int remainingWheelDelta;

    public DiskyWindow(PreferenceStore store, bool study = false)
    {
        navigation = new(catalog, store, ToggleSensorLog);
        if (study)
        {
            studyLogTimer = new() { Interval = 2200 };
            studyLogTimer.Tick += (_, _) => RecordSensors();
        }
        Text = "DISKY";
        using var icon = typeof(DiskyWindow).Assembly.GetManifestResourceStream("Disky.Assets.disky.ico");
        if (icon is not null)
            Icon = new Icon(icon);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(25, 24, 22);
        display = new(speaker);
        speaker.SetMuted(navigation.Muted);
        display.EntryClicked += row =>
        {
            navigation.SelectVisible(row, display.Capacity);
            RefreshControls();
        };
        display.SensorDropped += (group, from, to) =>
        {
            navigation.DropSensor(group, from, to);
            RefreshPage();
        };
        display.CapacityUnitClicked += id =>
        {
            navigation.ToggleCapacityUnit(id);
            RefreshPage();
        };
        display.DragPageRequested += (group, step) => PageDuringDrag(group, step);
        display.PagerClicked += (_, _) => Activate(PanelAction.Down);
        display.MixNameChanged += name =>
        {
            navigation.UpdateMixName(name);
            RefreshPage();
        };
        speaker.Click += (_, _) => Activate(PanelAction.Sound);
        hints.SetToolTip(speaker, navigation.Muted ? "Unmute button sounds" : "Mute button sounds");

        soundAsset = typeof(DiskyWindow).Assembly.GetManifestResourceStream("Disky.Assets.detent.wav")
            ?? throw new InvalidOperationException("The button click sound is missing.");
        detent = new SoundPlayer(soundAsset);
        try
        {
            detent.Load();
            soundAvailable = true;
        }
        catch (InvalidOperationException error) { System.Diagnostics.Trace.WriteLine(error.Message); }

        var commandDeck = new (string Label, PanelAction Action, string Hint)[]
        {
            ("Reports", PanelAction.Reports, "Open report directory (R)"),
            ("▲", PanelAction.Up, "Previous entry or page (↑)"),
            ("Select", PanelAction.Select, "Select highlighted entry (Enter)"),
            ("All", PanelAction.All, "Show all sensors (A)"),
            ("Menu", PanelAction.Menu, "Groups and settings (M)"),
            ("▼", PanelAction.Down, "Next entry or page (↓)"),
            ("Back", PanelAction.Back, "Back (Esc)"),
            ("Home", PanelAction.Home, "Return to your overview (Home)")
        };
        commands = commandDeck.Select((entry, index) =>
        {
            var key = new InstrumentKey(entry.Label, KeyFace.Key, faceplate, faceplate.Layout.Keys[index].Rectangle)
                { AccessibleName = entry.Hint };
            key.Detent += (_, _) => PlayDetent();
            hints.SetToolTip(key, entry.Hint);
            key.Click += (_, _) => Activate(entry.Action);
            return key;
        }).ToArray();

        var modeOrder = new[] { ValueMode.Current, ValueMode.Minimum, ValueMode.Maximum };
        valueKeys = modeOrder.Select((mode, index) =>
        {
            var meaning = mode switch
            {
                ValueMode.Minimum => "Show session minimums",
                ValueMode.Maximum => "Show session maximums",
                _ => "Show current readings"
            };
            var key = new InstrumentKey(mode.Caption(), KeyFace.ValueMode, faceplate, modeSlot: index)
                { AccessibleName = meaning };
            key.Detent += (_, _) => PlayDetent();
            key.Click += (_, _) =>
            {
                navigation.SetMode(mode);
                RefreshPage();
            };
            hints.SetToolTip(key, meaning);
            return (key, mode);
        }).ToArray();

        lamps = SensorCatalog.Devices.Zip(SensorCatalog.Measurements)
            .SelectMany(pair => new[] { pair.First, pair.Second })
            .Select((filter, index) =>
            {
                var key = new InstrumentKey(filter.Lamp, KeyFace.Lamp, faceplate, faceplate.Layout.Lamps[index].Rectangle)
                    { AccessibleName = $"Open {filter.Title} report" };
                key.Detent += (_, _) => PlayDetent();
                hints.SetToolTip(key, $"Open {filter.Title} report");
                key.Click += (_, _) =>
                {
                    navigation.Open(filter);
                    RefreshPage();
                };
                return (key, filter);
            }).ToArray();

        SuspendLayout();
        Controls.AddRange(commands);
        Controls.AddRange(valueKeys.Select(item => item.Key).Cast<Control>().ToArray());
        Controls.AddRange(lamps.Select(item => item.Key).Cast<Control>().ToArray());
        Controls.Add(display);
        display.CapacityChanged += (_, _) =>
        {
            if (!layingOut)
                RefreshPage();
        };
        ClientSize = InstrumentSize.AtDpi(DeviceDpi);
        ApplyMinimumSize(DeviceDpi);
        ResumeLayout();
        Arrange();
        Application.AddMessageFilter(this);
    }

    public void SetLimitedAccess(bool limited)
    {
        accessNotice = limited ? "Limited access" : "";
        RefreshPage();
    }

    public void ApplySections(IReadOnlyList<Section> sections)
    {
        sensorWarning = "";
        catalog.Update(sections);
        navigation.InitializeHome();
        RecordSensors();
        RefreshPage();
    }

    private void ToggleSensorLog()
    {
        if (sensorLog.Active)
        {
            StopSensorLog();
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Save DISKY sensor log",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = "csv",
            AddExtension = true,
            OverwritePrompt = true,
            RestoreDirectory = true,
            FileName = $"DISKY-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            StartSensorLog(dialog.FileName);
    }

    internal void StartSensorLog(string path)
    {
        try
        {
            sensorLog.Start(path);
            studyLogTimer?.Start();
            navigation.SetLogStatus(true, "Logging sensors");
            RecordSensors();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            navigation.SetLogStatus(false, "Log could not start");
        }
        RefreshPage();
    }

    internal void StopSensorLog()
    {
        FinishSensorLog("Log saved");
        RefreshPage();
    }

    private void RecordSensors()
    {
        try
        {
            sensorLog.Record(DateTimeOffset.UtcNow, catalog.Rows);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            FinishSensorLog("Log write failed");
            RefreshPage();
        }
    }

    private void FinishSensorLog(string status)
    {
        studyLogTimer?.Stop();
        try { sensorLog.Dispose(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            status = "Log write failed";
        }
        navigation.SetLogStatus(false, status);
    }

    public async Task Poll(CancellationToken stop)
    {
        try
        {
            using var reader = new SensorReader();
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var sections = DashboardData.Build(reader.Sample());
                    await this.InvokeAsync(() => ApplySections(sections), stop);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.WriteLine(error.Message);
                    await this.InvokeAsync(() => ShowSensorWarning("Read failed · retrying"), stop);
                }
                await Task.Delay(2200, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            if (!stop.IsCancellationRequested)
                await this.InvokeAsync(() => ShowSensorWarning("Sensor setup failed"), stop);
        }
    }

    private void ShowSensorWarning(string value)
    {
        sensorWarning = value;
        RefreshPage();
    }

    private void Activate(PanelAction action)
    {
        navigation.Activate(action, display.Capacity);
        RefreshControls();
    }

    private void RefreshControls()
    {
        var description = navigation.Muted ? "Button sounds are muted" : "Button sounds are on";
        if (speaker.AccessibleDescription != description)
        {
            if (navigation.Muted)
                detent.Stop();
            speaker.SetMuted(navigation.Muted);
            hints.SetToolTip(speaker, navigation.Muted ? "Unmute button sounds" : "Mute button sounds");
        }
        RefreshPage();
    }

    bool IMessageFilter.PreFilterMessage(ref Message message) => HandleWheelMessage(message);

    internal bool HandleWheelMessage(Message message)
    {
        const int mouseWheelMessage = 0x020A;
        if (message.Msg != mouseWheelMessage || Control.FromChildHandle(message.HWnd)?.FindForm() != this)
            return false;

        var position = ScreenPoint(message.LParam);
        if (!display.ClientRectangle.Contains(display.PointToClient(position)))
        {
            remainingWheelDelta = 0;
            return false;
        }

        const int wheelStep = 120;
        remainingWheelDelta += unchecked((short)(message.WParam.ToInt64() >> 16));
        int steps = -remainingWheelDelta / wheelStep;
        remainingWheelDelta %= wheelStep;
        if (steps != 0)
        {
            if (display.DraggingGroup is string group)
                PageDuringDrag(group, steps);
            else
            {
                navigation.Scroll(steps, display.Capacity);
                RefreshPage();
            }
        }
        return true;
    }

    private void PageDuringDrag(string group, int steps)
    {
        navigation.PageDuringDrag(group, steps, display.Capacity);
        RefreshPage();
    }

    private void PlayDetent()
    {
        if (navigation.Muted || !soundAvailable)
            return;
        try { detent.Play(); }
        catch (InvalidOperationException error) { System.Diagnostics.Trace.WriteLine(error.Message); }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (display.TypingMixName)
        {
            if (keyData == Keys.Enter)
            {
                navigation.ConfirmMixName();
                RefreshPage();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                Activate(PanelAction.Back);
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }
        PanelAction? command = keyData switch
        {
            Keys.Up => PanelAction.Up, Keys.Down => PanelAction.Down, Keys.Enter => PanelAction.Select,
            Keys.Escape => PanelAction.Back, Keys.Home => PanelAction.Home, Keys.R => PanelAction.Reports,
            Keys.A => PanelAction.All, Keys.M => PanelAction.Menu, _ => null
        };
        if (command is null)
            return base.ProcessCmdKey(ref message, keyData);
        commands.First(key => key.Text == command.Value switch
        {
            PanelAction.Up => "▲", PanelAction.Down => "▼", _ => command.Value.ToString()
        }).PerformClick();
        return true;
    }

    private void ApplyMinimumSize(int dpi)
    {
        MinimumSize = InstrumentSize.AtDpi(dpi);
    }

    protected override Size SizeFromClientSize(Size clientSize) => clientSize;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        const int nonClientRenderingPolicy = 2;
        const int renderingDisabled = 1;
        DwmSetWindowAttribute(Handle, nonClientRenderingPolicy, renderingDisabled, sizeof(int));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            const int borderColor = 34;
            const int noBorder = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(Handle, borderColor, noBorder, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    protected override CreateParams CreateParams
    {
        get
        {
            const int resizeFrame = 0x00040000;
            const int systemMenu = 0x00080000;
            const int minimizeBox = 0x00020000;
            var parameters = base.CreateParams;
            parameters.Style |= resizeFrame | systemMenu | minimizeBox;
            return parameters;
        }
    }

    protected override void SetClientSizeCore(int width, int height)
    {
        if (!MinimumSize.IsEmpty && WindowState == FormWindowState.Normal)
        {
            var minimum = InstrumentSize.AtDpi(DeviceDpi);
            width = Math.Max(width, minimum.Width);
            height = Math.Max(height, minimum.Height);
        }
        Size = new Size(width, height);
        if (WindowState == FormWindowState.Normal)
            UpdateBounds(Left, Top, Width, Height, Width, Height);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMinimumSize(e.DeviceDpiNew);
        if (commands is not null && lamps is not null && valueKeys is not null)
            Arrange();
    }

    protected override void WndProc(ref Message message)
    {
        // Keep the native move and resize behavior while making the entire window client area.
        if (message.Msg == NonClientCalcSize)
        {
            message.Result = 0;
            return;
        }
        if (message.Msg == NonClientDoubleClick ||
            (message.Msg == SystemCommand && ((int)message.WParam & 0xFFF0) == SystemMaximize))
        {
            message.Result = 0;
            return;
        }
        // Let the focus change proceed without repainting a system frame.
        if (message.Msg == NonClientActivate && WindowState == FormWindowState.Normal)
            message.LParam = -1;

        if (message.Msg == NonClientHitTest && mounted is not null && WindowState == FormWindowState.Normal)
        {
            message.Result = (nint)HitFaceplate(PointToClient(ScreenPoint(message.LParam)), mounted.Frame);
            return;
        }

        base.WndProc(ref message);
        if (message.Msg == InstrumentSize.ResizeMessage && WindowState == FormWindowState.Normal &&
            InstrumentSize.KeepAspect(message.LParam, (int)message.WParam, Size, ClientSize, InstrumentSize.AtDpi(DeviceDpi)))
            message.Result = 1;
    }

    private WindowHit HitFaceplate(Point point, Rectangle frame)
    {
        if (Region?.IsVisible(point) != true)
            return WindowHit.Nowhere;
        if (GetChildAtPoint(point, GetChildAtPointSkip.Invisible) is not null)
            return WindowHit.Client;

        int grip = Math.Max(8, 12 * DeviceDpi / 96);
        int corner = Math.Max(grip * 2, frame.Width * 4 / 100);
        int left = point.X - frame.Left;
        int right = frame.Right - point.X;
        int top = point.Y - frame.Top;
        int bottom = frame.Bottom - point.Y;
        if (top < corner)
        {
            if (left < corner) return WindowHit.TopLeft;
            if (right < corner) return WindowHit.TopRight;
        }
        if (bottom < corner)
        {
            if (left < corner) return WindowHit.BottomLeft;
            if (right < corner) return WindowHit.BottomRight;
        }
        if (top < grip) return WindowHit.Top;
        if (bottom < grip) return WindowHit.Bottom;
        if (left < grip) return WindowHit.Left;
        if (right < grip) return WindowHit.Right;
        return WindowHit.Caption;
    }

    private static Point ScreenPoint(nint packed) => new(unchecked((short)packed.ToInt64()),
        unchecked((short)(packed.ToInt64() >> 16)));

    internal enum WindowHit
    {
        Nowhere = 0, Client = 1, Caption = 2,
        Left = 10, Right, Top, TopLeft, TopRight, Bottom, BottomLeft, BottomRight
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (commands is not null && lamps is not null && valueKeys is not null)
            Arrange();
    }

    private void Arrange()
    {
        if (Disposing || IsDisposed || ClientSize.Width < 230 || ClientSize.Height < 330)
            return;
        layingOut = true;
        float scale = DeviceDpi / 96f;
        var mount = new MountedFaceplate(faceplate, ClientSize);
        bool outlineChanged = mounted?.Frame != mount.Frame;
        mounted = mount;
        if (outlineChanged)
            Region = mount.CreateRegion();
        for (int index = 0; index < lamps.Length; index++)
        {
            var key = lamps[index].Key;
            key.SetScale(scale);
            key.Bounds = mount.Place(faceplate.Layout.Lamps[index]);
        }
        for (int index = 0; index < commands.Length; index++)
        {
            commands[index].SetScale(scale);
            commands[index].Bounds = mount.Place(faceplate.Layout.Keys[index]);
        }

        for (int index = 0; index < valueKeys.Length; index++)
        {
            valueKeys[index].Key.SetScale(scale);
            valueKeys[index].Key.Bounds = mount.Place(faceplate.Layout.Modes[index]);
        }

        display.SetScale(scale);
        display.Bounds = mount.Place(faceplate.Layout.Glass);
        display.SetBacking(mount.DrawGlass);
        layingOut = false;
        Invalidate();
        RefreshPage();
    }

    private void RefreshPage()
    {
        if (display is null || lamps is null || valueKeys is null || layingOut)
            return;
        var page = navigation.Present(display.Capacity, sensorWarning.Length == 0 && catalog.HasSample ? accessNotice : sensorWarning);
        display.ShowPage(page);
        Signal visible = page.Lines.Aggregate(Signal.None, (current, line) => current | line.Lamps);
        foreach (var (key, filter) in lamps)
            key.SetIlluminated(visible.HasFlag(filter.Signal));
        foreach (var (key, mode) in valueKeys)
        {
            bool active = mode == navigation.Mode;
            key.SetIlluminated(active);
            key.AccessibleDescription = active ? "Selected" : "";
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        mounted?.Draw(e.Graphics);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (sensorLog.Active)
                FinishSensorLog("Log saved");
            studyLogTimer?.Dispose();
            Application.RemoveMessageFilter(this);
            hints.Dispose();
            detent.Dispose();
            soundAsset.Dispose();
            faceplate.Dispose();
        }
        base.Dispose(disposing);
    }
}
