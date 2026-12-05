using LibreHardwareMonitor.Hardware;
using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;

namespace Disky;

internal sealed class SensorReader : IDisposable
{
    private readonly Computer computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsMotherboardEnabled = true,
        IsStorageEnabled = true,
    };

    private readonly HashSet<Guid> physicalInterfaces;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Dictionary<string, (long Received, long Sent)> lastNetwork = new();
    private double lastNetworkTime;
    private readonly double? memoryRate;

    public SensorReader()
    {
        computer.Open();
        physicalInterfaces = Query(
            "SELECT GUID FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE",
            row => Guid.TryParse(row["GUID"] as string, out var guid) ? guid : Guid.Empty).ToHashSet();

        var speeds = Query("SELECT ConfiguredClockSpeed FROM Win32_PhysicalMemory",
            row => Convert.ToDouble(row["ConfiguredClockSpeed"])).Where(speed => speed > 0).ToArray();
        memoryRate = speeds.Length > 0 ? speeds.Min() : null;
    }

    public Snapshot Sample()
    {
        var devices = new List<Device>();
        foreach (var hardware in computer.Hardware)
            ReadHardware(hardware, devices);

        var rates = Query("SELECT Name, DiskReadBytesPersec, DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk",
            row => (Name: (string)row["Name"], Read: Convert.ToDouble(row["DiskReadBytesPersec"]),
                Write: Convert.ToDouble(row["DiskWriteBytesPersec"])))
            .ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);

        var volumes = new List<Volume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
                    continue;

                var letter = drive.Name.TrimEnd('\\');
                bool hasRate = rates.TryGetValue(letter, out var rate);
                double? read = hasRate ? rate.Read / 1048576 : null;
                double? write = hasRate ? rate.Write / 1048576 : null;
                volumes.Add(new(letter, drive.AvailableFreeSpace / 1073741824.0,
                    drive.TotalSize / 1073741824.0, read, write));
            }
            catch (IOException) { /* A removable volume can disappear during the sample. */ }
            catch (UnauthorizedAccessException) { /* An inaccessible volume has no usable statistics. */ }
        }

        var now = clock.Elapsed.TotalSeconds;
        var currentNetwork = new Dictionary<string, (long Received, long Sent)>();
        double received = 0, sent = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                !Guid.TryParse(adapter.Id, out var id) || !physicalInterfaces.Contains(id))
                continue;

            try
            {
                var stats = adapter.GetIPStatistics();
                currentNetwork[adapter.Id] = (stats.BytesReceived, stats.BytesSent);
                if (lastNetwork.TryGetValue(adapter.Id, out var previous))
                {
                    received += Math.Max(0, stats.BytesReceived - previous.Received);
                    sent += Math.Max(0, stats.BytesSent - previous.Sent);
                }
            }
            catch (NetworkInformationException) { /* The adapter can disconnect between polls. */ }
        }

        var elapsed = now - lastNetworkTime;
        var hasNetworkBaseline = lastNetworkTime > 0 && elapsed > 0 && physicalInterfaces.Any(id => id != Guid.Empty);
        lastNetworkTime = now;
        lastNetwork = currentNetwork;
        return new(DateTime.Now, devices, volumes, memoryRate, NvidiaPower.QueryLimits(),
            hasNetworkBaseline ? received * 8 / elapsed / 1e6 : null,
            hasNetworkBaseline ? sent * 8 / elapsed / 1e6 : null);
    }

    private static void ReadHardware(IHardware hardware, List<Device> devices)
    {
        hardware.Update();
        if (hardware.Sensors.Length > 0)
            devices.Add(new(hardware.Name, hardware.HardwareType,
                hardware.Sensors.Where(sensor => sensor.Value is float value && float.IsFinite(value))
                    .Select(sensor => new Reading(sensor.Name, sensor.SensorType, sensor.Value!.Value)).ToArray()));

        foreach (var child in hardware.SubHardware)
            ReadHardware(child, devices);
    }

    private static T[] Query<T>(string query, Func<ManagementBaseObject, T> select)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            searcher.Options.Timeout = TimeSpan.FromSeconds(2);
            using var result = searcher.Get();
            return result.Cast<ManagementBaseObject>().Select(select).ToArray();
        }
        catch (ManagementException) { return []; }
        catch (System.Runtime.InteropServices.COMException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    public void Dispose() => computer.Close();
}

internal sealed record Reading(string Name, SensorType Type, double Value);
internal sealed record Device(string Name, HardwareType Type, Reading[] Readings);
internal sealed record Volume(string Letter, double Free, double Capacity, double? Read, double? Write);
internal sealed record Snapshot(DateTime Time, IReadOnlyList<Device> Devices, IReadOnlyList<Volume> Volumes,
    double? MemoryRate, GpuPowerLimit[] GpuPowerLimits, double? Download, double? Upload);
