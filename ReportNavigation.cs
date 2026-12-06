namespace Disky;

internal enum ViewKind { Report, Directory, Settings, ChooseHome, GroupActions, ConfirmDelete, NameMix, EditMix, ReorderMix }
internal enum PanelAction { Reports, Up, Select, All, Menu, Down, Back, Home, Sound }

internal sealed class ReportNavigation
{
    private sealed class View(ViewKind kind, Report? report = null)
    {
        public ViewKind Kind { get; } = kind;
        public Report? Report { get; } = report;
        public int Position { get; set; }
        public int? PickedRow { get; set; }
    }

    private sealed record Choice(ScreenLine Line, Action Action);

    private readonly SensorCatalog catalog;
    private readonly PreferenceStore store;
    private readonly Action toggleLog;
    private readonly List<View> history = [];
    private readonly HashSet<string> capacityInMegabytes = [];
    private View current = new(ViewKind.Report);
    private Mix? editing;
    private string notice = "";
    private bool logging;
    public Preferences Preferences { get; }
    public bool Muted => Preferences.Muted;
    public ValueMode Mode { get; private set; }

    public void SetMode(ValueMode mode) => Mode = mode;

    public void ToggleCapacityUnit(string sensorId)
    {
        if (!capacityInMegabytes.Remove(sensorId))
            capacityInMegabytes.Add(sensorId);
    }

    public void UpdateMixName(string text)
    {
        if (current.Kind == ViewKind.NameMix && editing is not null)
        {
            editing = editing with { Title = text };
            notice = "";
        }
    }

    public void ConfirmMixName()
    {
        if (current.Kind != ViewKind.NameMix || editing is not Mix mix)
            return;
        var title = mix.Title.Trim();
        if (title.Length == 0)
        {
            notice = "Enter a group name";
            return;
        }
        if (Preferences.Mixes.Any(entry => entry.Title.Equals(title, StringComparison.OrdinalIgnoreCase)))
        {
            notice = "Name already used";
            return;
        }
        editing = mix with { Title = title };
        notice = "";
        current = new(ViewKind.EditMix);
    }

    public ReportNavigation(SensorCatalog catalog, PreferenceStore store, Action toggleLog)
    {
        this.catalog = catalog;
        this.store = store;
        this.toggleLog = toggleLog;
        Preferences = store.Load();
    }

    public void SetLogStatus(bool active, string message)
    {
        logging = active;
        notice = message;
    }

    public void InitializeHome()
    {
        if (Preferences.Mixes.Count != 0)
            return;
        var groups = catalog.DefaultMix();
        if (groups.Sensors.Count == 0)
            return;
        Preferences.Mixes.Add(groups);
        Preferences.Home = groups.Id;
        if (!store.Save(Preferences))
            notice = "Settings could not be saved";
    }

    public void Open(Filter filter) => Open(new Report(filter.Id, filter.Title, filter));

    public void Activate(PanelAction action, int capacity)
    {
        notice = "";
        switch (action)
        {
            case PanelAction.Reports:
                Navigate(ViewKind.Directory);
                break;
            case PanelAction.Menu:
                Navigate(ViewKind.Settings);
                break;
            case PanelAction.Back:
                if (current.PickedRow is int picked)
                {
                    current.Position = picked;
                    current.PickedRow = null;
                    break;
                }
                if (current.Kind is ViewKind.NameMix or ViewKind.EditMix)
                    editing = null;
                if (history.Count > 0)
                {
                    current = history[^1];
                    history.RemoveAt(history.Count - 1);
                }
                else
                    GoHome();
                break;
            case PanelAction.Home:
                GoHome();
                break;
            case PanelAction.All:
                Open(SensorCatalog.All);
                break;
            case PanelAction.Up:
            case PanelAction.Down:
                Step(action == PanelAction.Up ? -1 : 1, capacity);
                break;
            case PanelAction.Select:
                if (current.Kind == ViewKind.ReorderMix)
                    SelectReorderRow();
                else if (current.Kind == ViewKind.Report)
                {
                    if (current.Report is null && Preferences.Mixes.FirstOrDefault(mix => mix.Id == Home().Id) is Mix home)
                        StartEdit(home);
                }
                else
                {
                    var choices = Choices();
                    if (current.Position < choices.Count)
                        choices[current.Position].Action();
                }
                break;
            case PanelAction.Sound:
                ToggleSound();
                break;
        }
    }

    public void Scroll(int steps, int capacity)
    {
        if (steps == 0)
            return;
        notice = "";
        Step(steps, capacity);
    }

