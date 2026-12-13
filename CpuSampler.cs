using System.Runtime.InteropServices;

namespace RelogioDesktop;

internal sealed class CpuSampler
{
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private bool _hasPrevious;

    public CpuSampler()
    {
        TryReadTimes(out _previousIdle, out _previousKernel, out _previousUser, out _hasPrevious);
    }

    /// <summary>
    /// Retorna o uso total da CPU (0 a 100) desde a chamada anterior.
    /// </summary>
    public float Sample()
    {
        if (!TryReadTimes(out ulong idle, out ulong kernel, out ulong user, out bool read) || !read)
        {
            return 0f;
        }

        if (!_hasPrevious)
        {
            _previousIdle = idle;
            _previousKernel = kernel;
            _previousUser = user;
            _hasPrevious = true;
            return 0f;
        }

        ulong idleDelta = idle - _previousIdle;
        ulong kernelDelta = kernel - _previousKernel;
        ulong userDelta = user - _previousUser;

        _previousIdle = idle;
        _previousKernel = kernel;
        _previousUser = user;

        // O tempo de kernel inclui o tempo ocioso.
        ulong total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0f;
        }

        double busy = total > idleDelta ? (double)(total - idleDelta) : 0d;
        double percentage = busy * 100d / total;

        return (float)Math.Clamp(percentage, 0d, 100d);
    }

    private static bool TryReadTimes(
        out ulong idle,
        out ulong kernel,
        out ulong user,
        out bool success)
    {
        idle = 0;
        kernel = 0;
        user = 0;
        success = GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

        if (!success)
        {
            return false;
        }

        idle = ToUInt64(idleTime);
        kernel = ToUInt64(kernelTime);
        user = ToUInt64(userTime);
        return true;
    }

    private static ulong ToUInt64(FileTime value)
    {
        return ((ulong)value.HighDateTime << 32) | value.LowDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FileTime lpIdleTime,
        out FileTime lpKernelTime,
        out FileTime lpUserTime);
}
