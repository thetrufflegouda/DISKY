using LibreHardwareMonitor.Hardware;

namespace Disky;

internal static class Study
{
    private static IReadOnlyList<Section> Sample(
        Metric cpu, Metric gpu, Metric package, Metric gpuPower, Metric ramLoad, Metric vram) =>
    [
        WithTelemetry(new("CPU", "Study CPU", [cpu,
            new("CCD 1 / CCD 2", "38 / 59 °C", Components:
                [Temperature("CCD 1", 38), Temperature("CCD 2", 59.1)]),
            new("Usage", "2.1 %", 2.1), new("Effective clock", "2.80 GHz", 2.80), package,
            new("Core voltage", "1.245 V", 1.245)], 0),
            new("SoC", SensorType.Voltage, 1.19), new("CPU Core Max", SensorType.Load, 18.7),
            new("Core #1 VID", SensorType.Voltage, 1.264), new("Core #2 VID", SensorType.Voltage, 1.212),
            new("Core #1 (Effective)", SensorType.Clock, 4310), new("Core #1 (SMU)", SensorType.Power, 4.7)),
        WithTelemetry(new("GPU", "Study GPU", [gpu, Temperature("Hot spot", 34.5), new("Usage", "3.1 %", 3.1),
            new("Core clock", "0.50 GHz", .5), gpuPower, new("Power limit", "245 W", 245),
            new("Core voltage", "0.940 V", .94), Temperature("VRAM temperature", 33),
            vram, new("VRAM clock", "0.81 GHz", .81)], 1),
            new("GPU Fan 1", SensorType.Fan, 904), new("GPU Fan 2", SensorType.Fan, 883),
            new("GPU Fan 1", SensorType.Control, 32), new("GPU Memory Controller", SensorType.Load, 7.2),
            new("GPU Video Engine", SensorType.Load, 4.8), new("GPU PCIe Rx", SensorType.Throughput, 3686400)),
        WithTelemetry(new("Integrated graphics", "Study iGPU", [new("Usage", "0.0 %", 0),
            new("Core clock", "0.60 GHz", .6)], 1), new("GPU SoC", SensorType.Voltage, .897),
            new("GPU VR SoC", SensorType.Temperature, 28.1)),
        new("RAM", "", [new("Used", "51.9 / 63.2 GiB", 51.9), ramLoad, new("Data rate", "4,800 MT/s", 4800),
            Temperature("DIMM #1", 36), Temperature("DIMM #3", 37), new("Memory free", "11.3 GiB", 11.3),
            new("Virtual load", "54.0 %", 54)], 0),
        WithTelemetry(new("Motherboard", "", [new("Vcore", "1.160 V", 1.16), new("+3.3V", "3.344 V", 3.344),
            Temperature("Temperature #1", 39), Temperature("Temperature #2", 31),
            Temperature("Temperature #3", 48)], 2), new("+12V", SensorType.Voltage, 12.08),
            new("Chipset", SensorType.Temperature, 48.4), new("CPU Fan", SensorType.Fan, 795)),
        new("Storage", "", [new("C: free", "1160 / 3726 GiB", 1160),
            new("C: read / write", "0.0 / 1.5 MiB/s", Components:
                [new("C: read", "0.0 MiB/s", 0), new("C: write", "1.5 MiB/s", 1.5)]),
            new("D: free", "475 / 3601 GiB", 475),
            new("D: read / write", "0.0 / 0.0 MiB/s", Components:
                [new("D: read", "0.0 MiB/s", 0), new("D: write", "0.0 MiB/s", 0)]),
            Temperature("System SSD", 41), Temperature("Media SSD", 33)], 2),
        WithTelemetry(new("Storage", "Study SSD", [], 2), new("SSD health", SensorType.Level, 98),
            new("Power-on time", SensorType.TimeSpan, 487 * 3600)),
        new("Network", "", [new("Download", "0.05 Mbps", .05), new("Upload", "0.06 Mbps", .06)], 0)
    ];

    private static Section WithTelemetry(Section section, params Reading[] readings)
    {
        DashboardData.AddTelemetry(section.Metrics, readings);
        return section;
    }

    private static Metric Temperature(string label, double value) => new(label, $"{value:0} °C", value);

    public static IReadOnlyList<Section> Sections => Sample(Temperature("Temperature", 51.4),
        Temperature("Temperature", 26), new("Package power", "49.4 W", 49.4),
        new("Board power", "31.4 W", 31.4), new("Usage", "82.1 %", 82.1),
        new("VRAM used", "10.9 / 12.0 GiB · 91%", 10.9));

    public static void Load(DiskyWindow app)
    {
        app.ApplySections(Sample(Temperature("Temperature", 42.8), Temperature("Temperature", 24.1),
            new("Package power", "34.8 W", 34.8), new("Board power", "18.6 W", 18.6),
            new("Usage", "72.5 %", 72.5), new("VRAM used", "7.2 / 12.0 GiB · 60%", 7.2)));
        app.ApplySections(Sample(Temperature("Temperature", 69.2), Temperature("Temperature", 58.4),
            new("Package power", "108.1 W", 108.1), new("Board power", "168.9 W", 168.9),
            new("Usage", "90.4 %", 90.4), new("VRAM used", "11.5 / 12.0 GiB · 96%", 11.5)));
        app.ApplySections(Sections);
    }
}
