using System.Runtime.InteropServices;
using System.Text;

namespace Disky;

internal sealed record GpuPowerLimit(string Name, double Watts);

internal static class NvidiaPower
{
    public static GpuPowerLimit[] QueryLimits()
    {
        try
        {
            if (nvmlInit_v2() != 0) return [];
            try
            {
                if (nvmlDeviceGetCount_v2(out uint count) != 0) return [];
                var limits = new List<GpuPowerLimit>();
                for (uint index = 0; index < count; index++)
                {
                    if (nvmlDeviceGetHandleByIndex_v2(index, out var handle) != 0) continue;
                    var name = new StringBuilder(96);
                    if (nvmlDeviceGetName(handle, name, 96) == 0 &&
                        nvmlDeviceGetEnforcedPowerLimit(handle, out uint milliwatts) == 0)
                        limits.Add(new(name.ToString(), milliwatts / 1000.0));
                }
                return limits.ToArray();
            }
            finally { nvmlShutdown(); }
        }
        catch (DllNotFoundException) { return []; }
        catch (EntryPointNotFoundException) { return []; }
    }

    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlInit_v2();
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlShutdown();
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint handle);
    [DllImport("nvml.dll", CharSet = CharSet.Ansi), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetName(nint device, StringBuilder name, uint length);
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetEnforcedPowerLimit(nint device, out uint powerLimit);
}
