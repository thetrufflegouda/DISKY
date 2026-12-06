using LibreHardwareMonitor.Hardware;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Disky;

internal enum ReadingUnit { Native, Percent, GiB }

internal sealed record Metric(string Label, string Value,
    [property: JsonIgnore] double? Observed = null,
    [property: JsonIgnore] Metric[]? Components = null,
    [property: JsonIgnore] SensorType? SourceType = null,
    [property: JsonIgnore] string? Caption = null,
    [property: JsonIgnore] ReadingUnit Unit = ReadingUnit.Native,
    [property: JsonIgnore] double? TotalGiB = null);
internal sealed record Section(string Title, string Subtitle, List<Metric> Metrics, int Column);

internal static class DashboardData
{
    public static List<Section> Build(Snapshot snapshot)
    {
        var sections = new List<Section>();
        var cpu = snapshot.Devices.FirstOrDefault(device => device.Type == HardwareType.Cpu);
        if (cpu is not null)
        {
            var sensor = new DeviceReadings(cpu);
            var metrics = new List<Metric>();
            var temperature = sensor.Take(SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core (Tdie)", "Core (Tctl)");
            var effectiveClock = sensor.Take(SensorType.Clock, "Cores (Average Effective)") / 1000;
            var packagePower = sensor.Take(SensorType.Power, "Package", "CPU Package");
            // Failed Ryzen low-level reads can turn all three measurements into zero.
            if (cpu.Name.StartsWith("AMD Ryzen", StringComparison.OrdinalIgnoreCase) &&
                temperature == 0 && effectiveClock == 0 && packagePower == 0)
                temperature = effectiveClock = packagePower = null;
            Add(metrics, "Temperature", temperature, "0", "°C");
            var ccd1 = sensor.Find(SensorType.Temperature, "CCD1 (Tdie)");
            var ccd2 = sensor.Find(SensorType.Temperature, "CCD2 (Tdie)");
            if (ccd1 is not null && ccd2 is not null)
            {
                sensor.Use(ccd1);
                sensor.Use(ccd2);
                metrics.Add(new("CCD 1 / CCD 2", $"{Format(ccd1.Value, "0")} / {Format(ccd2.Value, "0")} °C", Components:
                    [Reading("CCD 1", ccd1.Value, "0", "°C"), Reading("CCD 2", ccd2.Value, "0", "°C")]));
            }
            Add(metrics, "Usage", sensor.Take(SensorType.Load, "CPU Total"), "0.0", "%");
            Add(metrics, "Effective clock", effectiveClock, "0.00", "GHz");
            Add(metrics, "Package power", packagePower, "0.0", "W");
            AddIfPresent(metrics, "PPT draw", sensor.Take(SensorType.Power, "CPU PPT"), "0.0", "W");
            AddIfPresent(metrics, "PPT limit", sensor.Take(SensorType.Power, "PPT Limit", "PPT Max"), "0", "W");
            AddIfPresent(metrics, "PPT limit used", sensor.Take(SensorType.Load, "PPT Limit", "PPT"), "0.0", "%");
            AddIfPresent(metrics, "Core voltage", sensor.Take(SensorType.Voltage, "VDDCR", "Core (SVI3 TFN)", "Core (SVI2 TFN)", "Core (SVI3)", "CPU VCore"), "0.000", "V");
            AddIfPresent(metrics, "SoC voltage", sensor.Take(SensorType.Voltage, "VDDCR SoC", "SoC (SVI3 TFN)", "SoC (SVI2 TFN)", "SoC (SVI3)"), "0.000", "V");
            AddTelemetry(metrics, sensor.Remaining);
            sections.Add(new("CPU", cpu.Name, metrics, 0));
        }

        var memory = snapshot.Devices.FirstOrDefault(device => device.Type == HardwareType.Memory && device.Name == "Total Memory");
        var ram = new List<Metric>();
        if (memory is not null)
        {
            var sensor = new DeviceReadings(memory);
            var used = sensor.Take(SensorType.Data, "Memory Used");
            var available = sensor.Take(SensorType.Data, "Memory Available");
            var usage = sensor.Take(SensorType.Load, "Memory");
            if (used is double u)
                ram.Add(Capacity("Used", u, available is double a ? u + a : null));
            AddIfPresent(ram, "Usage", usage, "0.0", "%");
            AddIfPresent(ram, "Memory free", available, "0.0", "GiB");
        }
        Add(ram, "Data rate", snapshot.MemoryRate, "0", "MT/s");
        foreach (var dimm in snapshot.Devices.Where(device => device.Type == HardwareType.Memory && device != memory))
        {
            if (dimm.Name == "Virtual Memory")
            {
                var sensor = new DeviceReadings(dimm);
                AddIfPresent(ram, "Virtual used", sensor.Take(SensorType.Data, "Memory Used"), "0.0", "GiB");
                AddIfPresent(ram, "Virtual free", sensor.Take(SensorType.Data, "Memory Available"), "0.0", "GiB");
                AddIfPresent(ram, "Virtual load", sensor.Take(SensorType.Load, "Memory"), "0.0", "%");
                continue;
            }
            foreach (var temperature in dimm.Readings.Where(reading =>
                         reading.Type == SensorType.Temperature && reading.Name.StartsWith("DIMM #", StringComparison.Ordinal)))
                Add(ram, temperature.Name, temperature.Value, "0", "°C");
            AddTelemetry(ram, dimm.Readings.Where(reading =>
                !reading.Name.StartsWith("DIMM #", StringComparison.Ordinal) || reading.Type != SensorType.Temperature));
        }
        sections.Add(new("RAM", "", ram, 0));

        var board = snapshot.Devices.Where(device => device.Type is HardwareType.Motherboard or HardwareType.SuperIO
            or HardwareType.EmbeddedController).ToArray();
        var boardMetrics = new List<Metric>();
        foreach (var device in board)
        {
            var sensor = new DeviceReadings(device);
            foreach (var reading in device.Readings)
            {
                if (reading.Type == SensorType.Temperature &&
                    (reading.Name is "Motherboard" or "System" or "Chipset" or "VRM" or "VRM MOS" ||
                     reading.Name.StartsWith("Temperature #", StringComparison.Ordinal)))
                {
                    sensor.Use(reading);
                    Add(boardMetrics, reading.Name, reading.Value, "0", "°C");
                }

                if (reading.Type == SensorType.Voltage &&
                    reading.Name is "+12V" or "+5V" or "+3.3V" or "CPU VCore" or "Vcore" or "CPU SOC")
                {
                    sensor.Use(reading);
                    Add(boardMetrics, reading.Name, reading.Value, "0.000", "V");
                }
            }
            AddTelemetry(boardMetrics, sensor.Remaining);
        }
        sections.Add(new("Motherboard", "", boardMetrics.DistinctBy(metric => metric.Label).ToList(), 2));

        var network = new List<Metric>();
        Add(network, "Download", snapshot.Download, "0.00", "Mbps");
        Add(network, "Upload", snapshot.Upload, "0.00", "Mbps");
        sections.Add(new("Network", "", network, 0));

        foreach (var gpu in snapshot.Devices.Where(device => device.Type is HardwareType.GpuNvidia or HardwareType.GpuAmd
                     or HardwareType.GpuIntel).OrderBy(device => device.Type != HardwareType.GpuNvidia))
        {
            var sensor = new DeviceReadings(gpu);
            var metrics = new List<Metric>();
            AddIfPresent(metrics, "Temperature", sensor.Take(SensorType.Temperature, "GPU Core"), "0", "°C");
            AddIfPresent(metrics, "Hot spot", sensor.Take(SensorType.Temperature, "GPU Hot Spot"), "0", "°C");
            Add(metrics, "Usage", sensor.Take(SensorType.Load, "GPU Core", "GPU"), "0.0", "%");
            Add(metrics, "Core clock", sensor.Take(SensorType.Clock, "GPU Core") / 1000, "0.00", "GHz");
            AddIfPresent(metrics, "Board power", sensor.Take(SensorType.Power, "GPU Package"), "0.0", "W");
            var powerLimit = snapshot.GpuPowerLimits.FirstOrDefault(limit =>
                gpu.Name.Contains(limit.Name, StringComparison.OrdinalIgnoreCase) ||
                limit.Name.Contains(gpu.Name, StringComparison.OrdinalIgnoreCase));
            AddIfPresent(metrics, "Power limit", powerLimit?.Watts, "0", "W");
            AddIfPresent(metrics, "Core voltage", sensor.Take(SensorType.Voltage, "GPU Core Voltage", "GPU Core"), "0.000", "V");
            AddIfPresent(metrics, "VRAM temperature", sensor.Take(SensorType.Temperature, "GPU Memory Junction", "GPU Memory"), "0", "°C");
            var used = sensor.Find(SensorType.SmallData, "GPU Memory Used");
            var total = sensor.Find(SensorType.SmallData, "GPU Memory Total");
            if (used is not null && total is not null && total.Value > 0)
            {
                sensor.Use(used);
                sensor.Use(total);
                metrics.Add(Capacity("VRAM used", used.Value / 1024, total.Value / 1024));
                var usePercent = sensor.Take(SensorType.Load, "GPU Memory") ?? 100 * used.Value / total.Value;
                metrics.Add(Percent("Memory load", usePercent));
            }
            AddIfPresent(metrics, "VRAM clock", sensor.Take(SensorType.Clock, "GPU Memory") / 1000, "0.00", "GHz");
            AddTelemetry(metrics, sensor.Remaining.Where(reading => !reading.Name.StartsWith("D3D ", StringComparison.Ordinal) ||
                reading.Name == "D3D Shared Memory Used"));
            sections.Add(new(gpu.Type == HardwareType.GpuNvidia ? "GPU" : "Integrated graphics", gpu.Name, metrics, 1));
        }

        var storage = new List<Metric>();
        foreach (var volume in snapshot.Volumes.OrderBy(volume => volume.Letter))
        {
            storage.Add(Capacity($"{volume.Letter} free", volume.Free, volume.Capacity, "0"));
            storage.Add(new($"{volume.Letter} read / write",
                $"{Format(volume.Read, "0.0")} / {Format(volume.Write, "0.0")} MiB/s", Components:
                [Reading($"{volume.Letter} read", volume.Read, "0.0", "MiB/s"),
                 Reading($"{volume.Letter} write", volume.Write, "0.0", "MiB/s")]));
        }

        sections.Add(new("Storage", "", storage, 2));
        int driveNumber = 0;
        foreach (var drive in snapshot.Devices.Where(device => device.Type == HardwareType.Storage))
        {
            var sensor = new DeviceReadings(drive);
            AddIfPresent(storage, drive.Name, sensor.Take(SensorType.Temperature, "Temperature", "Composite Temperature")
                ?? sensor.Take(SensorType.Temperature), "0", "°C");
            var driveMetrics = new List<Metric>();
            AddTelemetry(driveMetrics, sensor.Remaining, $"D{++driveNumber} ");
            if (driveMetrics.Count != 0)
                sections.Add(new("Storage", drive.Name, driveMetrics, 2));
        }
        return sections;
    }

    private sealed class DeviceReadings(Device device)
    {
        private readonly HashSet<(SensorType Type, string Name)> used = [];

        public IEnumerable<Reading> Remaining => device.Readings.Where(sensor => !used.Contains((sensor.Type, sensor.Name)));

        public Reading? Find(SensorType type, params string[] names)
        {
            if (names.Length == 0)
                return device.Readings.FirstOrDefault(sensor => sensor.Type == type);
            foreach (string name in names)
            {
                var sensor = device.Readings.FirstOrDefault(reading => reading.Type == type &&
                    reading.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (sensor is not null)
                    return sensor;
            }
            return null;
        }

        public void Use(Reading reading) => used.Add((reading.Type, reading.Name));

        public double? Take(SensorType type, params string[] names)
        {
            var sensor = Find(type, names);
            if (sensor is null)
                return null;
            Use(sensor);
            return sensor.Value;
        }
    }

    internal static void AddTelemetry(List<Metric> metrics, IEnumerable<Reading> readings, string prefix = "")
    {
        var labels = metrics.Select(metric => metric.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var reading in readings.OrderBy(reading => reading.Name.Contains("Core #", StringComparison.Ordinal)))
        {
            if (!double.IsFinite(reading.Value) || TelemetryFormat(reading) is not { } format)
                continue;
            string label = TelemetryLabel(reading);
            if (!labels.Add(label))
                continue;
            metrics.Add(Reading(label, format.Value, format.Number, format.Unit) with
            {
                SourceType = reading.Type,
                Caption = prefix.Length == 0 ? null : prefix + label
            });
        }
    }

    private static (double Value, string Number, string Unit)? TelemetryFormat(Reading reading) => reading.Type switch
    {
        SensorType.Voltage => (reading.Value, "0.000", "V"),
        SensorType.Current => (reading.Value, "0.00", "A"),
        SensorType.Power => (reading.Value, "0.0", "W"),
        SensorType.Clock => (reading.Value / 1000, "0.00", "GHz"),
        SensorType.Temperature => (reading.Value, "0", "°C"),
        SensorType.Load or SensorType.Control or SensorType.Level or SensorType.Humidity => (reading.Value, "0.0", "%"),
        SensorType.Frequency => (reading.Value, "0.0", "Hz"),
        SensorType.Fan => (reading.Value, "0", "RPM"),
        SensorType.Flow => (reading.Value, "0.0", "L/h"),
        SensorType.Data => (reading.Value, "0.0", "GiB"),
        SensorType.SmallData => (reading.Value / 1024, "0.00", "GiB"),
        SensorType.Throughput => (reading.Value / 1048576, "0.00", "MiB/s"),
        SensorType.TimeSpan => (reading.Value / 3600, "0.0", "h"),
        SensorType.Timing => (reading.Value, "0.0", "ns"),
        SensorType.Energy => (reading.Value / 1000, "0.00", "Wh"),
        SensorType.Noise => (reading.Value, "0.0", "dBA"),
        _ => null
    };

    private static string TelemetryLabel(Reading reading)
    {
        string name = reading.Name.StartsWith("GPU ", StringComparison.Ordinal) ? reading.Name[4..] : reading.Name;
        name = name.Replace("(Effective)", "eff", StringComparison.Ordinal)
            .Replace("(SMU)", "", StringComparison.Ordinal).Trim();
        if (name.StartsWith("CPU Core", StringComparison.Ordinal))
            name = name[4..];
        if (name == "D3D Shared Memory Used")
            name = "Shared mem used";

        return reading.Type switch
        {
            SensorType.Voltage when !name.Contains("VID", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("volt", StringComparison.OrdinalIgnoreCase) && !name.EndsWith('V') => $"{name} V",
            SensorType.Current when !name.Contains("current", StringComparison.OrdinalIgnoreCase) => $"{name} A",
            SensorType.Temperature when !name.Contains("temp", StringComparison.OrdinalIgnoreCase) => $"{name} temp",
            SensorType.Clock when !name.Contains("clock", StringComparison.OrdinalIgnoreCase) => $"{name} clk",
            SensorType.Power when !name.Contains("power", StringComparison.OrdinalIgnoreCase) => $"{name} power",
            SensorType.Load => $"{name} load",
            SensorType.Control => $"{name} duty",
            _ => name
        };
    }

    private static string Format(double? value, string format) =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "—";
    internal static Metric Capacity(string label, double value, double? total = null, string format = "0.0") =>
        total is double size
            ? new(label, $"{Format(value, format)} / {Format(size, format)} GiB", value, Unit: ReadingUnit.GiB, TotalGiB: size)
            : Reading(label, value, format, "GiB");

    internal static Metric Percent(string label, double value) => Reading(label, value, "0.0", "%");

    private static Metric Reading(string label, double? value, string format, string unit) =>
        new(label, value.HasValue ? $"{Format(value, format)} {unit}" : "—", value, Unit: unit switch
        {
            "%" => ReadingUnit.Percent,
            "GiB" => ReadingUnit.GiB,
            _ => ReadingUnit.Native
        });

    private static void Add(List<Metric> list, string label, double? value, string format, string unit) =>
        list.Add(Reading(label, value, format, unit));
    private static void AddIfPresent(List<Metric> list, string label, double? value, string format, string unit)
    {
        if (value.HasValue) Add(list, label, value, format, unit);
    }
}
