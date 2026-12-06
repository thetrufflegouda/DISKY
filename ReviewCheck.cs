using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Disky;

internal static class ReviewCheck
{
    public static int Run(string prefix)
    {
        try
        {
            var store = new PreferenceStore(prefix + "-settings");
            Require(store.Save(new()), "The test settings could not be initialized.");
            using var app = new DiskyWindow(store);
            Study.Load(app);
            app.Show();
            Settle();

            var screen = app.Controls.OfType<GlassDisplay>().Single();
            var keys = app.Controls.OfType<InstrumentKey>().ToList();
            var speaker = screen.Controls.OfType<InstrumentKey>().Single();
            InstrumentKey Key(string name) => keys.Single(key => key.Text == name);

            string[] groupsLabels = ["CPU Temp", "CPU Pkg", "GPU Temp", "GPU Power", "RAM Used %", "VRAM"];
            Require(screen.ReviewPage.Title == Mix.DefaultTitle &&
                screen.ReviewPage.Lines.Select(line => line.Label).SequenceEqual(groupsLabels),
                "DFLT GROUP did not open with the six default sensors in order.");
            Require(screen.ReviewPage.Lines.Any(line => line.Label == "VRAM" &&
                line.Value == "11 / 12 GiB") && screen.ReviewPage.Lines.Any(line => line.Label == "RAM Used %" && line.Value == "82 %"),
                "The home group did not round memory capacity and percentage independently.");
            VerifyResize(app);
            VerifyControlFit(app, screen);
            VerifyWindowOutline(app, screen);
            VerifyMaximizeIsDisabled(app);
            Capture(app, prefix + "-compact.png");
            VerifyCapacityClick(app, screen, prefix);
            Key("DRIVES").PerformClick();
            screen.ActivateAt(new(screen.Width / 2, 60 * app.DeviceDpi / 96));
            Require(screen.ReviewPage.Lines[0].Value.EndsWith(" MB", StringComparison.Ordinal) &&
                !screen.ReviewPage.Lines[0].Value.Contains(','),
                "A capacity entry in a standard report did not switch to ungrouped MB.");
            Capture(app, prefix + "-drive-mb.png");
            Key("Home").PerformClick();

            var allKeys = Rectangle.Union(Key("Reports").Bounds, Key("MAX").Bounds);
            Require(Math.Abs(allKeys.Left + allKeys.Right - app.ClientSize.Width) <= 12,
                "The main keypad and the value keys did not share a centered footprint.");
            Key("MIN").PerformClick();
            Require(screen.ReviewPage.Mode == ValueMode.Minimum &&
                screen.ReviewPage.Lines.Any(line => line.Label == "VRAM" && line.Value == "7 / 12 GiB"),
                "The minimum VRAM reading did not preserve the sample's capacity pair.");
            Require(screen.ReviewPage.Lines.Any(line => line.Label == "CPU Temp" && line.Value == "43 °C"),
                "The minimum CPU temperature did not round up to the nearest degree.");
            Settle();
            Capture(app, prefix + "-minimum.png");
            Key("MAX").PerformClick();
            Require(screen.ReviewPage.Mode == ValueMode.Maximum &&
                screen.ReviewPage.Lines.Any(line => line.Value == "69 °C"),
                "The maximum temperature did not come from the session range.");
            Key("CRNT").PerformClick();
            Require(screen.ReviewPage.Mode == ValueMode.Current &&
                screen.ReviewPage.Lines.Any(line => line.Value == "51 °C"),
                "CRNT did not return to current readings.");
            VerifyNumericRanges();
            VerifySensorChoices();
            VerifyReadoutFormatting();

            var arrow = Key("▼");
            var detents = 0;
            arrow.Detent += (_, _) => detents++;
            arrow.PerformClick();
            using (var pressed = new Bitmap(arrow.Width, arrow.Height))
            using (var released = new Bitmap(arrow.Width, arrow.Height))
            {
                arrow.DrawToBitmap(pressed, arrow.ClientRectangle);
                Settle();
                arrow.DrawToBitmap(released, arrow.ClientRectangle);
                if (SystemInformation.IsMenuAnimationEnabled)
                    Require(Enumerable.Range(0, pressed.Height).Any(y =>
                        Enumerable.Range(0, pressed.Width).Any(x => pressed.GetPixel(x, y) != released.GetPixel(x, y))),
                        "The depressed and released states were identical.");
            }
            Require(detents == 1, "A single key action did not produce exactly one mechanical detent.");

            speaker.PerformClick();
            Require(speaker.AccessibleName == "Unmute button sounds", "The speaker did not switch to mute.");
            Key("VOLTS").PerformClick();
            Require(screen.ReviewPage.Title == "Voltages", "The lamp failed to open its report.");
            if (screen.ReviewPage.Lines.All(line => line.Label != "BOARD +12V"))
                Key("▼").PerformClick();
            Require(screen.ReviewPage.Lines.Any(line => line.Label == "BOARD +12V" && line.Value == "12.080 V"),
                "The voltage lamp did not surface the additional motherboard rail.");
            Settle();
            Capture(app, prefix + "-volts.png");
            Require(speaker.AccessibleName == "Unmute button sounds", "Paging or changing reports reset mute.");
            speaker.PerformClick();
            Require(speaker.AccessibleName == "Mute button sounds", "The speaker did not switch back.");

            Key("Reports").PerformClick();
            Require(screen.ReviewPage.Selectable, "The report directory did not expose clickable entries.");
            screen.ActivateAt(new(25 * app.DeviceDpi / 96, 56 * app.DeviceDpi / 96));
            Require(screen.ReviewPage.Title == "CPU", "Clicking the first screen entry did not open CPU.");

            Key("Reports").PerformClick();
            var wheelPosition = screen.PointToScreen(new(screen.Width / 2, screen.Height / 2));
            for (int steps = 0; steps < 20 && !screen.ReviewPage.Lines.Any(line => line.Label == "CLK/DATA"); steps++)
                Require(Wheel(app, screen, wheelPosition, -120), "The report directory did not handle the wheel on glass.");
            Require(screen.ReviewPage.Lines.Any(line => line.Label == "CLK/DATA" && line.Description == "Clocks and data rates"),
                "The report directory did not show the short clock caption with its full accessible label.");
            Capture(app, prefix + "-directory.png");

            Key("CLOCKS").PerformClick();
            Require(screen.ReviewPage.Title == "CLK/DATA" && screen.ReviewPage.AccessibleTitle == "Clocks and data rates",
                "The clock report did not use the short caption with its full accessible title.");
            Settle();
            Capture(app, prefix + "-clocks.png");

            Key("All").PerformClick();
            Require(screen.ReviewPage.AccessibleTitle == "All sensors" && screen.ReviewPage.Footer.StartsWith("1 /"),
                "The compact All view should open on its first page.");
            Require(!Wheel(app, screen, screen.PointToScreen(new(-12, 80)), -120), "The wheel was intercepted outside the glass.");
            Require(Wheel(app, screen, wheelPosition, -60) && screen.ReviewPage.Footer.StartsWith("1 /"),
                "A partial wheel detent should wait for the next increment.");
            Require(Wheel(app, screen, wheelPosition, -60) && screen.ReviewPage.Footer.StartsWith("2 /"),
                "The complete wheel detent did not advance the page.");
            screen.ActivateAt(new(screen.Width - 22 * app.DeviceDpi / 96, screen.Height - 15 * app.DeviceDpi / 96));
            Require(screen.ReviewPage.Footer.StartsWith("3 /"), "Clicking the page counter did not advance the report.");
            app.ClientSize = new Size(1520, 850);
            Settle();
            var fitted = InstrumentSize.Fit(app.ClientSize);
            Require(fitted.Width < app.ClientSize.Width && Math.Abs(fitted.Width - fitted.Height *
                InstrumentSize.Width / (double)InstrumentSize.Height) <= 1, "The faceplate stretched in a wide window.");
            VerifyControlFit(app, screen);
            VerifyWindowOutline(app, screen);
            Key("Home").PerformClick();
            Key("All").PerformClick();
            var count = Study.Sections.Sum(section => section.Metrics.Count)
                + 1 + Study.Sections.SelectMany(section => section.Metrics).Count(metric => metric.Label.EndsWith(" read / write"));
            var footer = screen.ReviewPage.Footer.Split('/');
            int pageCount = footer.Length == 2 ? int.Parse(footer[1]) : 1;
            int visible = 0;
            for (int index = 0; index < pageCount; index++)
            {
                visible += screen.ReviewPage.Lines.Count;
                arrow.PerformClick();
            }
            Require(visible == count, "The All pages did not show every sample reading after resizing.");
            Capture(app, prefix + "-all.png");

            Key("Home").PerformClick();
            Require(screen.ReviewPage.Title == Mix.DefaultTitle, "Home did not return to DFLT GROUP.");
            app.ClientSize = InstrumentSize.AtDpi(app.DeviceDpi);
            Key("Menu").PerformClick();
            Require(screen.ReviewPage.Lines.Select(line => line.Label)
                .SequenceEqual(new[] { "New group", "DFLT GROUP", "Start log", "Sound" }),
                "The menu did not list New group, saved groups, and Sound in order.");
            Key("Select").PerformClick();
            var name = screen.Controls.OfType<TextBox>().Single();
            Require(name.Visible && name.Focused && screen.ReviewPage.MixName == "Group 01" &&
                name.Font.Name.Contains("DSEG14", StringComparison.OrdinalIgnoreCase),
                "A new mix did not focus the segmented text field on the glass.");
            name.Text = " ";
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Notice == "Enter a group name", "The name step accepted an empty name.");
            name.Text = "Flight Prep";
            Settle();
            Capture(app, prefix + "-name.png");
            Key("Select").PerformClick();
            Require(!name.Visible && screen.ReviewPage.Title == "Flight Prep", "The typed name did not reach the sensor picker.");
            arrow.PerformClick();
            Key("Select").PerformClick();
            Key("▲").PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Title == "Flight Prep" && screen.ReviewPage.Lines.Count == 1,
                "The named mix was not saved with the chosen individual sensor.");
            Key("Menu").PerformClick();
            Require(screen.ReviewPage.Lines.Select(line => line.Label)
                .SequenceEqual(new[] { "New group", "DFLT GROUP", "Flight Prep", "Start log", "Sound" }),
                "The newly saved group did not appear directly in the menu.");
            var logPath = prefix + "-sensors.csv";
            Key("MIN").PerformClick();
            app.StartSensorLog(logPath);
            Require(screen.ReviewPage.Lines[^2].Label == "Stop log", "The menu did not indicate active logging.");
            app.ApplySections(Study.Sections);
            app.StopSensorLog();
            Require(screen.ReviewPage.Lines[^2].Label == "Start log", "The menu did not reset after logging stopped.");
            var log = File.ReadAllLines(logPath);
            Require(log.Length == count * 2 + 1 && log[0].StartsWith("Timestamp UTC,") &&
                log.Any(line => line.Contains("\"VRAM used\",10.9,", StringComparison.Ordinal)) &&
                log.Any(line => line.Contains("\"Memory load\",90.833", StringComparison.Ordinal)) &&
                log.Any(line => line.Contains("\"Network\",", StringComparison.Ordinal)) &&
                log.Any(line => line.Contains("\"Fan 1\",904,", StringComparison.Ordinal)),
                "The CSV did not record two full current sensor samples.");
            Key("CRNT").PerformClick();
            Settle();
            Capture(app, prefix + "-menu.png");
            arrow.PerformClick();
            arrow.PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Title == "Flight Prep" && screen.ReviewPage.Lines.Select(line => line.Label)
                .SequenceEqual(new[] { "Activate", "Edit", "Delete" }), "The group actions were missing or out of order.");
            Settle();
            Capture(app, prefix + "-actions.png");
            arrow.PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Lines[0].Label == "Save group", "Edit did not open the saved group editor.");
            Key("Back").PerformClick();
            Key("▲").PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Title == "Flight Prep" && screen.ReviewPage.Lines.Count == 1,
                "Activate did not open the saved sensor report.");
            Key("Home").PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Title == Mix.DefaultTitle && screen.ReviewPage.Lines[0].Label == "Save group",
                "DFLT GROUP did not open for editing from its home readout.");
            arrow.PerformClick();
            arrow.PerformClick();
            Key("Select").PerformClick();
            Key("▲").PerformClick();
            Key("▲").PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Lines.Select(line => line.Label).SequenceEqual(groupsLabels[1..]),
                "The saved edit to DFLT GROUP did not remove the chosen sensor.");
            var saved = store.Load();
            Require(saved.Home == Mix.DefaultId && saved.Mixes.Any(mix => mix.Title == "Flight Prep" && mix.Sensors.Count == 1),
                "The home choice or the custom mix did not persist.");
            using var reopened = new DiskyWindow(store);
            Study.Load(reopened);
            var restored = reopened.Controls.OfType<GlassDisplay>().Single().ReviewPage;
            Require(restored.Title == Mix.DefaultTitle && restored.Lines.Select(line => line.Label).SequenceEqual(groupsLabels[1..]),
                "DFLT GROUP did not reload its edited sensors as the home group.");
            Key("Menu").PerformClick();
            arrow.PerformClick();
            arrow.PerformClick();
            Key("Select").PerformClick();
            arrow.PerformClick();
            arrow.PerformClick();
            Key("Select").PerformClick();
            Require(screen.ReviewPage.Title == "Delete group" && screen.ReviewPage.Lines[0].Selected &&
                screen.ReviewPage.Lines[0].Label == "Cancel" && store.Load().Mixes.Any(mix => mix.Title == "Flight Prep"),
                "The deletion prompt did not preserve the group until confirmation.");
            arrow.PerformClick();
            Key("Select").PerformClick();
            Require(store.Load().Mixes.All(mix => mix.Title != "Flight Prep"), "The confirmed group deletion did not persist.");
            VerifyReordering(prefix);
            File.WriteAllText(prefix + "-checks.txt",
                "Window shape, resizing and maximize prevention; sensor navigation, paging and mute; group naming, saving, reordering and reload; all-sensor CSV precision; numeric ranges and missing samples; separate RAM and VRAM capacity and percentage choices; drive labels across reports; GiB/MB switching in saved and standard reports; comma-free readouts across locales; unavailable Ryzen readings.");
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(prefix + "-error.txt", error.ToString());
            return 1;
        }
    }

    private static void VerifyReordering(string prefix)
    {
        const int buttonDown = 0x0201, buttonUp = 0x0202, mouseMove = 0x0200;
        var catalog = new SensorCatalog();
        catalog.Update(Study.Sections);
        var settingsPath = prefix + "-order-settings";
        var store = new PreferenceStore(settingsPath);
        var group = new Mix("reorder", "Flight order", catalog.Rows.Take(12).Select(row => row.Id).ToList());
        Require(store.Save(new() { Home = group.Id, Muted = true, Mixes = [catalog.DefaultMix(), group] }),
            "The reorder fixture could not be saved.");

        using var app = new DiskyWindow(store);
        Study.Load(app);
        app.Show();
        Settle();
        var screen = app.Controls.OfType<GlassDisplay>().Single();
        void Key(string name) => app.Controls.OfType<InstrumentKey>().Single(key => key.Text == name).PerformClick();
        List<string> SavedOrder() => store.Load().Mixes.Single(mix => mix.Id == group.Id).Sensors;
        Point Row(int index)
        {
            float scale = app.DeviceDpi / 96f;
            float height = Math.Min(44 * scale, (screen.Height - 61 * scale) / screen.LinesPerColumn);
            return new(screen.Width / 2, (int)(44 * scale + (index + .5f) * height));
        }
        void Mouse(int message, Point point, int button = 0) =>
            SendMessage(screen.Handle, message, button, (ushort)point.X | (ushort)point.Y << 16);
        void Drag(int from, Point to)
        {
            Mouse(buttonDown, Row(from), 1);
            Mouse(mouseMove, to, 1);
            Mouse(buttonUp, to);
        }

        var expected = group.Sensors.ToList();
        void Move(int from, int to)
        {
            var id = expected[from];
            expected.RemoveAt(from);
            expected.Insert(to, id);
        }

        Drag(0, Row(2));
        Move(0, 2);
        Require(SavedOrder().SequenceEqual(expected), "Dragging a live group row did not save its new order.");
        Drag(0, new(-10, Row(2).Y));
        Require(SavedOrder().SequenceEqual(expected), "Dropping outside the glass changed the group.");

        Mouse(buttonDown, Row(0), 1);
        Mouse(mouseMove, Row(1), 1);
        Require(Wheel(app, screen, screen.PointToScreen(Row(1)), -120) && screen.ReviewPage.Order?.Page == 1,
            "The wheel did not turn the page during a drag.");
        Mouse(buttonUp, Row(1));
        Move(0, screen.Capacity + 1);
        Require(SavedOrder().SequenceEqual(expected), "A drop onto the next page did not save its new order.");
        Key("Home");
        Mouse(buttonDown, Row(0), 1);
        Mouse(mouseMove, new(screen.Width / 2, screen.Height - 9), 1);
        for (int step = 0; step < 6 && screen.ReviewPage.Order?.Page == 0; step++)
            Settle();
        Require(screen.ReviewPage.Order?.Page == 1, "Holding a drag at the bottom edge did not page forward.");
        Mouse(buttonUp, new(-10, Row(0).Y));
        Require(SavedOrder().SequenceEqual(expected), "Edge paging saved an unfinished drag.");

        Key("Menu");
        Key("▼");
        Key("▼");
        Key("Select");
        Key("▼");
        Key("Select");
        Key("▼");
        Require(screen.ReviewPage.Lines[1].Label == "Reorder", "The saved group editor did not offer reordering.");
        Key("Select");
        Require(screen.ReviewPage.Title == "Reorder", "Reorder did not open from the saved group editor.");
        Key("Select");
        Key("▼");
        Require(screen.ReviewPage.Lines[1].Picked && SavedOrder().SequenceEqual(expected),
            "Moving a picked row changed the saved order before placement.");
        Key("Back");
        Require(screen.ReviewPage.Lines[0].Selected && !screen.ReviewPage.Lines[0].Picked && SavedOrder().SequenceEqual(expected),
            "Back did not cancel the keypad move.");
        Key("Select");
        Key("▼");
        Capture(app, prefix + "-reorder.png");
        Key("Select");
        Move(0, 1);
        Require(SavedOrder().SequenceEqual(expected), "Placing a keypad row did not save its position.");
        Drag(2, Row(0));
        Move(2, 0);
        Require(SavedOrder().SequenceEqual(expected), "Dragging in the reorder editor did not save.");

        using (File.Open(Path.Combine(settingsPath, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Drag(0, Row(1));
            Require(screen.ReviewPage.Notice == "Settings could not be saved",
                "A failed move did not report its save error.");
        }
        Require(SavedOrder().SequenceEqual(expected), "A failed move changed the persisted order.");
        Drag(0, Row(1));
        Move(0, 1);
        Key("Back");
        Key("Select");
        Require(SavedOrder().SequenceEqual(expected), "Saving the editor overwrote an autosaved order.");

        using var reopened = new DiskyWindow(store);
        Study.Load(reopened);
        var restored = reopened.Controls.OfType<GlassDisplay>().Single().ReviewPage;
        Require(restored.Title == group.Title && restored.Lines.Select(line => line.Label)
                .SequenceEqual(screen.ReviewPage.Lines.Select(line => line.Label)),
            "The group did not reopen in the autosaved order.");
    }

    private static void VerifyNumericRanges()
    {
        var data = new SensorCatalog();
        data.Update([new("CPU", "Study CPU", [DashboardData.Percent("Usage", 10)], 0)]);
        data.Update([new("CPU", "Study CPU", [DashboardData.Percent("Usage", 9)], 0)]);
        data.Update([new("CPU", "Study CPU", [new("Usage", "—", Unit: ReadingUnit.Percent)], 0)]);
        var reading = data.Rows.Single();
        Require(data.ValueFor(reading, ValueMode.Minimum) == "9 %" &&
            data.ValueFor(reading, ValueMode.Maximum) == "10 %" && data.ValueFor(reading, ValueMode.Current) == "—",
            "The extrema did not compare numeric readings or ignored a missing-value boundary.");
    }

    private static void VerifyCapacityClick(DiskyWindow window, GlassDisplay screen, string prefix)
    {
        int index = screen.ReviewPage.Lines.ToList().FindIndex(line => line.Label == "VRAM");
        float scale = window.DeviceDpi / 96f;
        float rowHeight = Math.Min(44 * scale, (screen.Height - 61 * scale) / screen.LinesPerColumn);
        var point = new Point(screen.Width / 2, (int)(44 * scale + (index + .5f) * rowHeight));
        int packed = (ushort)point.X | (ushort)point.Y << 16;
        void Click()
        {
            SendMessage(screen.Handle, 0x0201, 1, packed);
            SendMessage(screen.Handle, 0x0202, 0, packed);
        }
        Click();
        Require(screen.ReviewPage.Lines[index].Value == "11704 / 12885 MB" &&
            screen.ReviewPage.Lines.Any(line => line.Label == "RAM Used %" && line.Value == "82 %"),
            "Clicking VRAM did not convert its unrounded sample to MB independently of RAM.");
        Capture(window, prefix + "-mb.png");
        Click();
        Require(screen.ReviewPage.Lines[index].Value == "11 / 12 GiB", "A second click did not restore GiB.");
    }

    private static void VerifySensorChoices()
    {
        var data = new SensorCatalog();
        data.Update(Study.Sections);
        var navigation = new ReportNavigation(data, new PreferenceStore(null), () => { });
        navigation.InitializeHome();
        const int capacity = 256;
        navigation.Activate(PanelAction.Select, capacity);
        var editor = navigation.Present(capacity, "");
        string[] choices = ["RAM (GiB)", "RAM (%)", "VRAM (GiB)", "VRAM (%)"];
        Require(choices.All(label => editor.Lines.Count(line => line.Label == label) == 1),
            "RAM and VRAM capacity and percentage were not offered separately.");
        (string Label, string Value)[] drives = [("C: free", "1160 / 3726 GiB"), ("D: free", "475 / 3601 GiB"),
            ("C: read", "0.0 MiB/s"), ("C: write", "1.5 MiB/s"), ("System SSD", "41 °C")];
        var driveChoices = drives.Select(reading => $"DRIVES {reading.Label}");
        Require(driveChoices.All(label => editor.Lines.Count(line => line.Label == label) == 1),
            "The drive choices did not identify their device in the picker.");
        foreach (var label in choices.Concat(driveChoices))
        {
            int index = editor.Lines.ToList().FindIndex(line => line.Label == label);
            if (editor.Lines[index].Checked != true)
                navigation.SelectVisible(index, capacity);
        }
        navigation.SelectVisible(0, capacity);
        var saved = navigation.Present(capacity, "");
        Require(saved.Lines.Any(line => line.Label == "RAM Used" && line.Value == "52 / 63 GiB") &&
            saved.Lines.Any(line => line.Label == "RAM Used %" && line.Value == "82 %") &&
            saved.Lines.Any(line => line.Label == "VRAM" && line.Value == "11 / 12 GiB") &&
            saved.Lines.Any(line => line.Label == "VRAM %" && line.Value == "91 %"),
            "The four independently selected memory readings did not appear in the saved report.");
        navigation.Activate(PanelAction.All, capacity);
        var all = navigation.Present(capacity, "");
        foreach (var report in new[] { saved, all })
            Require(drives.All(reading => report.Lines.Any(line => line.Label == reading.Label && line.Value == reading.Value)) &&
                report.Lines.All(line => !line.Label.StartsWith("DRIVES ", StringComparison.Ordinal)),
                "A drive reading did not retain its own label and value without the device prefix.");

        data.Update([new("RAM", "", [DashboardData.Capacity("Used", 3.25, 16)], 0)]);
        data.Update([new("RAM", "", [DashboardData.Capacity("Used", 5.5, 32)], 0)]);
        var row = data.Rows.Single();
        Require(data.ValueFor(row, ValueMode.Minimum, megabytes: true) == "3490 / 17180 MB",
            "Changing capacity replaced the total paired with an earlier observation.");

        var cpu = new Device("AMD Ryzen test", LibreHardwareMonitor.Hardware.HardwareType.Cpu,
            [new("Core (Tctl/Tdie)", LibreHardwareMonitor.Hardware.SensorType.Temperature, 0),
             new("Package", LibreHardwareMonitor.Hardware.SensorType.Power, 0),
             new("Cores (Average Effective)", LibreHardwareMonitor.Hardware.SensorType.Clock, 0)]);
        var sample = DashboardData.Build(new(DateTime.Now, [cpu], [], null, [], null, null));
        Require(sample[0].Metrics.Where(metric => metric.Label is "Temperature" or "Package power" or "Effective clock")
                .All(metric => metric.Value == "—"),
            "The failed Ryzen sensor read appeared as a real zero.");
    }

    private static void VerifyReadoutFormatting()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var data = new SensorCatalog();
            data.Update(DashboardData.Build(new(DateTime.Now, [], [new("C:", 1160, 3726, 1.25, null)],
                4800, [], 1200.25, null)));

            var rate = data.Rows.Single(row => row.Label == "Data rate");
            var download = data.Rows.Single(row => row.Label == "Download");
            var capacity = data.Rows.Single(row => row.Label == "C: free");
            foreach (var mode in Enum.GetValues<ValueMode>())
                Require(data.ValueFor(rate, mode) == "4800 MT/s" &&
                    data.ValueFor(download, mode) == "1200.25 Mbps" &&
                    data.ValueFor(capacity, mode) == "1160 / 3726 GiB" &&
                    data.ValueFor(capacity, mode, megabytes: true) == "1245541 / 4000762 MB",
                    "A readout used digit grouping or a locale-specific decimal mark.");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    private static void VerifyControlFit(DiskyWindow app, GlassDisplay screen)
    {
        var instrument = InstrumentSize.Fit(app.ClientSize);
        var controls = app.Controls.OfType<InstrumentKey>().Select(key => key.Bounds).Append(screen.Bounds).ToArray();
        for (int index = 0; index < controls.Length; index++)
        {
            var control = controls[index];
            Require(instrument.Contains(control) && controls.Skip(index + 1).All(other => !control.IntersectsWith(other)),
                "A hardware control overlaps the readout, another key, or the edge of the instrument.");
        }
    }

    private static bool Wheel(DiskyWindow window, Control target, Point point, short delta)
    {
        const int mouseWheelMessage = 0x020A;
        int packedPosition = (ushort)point.X | (ushort)point.Y << 16;
        var wheel = Message.Create(target.Handle, mouseWheelMessage, (nint)(delta << 16), (nint)packedPosition);
        return window.HandleWheelMessage(wheel);
    }

    private static void VerifyWindowOutline(DiskyWindow window, GlassDisplay screen)
    {
        var shape = window.Region;
        var frame = InstrumentSize.Fit(window.ClientSize);
        var glassCenter = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        var metal = new Point(frame.Left + frame.Width * 46 / 100, frame.Top + frame.Height / 2);
        int inset = Math.Max(19 * window.DeviceDpi / 96, frame.Width * 3 / 100);
        var corner = new Point(frame.Right - inset, frame.Bottom - inset);
        Require(window.ClientSize == window.Size && !window.TopMost,
            $"The window is not borderless in normal window order. Client {window.ClientSize}, window {window.Size}.");
        Require(shape is not null && !shape.IsVisible(frame.Location) && shape.IsVisible(glassCenter),
            $"The window did not clip to the instrument. Corner {shape?.IsVisible(frame.Location)}, glass {shape?.IsVisible(glassCenter)}.");
        var cutoutHit = HitTest(window, frame.Location);
        var glassHit = HitTest(window, glassCenter);
        var metalHit = HitTest(window, metal);
        var cornerHit = HitTest(window, corner);
        Require(cutoutHit == DiskyWindow.WindowHit.Nowhere && glassHit == DiskyWindow.WindowHit.Client &&
            metalHit == DiskyWindow.WindowHit.Caption && cornerHit == DiskyWindow.WindowHit.BottomRight,
            $"Window pointer targets: cutout {cutoutHit}, glass {glassHit}, metal {metalHit}, corner {cornerHit}.");
    }

    private static DiskyWindow.WindowHit HitTest(DiskyWindow window, Point clientPoint)
    {
        var screenPoint = window.PointToScreen(clientPoint);
        int packed = (ushort)screenPoint.X | (ushort)screenPoint.Y << 16;
        return (DiskyWindow.WindowHit)SendMessage(window.Handle, DiskyWindow.NonClientHitTest, 0, packed).ToInt32();
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    private static void VerifyMaximizeIsDisabled(DiskyWindow window)
    {
        const int nonClientDoubleClick = 0x00A3;
        const int systemCommand = 0x0112;
        const int maximize = 0xF030;
        var bounds = window.Bounds;
        foreach (var hit in new[] { DiskyWindow.WindowHit.Caption, DiskyWindow.WindowHit.Top })
        {
            SendMessage(window.Handle, nonClientDoubleClick, (nint)hit, 0);
            Require(window.WindowState == FormWindowState.Normal && window.Bounds == bounds,
                $"Double-clicking {hit} changed the window's size or position.");
        }
        SendMessage(window.Handle, systemCommand, maximize, 0);
        Require(window.WindowState == FormWindowState.Normal && window.Bounds == bounds,
            "A system maximize command made the instrument full screen.");
    }

    private static void VerifyResize(Form app)
    {
        var minimum = InstrumentSize.AtDpi(app.DeviceDpi);
        var compact = app.ClientSize;
        app.ClientSize = new Size(minimum.Width - 60, minimum.Height - 20);
        Require(app.ClientSize.Width >= minimum.Width && app.ClientSize.Height >= minimum.Height,
            "Windows accepted a size below the compact minimum.");
        app.ClientSize = compact;

        var frame = app.Size - app.ClientSize;
        foreach (int edge in Enumerable.Range(1, 8))
        {
            var bounds = new InstrumentSize.DragBounds { Left = 30, Top = 50, Right = 1015, Bottom = 798 };
            var adjusted = InstrumentSize.Constrain(bounds, edge, frame, compact, minimum);
            var width = adjusted.Right - adjusted.Left - frame.Width;
            var height = adjusted.Bottom - adjusted.Top - frame.Height;
            Require(Math.Abs(height - width * InstrumentSize.Height / (double)InstrumentSize.Width) <= 1 &&
                width >= minimum.Width && height >= minimum.Height, "A resize edge broke the aspect ratio.");
        }
        Require(InstrumentSize.AtDpi(120).Width == 700, "The minimum width did not scale at 125% DPI.");
        Settle();
    }

    private static void Capture(Form window, string file)
    {
        using var bitmap = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, window.Size));
        var inset = window.PointToScreen(Point.Empty) - new Size(window.Left, window.Top);
        using var client = new Bitmap(window.ClientSize.Width, window.ClientSize.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(client);
        if (window.Region is { } outline)
            graphics.SetClip(outline, System.Drawing.Drawing2D.CombineMode.Replace);
        graphics.DrawImageUnscaled(bitmap, -inset.X, -inset.Y);
        client.Save(file, ImageFormat.Png);
    }

    private static void Settle()
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 160)
        {
            Application.DoEvents();
            Thread.Sleep(4);
        }
    }

    private static void Require(bool result, string message)
    {
        if (!result)
            throw new InvalidOperationException(message);
    }
}
