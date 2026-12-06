using LibreHardwareMonitor.Hardware;
using System.Globalization;

namespace Disky;

[Flags]
internal enum Signal
{
    None = 0, Cpu = 1, Gpu = 2, Integrated = 4, Ram = 8, Board = 16, Drives = 32, Network = 64,
    Temperature = 128, Load = 256, Power = 512, Volts = 1024, Clocks = 2048, Capacity = 4096, Io = 8192
}

internal sealed record Filter(string Id, string Lamp, string Title, Signal Signal, string? Caption = null)
{
    public string DisplayTitle => Caption ?? Title;
}
internal enum ValueMode { Current, Minimum, Maximum }

internal static class ValueModeCaption
{
    public static string Caption(this ValueMode mode) => mode switch
    {
        ValueMode.Minimum => "MIN",
        ValueMode.Maximum => "MAX",
        _ => "CRNT"
    };
}

internal sealed record SensorRow(string Id, Filter Device, string Hardware, string Label, string Value, Signal Kind,
    double? Observed = null, string? Caption = null, ReadingUnit Unit = ReadingUnit.Native, double? TotalGiB = null)
{
    public Signal Lamps => Device.Signal | Kind;
}
internal sealed record Report(string Id, string Title, Filter? Filter = null)
{
    public string DisplayTitle => Filter?.DisplayTitle ?? Title;
}

internal sealed class SensorCatalog
{
    public static readonly Filter[] Devices =
    [
        new("cpu", "CPU", "CPU", Signal.Cpu),
        new("gpu", "GPU", "GPU", Signal.Gpu),
        new("igpu", "iGPU", "Integrated graphics", Signal.Integrated, "iGPU"),
        new("ram", "RAM", "RAM", Signal.Ram),
        new("board", "BOARD", "Motherboard", Signal.Board, "Board"),
        new("drives", "DRIVES", "Drives", Signal.Drives),
        new("net", "NET", "Network", Signal.Network)
    ];
    public static readonly Filter[] Measurements =
    [
        new("temperature", "TEMP", "Temperatures", Signal.Temperature, "Temps"),
        new("load", "LOAD", "Load", Signal.Load),
        new("power", "POWER", "Power", Signal.Power),
        new("volts", "VOLTS", "Voltages", Signal.Volts),
        new("clocks", "CLOCKS", "Clocks and data rates", Signal.Clocks, "CLK/DATA"),
        new("capacity", "CAPACITY", "Capacity", Signal.Capacity),
        new("io", "I/O", "Throughput", Signal.Io, "I/O")
    ];
    public static readonly Report All = new("all", "All sensors");
    public static readonly Report Storage = new("storage", "Storage");
    public static readonly Report Speeds = new("speeds", "Speeds");

    public IReadOnlyList<SensorRow> Rows { get; private set; } = [];
    public IReadOnlyList<SensorRow> Available { get; private set; } = [];
    private sealed record Observation(double Number, string Text, double? TotalGiB);
    private sealed record Range(Observation Minimum, Observation Maximum);

    private readonly Dictionary<string, SensorRow> known = [];
    private readonly Dictionary<string, Range> ranges = [];
    public bool HasSample { get; private set; }

    public void Update(IReadOnlyList<Section> sections)
    {
        var rows = new List<SensorRow>();
        foreach (var filter in Devices)
        {
            var hardwareInstances = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var section in sections.Where(section => DeviceFor(section.Title) == filter.Signal))
            {
                hardwareInstances.TryGetValue(section.Subtitle, out var instance);
                hardwareInstances[section.Subtitle] = instance + 1;
                var identity = $"{filter.Id}\u001f{section.Subtitle}\u001f{instance}\u001f";
                foreach (var metric in section.Metrics)
                {
                    foreach (var reading in metric.Components ?? [metric])
                        Add(rows, filter, section.Subtitle, identity, reading, Classify(filter.Signal, reading));
                }
            }
        }