    public void SelectVisible(int row, int capacity)
    {
        if (current.Kind == ViewKind.Report || row < 0 || row >= capacity)
            return;

        if (current.Kind == ViewKind.ReorderMix)
        {
            if (current.PickedRow is null && ReorderMix() is Mix mix)
                current.Position = Math.Min(mix.Sensors.Count - 1, current.Position / capacity * capacity + row);
            return;
        }

        var choices = Choices();
        int index = current.Position / capacity * capacity + row;
        if (index >= choices.Count)
            return;
        notice = "";
        current.Position = index;
        choices[index].Action();
    }

    public ScreenPage Present(int capacity, string warning)
    {
        capacity = Math.Max(1, capacity);
        var label = string.IsNullOrEmpty(notice) ? warning : notice;
        if (current.Kind == ViewKind.ReorderMix && ReorderMix() is Mix reorder)
        {
            var arranged = current.PickedRow is int picked ? WithMovedSensor(reorder, picked, current.Position) : reorder;
            return PresentGroup(arranged, capacity, label, editingOrder: true);
        }
        if (current.Kind == ViewKind.Report)
        {
            var (report, rows) = ActiveReport();
            string titleOnGlass = report == SensorCatalog.All ? "All" : report.DisplayTitle;
            if (!catalog.HasSample)
                return new(titleOnGlass, [new(warning.Length == 0 ? "Reading sensors…" : warning)],
                    AccessibleTitle: report.Title, Mode: Mode);
            if (report.Filter is null && SavedMix(report.Id) is Mix mix)
                return PresentGroup(mix, capacity, label, editingOrder: false, rows);
            int pages = Math.Max(1, (rows.Count + capacity - 1) / capacity);
            current.Position = Math.Min(current.Position, pages - 1);
            var lines = rows.Skip(current.Position * capacity).Take(capacity).Select(row =>
                ReadingLine(row, ReportLabel(report, row))).ToArray();
            return new(titleOnGlass, lines.Length == 0 ? [new("No sensors reported")] : lines,
                pages > 1 ? $"{current.Position + 1} / {pages}" : "", label, AccessibleTitle: report.Title, Mode: Mode);
        }

        var choices = Choices();
        current.Position = Math.Clamp(current.Position, 0, Math.Max(0, choices.Count - 1));
        int start = (current.Position / capacity) * capacity;
        var menu = choices.Skip(start).Take(capacity).Select((choice, index) =>
            choice.Line with { Selected = start + index == current.Position }).ToArray();
        string title = current.Kind switch
        {
            ViewKind.Directory => "Open report",
            ViewKind.Settings => "Menu",
            ViewKind.ChooseHome => "Home report",
            ViewKind.GroupActions => current.Report?.Title ?? "Group",
            ViewKind.ConfirmDelete => "Delete group",
            ViewKind.NameMix => "New group",
            ViewKind.EditMix => editing?.Title ?? "Edit group",
            _ => ""
        };
        return new(title, menu, choices.Count > capacity ? $"{current.Position + 1} / {choices.Count}" : "", label,
            Selectable: true, MixName: current.Kind == ViewKind.NameMix ? editing?.Title : null);
    }

    private ScreenPage PresentGroup(Mix mix, int capacity, string label, bool editingOrder, IReadOnlyList<SensorRow>? reportRows = null)
    {
        var rows = reportRows ?? catalog.ForMix(mix);
        int pages = Math.Max(1, (rows.Count + capacity - 1) / capacity);
        int page = editingOrder ? current.Position / capacity : Math.Min(current.Position, pages - 1);
        if (!editingOrder)
            current.Position = page;
        int start = page * capacity;
        var lines = rows.Skip(start).Take(capacity).Select((row, index) =>
            ReadingLine(row, SensorLabel(row, includeDevice: true), !editingOrder) with
            {
                Selected = editingOrder && start + index == current.Position,
                Picked = editingOrder && current.PickedRow is not null && start + index == current.Position
            }).ToArray();
        var order = mix.Sensors.Count > 1 && current.PickedRow is null
            ? new SensorOrderPage(mix.Id, start, page, pages) : null;
        if (editingOrder && notice.Length == 0)
            label = current.PickedRow is null ? "Select to move" : "Select to place";
        return new(editingOrder ? "Reorder" : mix.Title, lines.Length == 0 ? [new("No sensors reported")] : lines,
            pages > 1 ? $"{page + 1} / {pages}" : "", label,
            AccessibleTitle: editingOrder ? $"Reorder {mix.Title}" : mix.Title, Selectable: editingOrder,
            Mode: editingOrder ? null : Mode, Order: order);
    }

