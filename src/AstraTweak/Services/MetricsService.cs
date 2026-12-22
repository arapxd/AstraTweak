using System.Runtime.InteropServices;

namespace AstraTweak.Services;

public sealed class MetricsService : IDisposable
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuSample;

    private IntPtr _query;
    private IntPtr _diskCounter;
    private IntPtr _netCounter;
    private IntPtr _gpuCounter;
    private readonly bool _pdhReady;

    public MetricsService()
    {
        try
        {
            if (PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out _query) == 0)
            {
                PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out _diskCounter);
                PdhAddEnglishCounter(_query, @"\Network Interface(*)\Bytes Total/sec", IntPtr.Zero, out _netCounter);
                PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpuCounter);
                PdhCollectQueryData(_query); // prime
                _pdhReady = _diskCounter != IntPtr.Zero || _netCounter != IntPtr.Zero || _gpuCounter != IntPtr.Zero;
            }
        }
        catch
        {
            _pdhReady = false;
        }
    }

    public MetricSnapshot Sample()
    {
        return new MetricSnapshot(ReadCpu(), ReadRam(), ReadDisk(), ReadNetwork(), ReadGpu());
    }

    private double ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var i = ToUInt64(idle);
        var k = ToUInt64(kernel);
        var u = ToUInt64(user);

        if (!_hasCpuSample)
        {
            _prevIdle = i; _prevKernel = k; _prevUser = u; _hasCpuSample = true;
            return 0;
        }

        var idleDelta = i - _prevIdle;
        var kernelDelta = k - _prevKernel;
        var userDelta = u - _prevUser;
        _prevIdle = i; _prevKernel = k; _prevUser = u;

        var total = kernelDelta + userDelta;
        if (total == 0) return 0;
        return Math.Clamp((1.0 - (double)idleDelta / total) * 100.0, 0, 100);
    }

    private static double ReadRam()
    {
        var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref mem) ? mem.MemoryLoad : 0;
    }

    private double ReadDisk()
    {
        if (!_pdhReady || _query == IntPtr.Zero || _diskCounter == IntPtr.Zero) return 0;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return 0;
            var idle = ReadCounterDouble(_diskCounter);
            return Math.Clamp(100.0 - idle, 0, 100);
        }
        catch { return 0; }
    }

    private double ReadGpu()
    {
        if (!_pdhReady || _query == IntPtr.Zero || _gpuCounter == IntPtr.Zero) return 0;
        try
        {
            PdhCollectQueryData(_query);
            return Math.Clamp(ReadCounterMax(_gpuCounter), 0, 100);
        }
        catch { return 0; }
    }

    private static double ReadCounterMax(IntPtr counter)
    {
        uint bufferSize = 0;
        uint itemCount = 0;
        var status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status != PdhMoreData || bufferSize == 0) return ReadCounterDouble(counter);
        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bufferSize, ref itemCount, buffer);
            if (status != 0) return 0;
            double max = 0;
            var itemSize = Marshal.SizeOf<PdhFmtCountervalueItemDouble>();
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCountervalueItemDouble>(buffer + i * itemSize);
                if (item.FmtValue.Status is 0 or 1)
                {
                    var v = item.FmtValue.Value;
                    if (!double.IsNaN(v) && !double.IsInfinity(v) && v > max) max = v;
                }
            }
            return max;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private double ReadNetwork()
    {
        if (!_pdhReady || _query == IntPtr.Zero || _netCounter == IntPtr.Zero) return 0;
        try
        {
            return Math.Max(0, ReadCounterSum(_netCounter) / 1024.0);
        }
        catch { return 0; }
    }

    private static double ReadCounterDouble(IntPtr counter)
    {
        var size = (uint)Marshal.SizeOf<PdhFmtCountervalueDouble>();
        var status = PdhGetFormattedCounterValue(counter, PdhFmtDouble, out _, out var value);
        if (status != 0) return 0;
        return double.IsNaN(value.Value) || double.IsInfinity(value.Value) ? 0 : value.Value;
    }

    private static double ReadCounterSum(IntPtr counter)
    {
        uint bufferSize = 0;
        uint itemCount = 0;
        var status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status != PdhMoreData || bufferSize == 0) return ReadCounterDouble(counter);

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bufferSize, ref itemCount, buffer);
            if (status != 0) return 0;

            double total = 0;
            var itemSize = Marshal.SizeOf<PdhFmtCountervalueItemDouble>();
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCountervalueItemDouble>(buffer + i * itemSize);
                if (item.FmtValue.Status is 0 or 1)
                {
                    var v = item.FmtValue.Value;
                    if (!double.IsNaN(v) && !double.IsInfinity(v)) total += v;
                }
            }
            return total;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }

    private static ulong ToUInt64(FileTime ft) => ((ulong)ft.HighDateTime << 32) | ft.LowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint LowDateTime; public uint HighDateTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCountervalueDouble
    {
        public uint Status;
        public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCountervalueItemDouble
    {
        public IntPtr Name;
        public PdhFmtCountervalueDouble FmtValue;
    }

    private const uint PdhFmtDouble = 0x00000200;
    private const int PdhMoreData = unchecked((int)0x800007D2);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("pdh.dll")]
    private static extern int PdhOpenQuery(IntPtr dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFmtCountervalueDouble value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);
}