        foreach (var row in rows)
        {
            known[row.Id] = row;
            Observe(row);
        }
        Rows = rows;
        Available = known.Values.ToArray();
        HasSample = true;
    }

    private void Observe(SensorRow row)
    {
        if (row.Observed is not double number || !double.IsFinite(number))
            return;
        var observation = new Observation(number, row.Value, row.TotalGiB);
        if (!ranges.TryGetValue(row.Id, out var range))
        {
            ranges.Add(row.Id, new(observation, observation));
            return;
        }
        if (number < range.Minimum.Number)
            ranges[row.Id] = range with { Minimum = observation };
        else if (number > range.Maximum.Number)
            ranges[row.Id] = range with { Maximum = observation };
    }

    public string ValueFor(SensorRow row, ValueMode mode, bool megabytes = false)
    {
        if (mode == ValueMode.Current)
            return row.Observed is double number ? FormatValue(row.Unit, number, row.TotalGiB, row.Value, megabytes) : row.Value;
        if (!ranges.TryGetValue(row.Id, out var range))
            return "—";
        var observation = mode == ValueMode.Minimum ? range.Minimum : range.Maximum;
        return FormatValue(row.Unit, observation.Number, observation.TotalGiB, observation.Text, megabytes);
    }

    private static string FormatValue(ReadingUnit unit, double value, double? total, string text, bool megabytes)
    {
        if (unit == ReadingUnit.Percent)
            return string.Create(CultureInfo.InvariantCulture, $"{value:0} %");
        if (unit != ReadingUnit.GiB)
            return text;

        const double megabytesPerGiB = 1073.741824;
        double factor = megabytes ? megabytesPerGiB : 1;
        string suffix = megabytes ? "MB" : "GiB";
        return total is double capacity
            ? string.Create(CultureInfo.InvariantCulture, $"{value * factor:0} / {capacity * factor:0} {suffix}")
            : string.Create(CultureInfo.InvariantCulture, $"{value * factor:0} {suffix}");
    }

    public IReadOnlyList<SensorRow> For(Report report, Preferences preferences)
    {
        if (report == All)
            return Rows;
        if (report == Storage)
            return Rows.Where(row => row.Device.Signal == Signal.Drives && (row.Kind & (Signal.Capacity | Signal.Io)) != 0).ToArray();
        if (report == Speeds)
            return Rows.Where(row => (row.Kind & (Signal.Clocks | Signal.Io)) != 0).ToArray();
        if (report.Filter is Filter filter)
        {
            var matching = Rows.Where(row => row.Lamps.HasFlag(filter.Signal));
            return Measurements.Contains(filter)
                ? matching.OrderBy(row => row.Label.StartsWith("Core #", StringComparison.Ordinal)).ToArray()
                : matching.ToArray();
        }

        var mix = preferences.Mixes.FirstOrDefault(item => item.Id == report.Id);
        return mix is null ? [] : ForMix(mix);
    }

    public IReadOnlyList<SensorRow> ForMix(Mix mix)
    {
        var current = Rows.ToDictionary(row => row.Id);
        return mix.Sensors.Select(id => current.TryGetValue(id, out var row) ? row :
            known.TryGetValue(id, out row) ? row with { Value = "—", Observed = null, TotalGiB = null } : RestoreMissing(id)).ToArray();
    }

    public Mix DefaultMix()
    {
        var rows = new[] { Find(Signal.Cpu, "Temperature"), Find(Signal.Cpu, "Package power"),
            Find(Signal.Gpu, "Temperature"), Find(Signal.Gpu, "Board power"),
            Find(Signal.Ram, "Usage"), Find(Signal.Gpu, "VRAM used") };
        return new(Mix.DefaultId, Mix.DefaultTitle, rows.OfType<SensorRow>().Select(row => row.Id).Distinct().ToList());
    }

    private SensorRow? Find(Signal device, string label) =>
        Rows.FirstOrDefault(row => row.Device.Signal == device && row.Label == label);

    private static void Add(List<SensorRow> rows, Filter filter, string name, string identity, Metric reading, Signal kind)
    {
        var label = reading.Label;
        var id = identity + label;
        int copy = 1;
        while (rows.Any(row => row.Id == id))
            id = identity + label + " #" + ++copy;
        rows.Add(new(id, filter, name, copy == 1 ? label : $"{label} #{copy}", reading.Value, kind,
            reading.Observed, reading.Caption, reading.Unit, reading.TotalGiB));
    }

    private static SensorRow RestoreMissing(string id)
    {
        var fields = id.Split('\u001f', 4);
        var device = Devices.FirstOrDefault(filter => filter.Id == fields[0]) ?? Devices[0];
        var name = fields.Length == 4 ? fields[3] : "Unavailable sensor";
        return new(id, device, fields.Length > 1 ? fields[1] : "", name, "—", Classify(device.Signal, new(name, "—")));
    }

    private static Signal DeviceFor(string title) => title switch
    {
        "CPU" => Signal.Cpu, "GPU" => Signal.Gpu, "Integrated graphics" => Signal.Integrated,
        "RAM" => Signal.Ram, "Motherboard" => Signal.Board, "Storage" => Signal.Drives,
        "Network" => Signal.Network, _ => Signal.None
    };

    private static Signal Classify(Signal device, Metric metric)
    {
        if (metric.Label == "Memory load" && device is Signal.Gpu or Signal.Integrated)
            return Signal.Capacity | Signal.Load;
        if (metric.SourceType is SensorType type)
            return type switch
            {
                SensorType.Temperature => Signal.Temperature,
                SensorType.Voltage => Signal.Volts,
                SensorType.Power or SensorType.Current or SensorType.Energy => Signal.Power,
                SensorType.Load => Signal.Load,
                SensorType.Clock or SensorType.Frequency or SensorType.Timing => Signal.Clocks,
                SensorType.Throughput => Signal.Io,
                SensorType.Data or SensorType.SmallData when device != Signal.Drives => Signal.Capacity,
                _ => Signal.None
            };
        var label = metric.Label;
        var value = metric.Value;
        if (value.EndsWith(" °C", StringComparison.Ordinal) || label.Contains("temperature", StringComparison.OrdinalIgnoreCase))
            return Signal.Temperature;
        if (value.EndsWith(" GiB", StringComparison.Ordinal) || label is "Used" or "VRAM used" || label.EndsWith(" free", StringComparison.Ordinal))
            return Signal.Capacity;
        if (value.EndsWith(" V", StringComparison.Ordinal) || label.Contains("voltage", StringComparison.OrdinalIgnoreCase))
            return Signal.Volts;
        if (value.EndsWith(" W", StringComparison.Ordinal) || label.Contains("power", StringComparison.OrdinalIgnoreCase) || label is "PPT draw" or "PPT limit")
            return Signal.Power;
        if (label.Contains("clock", StringComparison.OrdinalIgnoreCase) || label == "Data rate")
            return Signal.Clocks;
        if (device == Signal.Network || value.EndsWith(" MiB/s", StringComparison.Ordinal) ||
            (device == Signal.Drives && (label.EndsWith(" read", StringComparison.Ordinal) ||
                label.EndsWith(" write", StringComparison.Ordinal))))
            return Signal.Io;
        if (label == "Usage" && device == Signal.Ram)
            return Signal.Capacity;
        return value.EndsWith(" %", StringComparison.Ordinal) || label == "Usage" ? Signal.Load : Signal.None;
    }
}