    private ScreenLine ReadingLine(SensorRow row, string label, bool unitToggle = true)
    {
        string reading = catalog.ValueFor(row, Mode, capacityInMegabytes.Contains(row.Id));
        return new(label, reading, row.Lamps, FullName(row),
            CapacitySensorId: unitToggle && row.Unit == ReadingUnit.GiB && reading != "—" ? row.Id : null);
    }

    private IReadOnlyList<Choice> Choices() => current.Kind switch
    {
        ViewKind.Directory => DeviceReports().Concat(MeasurementReports())
            .Append(new Choice(new ScreenLine("All sensors"), () => Open(SensorCatalog.All))).ToArray(),
        ViewKind.Settings =>
        [
            new(new("New group"), () => StartEdit(null)),
            new(new(Mix.DefaultTitle, Description: "Choose home group"), () => Navigate(ViewKind.ChooseHome)),
            .. Preferences.Mixes.Where(mix => mix.Id != Mix.DefaultId)
                .Select(mix => new Choice(new(mix.Title), () => Navigate(ViewKind.GroupActions, new(mix.Id, mix.Title)))),
            new(new(logging ? "Stop log" : "Start log"), toggleLog),
            new(new("Sound", Muted ? "MUTED" : "ON", Description: "Button sounds"), ToggleSound)
        ],
        ViewKind.ChooseHome => Preferences.Mixes.Select(mix => new Choice(
            new(mix.Id == Mix.DefaultId ? "Default" : mix.Title, mix.Id == Preferences.Home ? "HOME" : ""),
            () => SetHome(mix))).ToArray(),
        ViewKind.GroupActions or ViewKind.ConfirmDelete => GroupChoices(),
        ViewKind.NameMix =>
        [
            new(new("Continue"), ConfirmMixName),
            new(new("Cancel"), () => Activate(PanelAction.Back, 1))
        ],
        ViewKind.EditMix => EditChoices(),
        _ => []
    };

    private IEnumerable<Choice> DeviceReports() => SensorCatalog.Devices.Select(filter =>
        new Choice(new(filter.DisplayTitle, "DEVICE", Description: filter.Title), () => Open(filter)));

    private IEnumerable<Choice> MeasurementReports() => SensorCatalog.Measurements.Select(filter =>
        new Choice(new(filter.DisplayTitle, "TYPE", Description: filter.Title), () => Open(filter)))
        .Append(new(new("Storage", "TYPE"), () => Open(SensorCatalog.Storage)))
        .Append(new(new("Speeds", "TYPE"), () => Open(SensorCatalog.Speeds)));

    private IReadOnlyList<Choice> GroupChoices()
    {
        if (current.Report is not Report report || Preferences.Mixes.Find(mix => mix.Id == report.Id) is not Mix group)
            return [];
        if (current.Kind == ViewKind.ConfirmDelete)
            return
            [
                new(new("Cancel"), () => Activate(PanelAction.Back, 1)),
                new(new("Delete", group.Title), () => DeleteGroup(group))
            ];
        return
        [
            new(new("Activate"), () => Open(report)),
            new(new("Edit"), () => StartEdit(group)),
            new(new("Delete"), () => Navigate(ViewKind.ConfirmDelete, report))
        ];
    }

    private IReadOnlyList<Choice> EditChoices()
    {
        if (editing is not Mix mix)
            return [];
        var entries = new List<Choice> { new(new("Save group", $"{mix.Sensors.Count}"), () => SaveMix(mix)) };
        if (SavedMix(mix.Id) is { Sensors.Count: > 1 })
            entries.Add(new(new("Reorder", Description: "Reorder saved sensors"), () => Navigate(ViewKind.ReorderMix)));
        entries.AddRange(catalog.Available.Select(row => new Choice(
                new(PickerLabel(row), Description: FullName(row), Checked: mix.Sensors.Contains(row.Id)),
                () => ToggleSensor(mix, row.Id))));
        return entries;
    }

    private static void ToggleSensor(Mix mix, string id)
    {
        if (!mix.Sensors.Remove(id))
            mix.Sensors.Add(id);
    }

    private (Report Report, IReadOnlyList<SensorRow> Rows) ActiveReport()
    {
        var report = current.Report ?? Home();
        var rows = catalog.For(report, Preferences);
        return rows.Count == 0 && current.Report is null && catalog.HasSample
            ? (SensorCatalog.All, catalog.Rows)
            : (report, rows);
    }

