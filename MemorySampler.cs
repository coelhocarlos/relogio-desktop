using System.Runtime.InteropServices;

namespace RelogioDesktop;

internal readonly record struct MemorySample(float Percent, ulong UsedBytes, ulong TotalBytes);

internal sealed class MemorySampler
{
    public MemorySample Sample()
    {
        var status = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
        };

        if (!NativeMethods.GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
        {
            return new MemorySample(0f, 0, 0);
        }

        ulong used = status.ullTotalPhys > status.ullAvailPhys
            ? status.ullTotalPhys - status.ullAvailPhys
            : 0;

        float percent = (float)Math.Clamp(
            used * 100d / status.ullTotalPhys,
            0d,
            100d);

        return new MemorySample(percent, used, status.ullTotalPhys);
    }
}