    private void Step(int direction, int capacity)
    {
        int count = current.Kind switch
        {
            ViewKind.Report => (ActiveReport().Rows.Count + capacity - 1) / capacity,
            ViewKind.ReorderMix => ReorderMix()?.Sensors.Count ?? 0,
            _ => Choices().Count
        };
        if (count > 1)
            current.Position = Math.Clamp(current.Position + direction, 0, count - 1);
    }

    private Mix? SavedMix(string id) => Preferences.Mixes.Find(mix => mix.Id == id);

    private Mix? ReorderMix() => editing is Mix mix ? SavedMix(mix.Id) : null;

    private Mix? DraggableMix() => current.Kind switch
    {
        ViewKind.ReorderMix => ReorderMix(),
        ViewKind.Report when (current.Report ?? Home()) is { Filter: null } report => SavedMix(report.Id),
        _ => null
    };

    public void PageDuringDrag(string groupId, int steps, int capacity)
    {
        if (DraggableMix() is not Mix mix || mix.Id != groupId)
            return;
        if (current.Kind == ViewKind.ReorderMix)
        {
            int lastPage = (mix.Sensors.Count - 1) / capacity;
            int page = Math.Clamp(current.Position / capacity + steps, 0, lastPage);
            current.Position = page * capacity;
        }
        else
            Step(steps, capacity);
    }

    public void DropSensor(string groupId, int from, int to)
    {
        if (current.PickedRow is null && DraggableMix() is Mix mix && mix.Id == groupId &&
            (uint)from < mix.Sensors.Count && (uint)to < mix.Sensors.Count && from != to &&
            SaveSensorOrder(mix, from, to) && current.Kind == ViewKind.ReorderMix)
            current.Position = to;
    }

    private void SelectReorderRow()
    {
        if (ReorderMix() is not Mix mix || mix.Sensors.Count < 2)
            return;
        if (current.PickedRow is not int from)
        {
            current.PickedRow = current.Position;
            return;
        }
        if (from == current.Position || SaveSensorOrder(mix, from, current.Position))
            current.PickedRow = null;
    }

    private bool SaveSensorOrder(Mix mix, int from, int to)
    {
        var reordered = WithMovedSensor(mix, from, to);
        if (!PersistMix(reordered))
            return false;

        if (editing is Mix draft && draft.Id == mix.Id)
        {
            // Apply the order to shared sensors while retaining pending additions and removals.
            var savedIds = mix.Sensors.ToHashSet();
            var draftIds = draft.Sensors.ToHashSet();
            using var shared = reordered.Sensors.Where(draftIds.Contains).GetEnumerator();
            editing = draft with
            {
                Sensors = draft.Sensors.Select(id => savedIds.Contains(id) && shared.MoveNext() ? shared.Current : id).ToList()
            };
        }
        notice = "Order saved";
        return true;
    }

    private static Mix WithMovedSensor(Mix mix, int from, int to)
    {
        var sensors = new List<string>(mix.Sensors);
        var id = sensors[from];
        sensors.RemoveAt(from);
        sensors.Insert(to, id);
        return mix with { Sensors = sensors };
    }

    private void StartEdit(Mix? mix)
    {
        int number = Preferences.Mixes.Count(entry => entry.Id != Mix.DefaultId) + 1;
        editing = mix is null ? new(Guid.NewGuid().ToString("N"), $"Group {number:00}", []) :
            mix with { Sensors = [.. mix.Sensors] };
        Navigate(mix is null ? ViewKind.NameMix : ViewKind.EditMix);
    }

    private void SaveMix(Mix mix)
    {
        if (mix.Sensors.Count == 0)
        {
            notice = "Select at least one sensor";
            return;
        }

        if (!PersistMix(mix))
            return;
        editing = null;
        history.Clear();
        current = new(ViewKind.Report, new(mix.Id, mix.Title));
    }

    private bool PersistMix(Mix mix)
    {
        int index = Preferences.Mixes.FindIndex(existing => existing.Id == mix.Id);
        var previous = index >= 0 ? Preferences.Mixes[index] : null;
        if (index < 0)
            Preferences.Mixes.Add(mix);
        else
            Preferences.Mixes[index] = mix;
        if (!store.Save(Preferences))
        {
            if (index < 0)
                Preferences.Mixes.RemoveAt(Preferences.Mixes.Count - 1);
            else if (previous is not null)
                Preferences.Mixes[index] = previous;
            notice = "Settings could not be saved";
            return false;
        }
        return true;
    }

    private void SetHome(Mix mix)
    {
        var previous = Preferences.Home;
        Preferences.Home = mix.Id;
        if (store.Save(Preferences))
            GoHome();
        else
        {
            Preferences.Home = previous;
            notice = "Settings could not be saved";
        }
    }

    private void DeleteGroup(Mix group)
    {
        int index = Preferences.Mixes.FindIndex(mix => mix.Id == group.Id && mix.Id != Mix.DefaultId);
        if (index < 0)
            return;
        string previousHome = Preferences.Home;
        Preferences.Mixes.RemoveAt(index);
        if (previousHome == group.Id)
            Preferences.Home = Mix.DefaultId;
        if (!store.Save(Preferences))
        {
            Preferences.Mixes.Insert(index, group);
            Preferences.Home = previousHome;
            notice = "Settings could not be saved";
            return;
        }
        history.Clear();
        current = new(ViewKind.Settings);
        notice = "Group deleted";
    }

    private void ToggleSound()
    {
        Preferences.Muted = !Preferences.Muted;
        if (!store.Save(Preferences))
            notice = "Sound setting could not be saved";
    }

    private Report Home()
    {
        var mix = Preferences.Mixes.FirstOrDefault(item => item.Id == Preferences.Home) ?? Preferences.Mixes.FirstOrDefault();
        return mix is null ? new(Mix.DefaultId, Mix.DefaultTitle) : new(mix.Id, mix.Title);
    }

    private void GoHome()
    {
        editing = null;
        history.Clear();
        current = new(ViewKind.Report);
    }

    private void Open(Report report)
    {
        if (current.Kind == ViewKind.Report && current.Report == report)
            return;
        Navigate(ViewKind.Report, report);
    }

    private void Navigate(ViewKind kind, Report? report = null)
    {
        if (current.Kind == kind && current.Report == report)
            return;
        if (history.Count == 16)
            history.RemoveAt(0);
        if (current.PickedRow is int picked)
        {
            current.Position = picked;
            current.PickedRow = null;
        }
        history.Add(current);
        current = new(kind, report);
    }

    private static string ReportLabel(Report report, SensorRow row)
    {
        bool groupedDevice = report.Filter?.Signal == row.Device.Signal ||
            (report == SensorCatalog.Storage && row.Device.Signal == Signal.Drives);
        return SensorLabel(row, includeDevice: !groupedDevice);
    }

    private static string SensorLabel(SensorRow row, bool includeDevice)
    {
        if (row.Device.Signal == Signal.Gpu && row.Label == "VRAM used")
            return "VRAM";
        if (row.Device.Signal == Signal.Gpu && row.Label == "Memory load")
            return "VRAM %";

        string label = row.Caption ?? (row.Label switch
        {
            "Temperature" => "Temp", "Package power" => "Pkg", "Board power" => "Power",
            "Usage" when row.Device.Signal == Signal.Ram => "Used %",
            "Memory load" when row.Device.Signal == Signal.Integrated => "VRAM %",
            "Download" => "Down", "Upload" => "Up",
            "Effective clock" => "Eff CLK", "Core clock" => "Core CLK", "VRAM clock" => "VRAM CLK",
            "Core voltage" => "Core V", "SoC voltage" => "SoC V",
            "PPT limit used" => "PPT used", "VRAM temperature" => "VRAM temp",
            _ when row.Label.StartsWith("Temperature #", StringComparison.Ordinal) => $"Temp {row.Label["Temperature #".Length..]}",
            _ => row.Label
        });
        return includeDevice ? $"{row.Device.Lamp} {label}" : label;
    }

    private static string PickerLabel(SensorRow row) => (row.Device.Signal, row.Label) switch
    {
        (Signal.Ram, "Used") => "RAM (GiB)",
        (Signal.Ram, "Usage") => "RAM (%)",
        (Signal.Gpu, "VRAM used") => "VRAM (GiB)",
        (Signal.Gpu, "Memory load") => "VRAM (%)",
        (Signal.Integrated, "VRAM used") => "iGPU VRAM (GiB)",
        (Signal.Integrated, "Memory load") => "iGPU VRAM (%)",
        _ => SensorLabel(row, includeDevice: true)
    };

    private static string FullName(SensorRow row) =>
        row.Hardware.Length == 0 ? $"{row.Device.Title} {row.Label}" :
            $"{row.Device.Title} {row.Hardware} {row.Label}";
}
