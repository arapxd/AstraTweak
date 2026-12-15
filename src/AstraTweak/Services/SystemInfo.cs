using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static AstraTweak.Services.NativeMethods;

namespace AstraTweak.Services;

public static class SystemInfo
{
    private static readonly string CpuRaw = ReadCpuName();
    private static readonly string GpuRaw = ReadGpuName();

    public static string OsName { get; } = ReadOsName();
    public static string CpuName => CpuRaw.Length > 0 ? CpuRaw : Loc.T("Bilinmiyor");
    public static string GpuName => GpuRaw.Length > 0 ? GpuRaw : Loc.T("Bilinmiyor");
    public static ulong RamTotalBytes { get; } = GetRam().Total;
    public static string RamTotal { get; } = FormatRam(RamTotalBytes);
    public static string DiskFree => ReadDiskFree();
    public static string ProfileKey { get; } = DetectProfile();
    public static string ProfileName { get; } = ProfileKey switch
    {
        "win11" => "Windows 11",
        "win10" => "Windows 10",
        "win8" => "Windows 8",
        _ => "Windows 7"
    };

    public static string Uptime => FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64));

    private static string FormatUptime(TimeSpan t)
    {
        if (t.TotalDays >= 1) return Loc.F("{0} gün {1} sa", (int)t.TotalDays, t.Hours);
        if (t.TotalHours >= 1) return Loc.F("{0} sa {1} dk", t.Hours, t.Minutes);
        return Loc.F("{0} dk", Math.Max(1, t.Minutes));
    }

    private static int Build => Environment.OSVersion.Version.Build;

    private static string DetectProfile()
    {
        var build = Build;
        if (build >= 22000) return "win11";
        if (build >= 10240) return "win10";
        if (build >= 9200) return "win8";
        return "win7";
    }

    private static string ReadOsName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var name = key?.GetValue("ProductName") as string ?? "Windows";
            if (Build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            return name;
        }
        catch
        {
            return "Windows";
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string ReadGpuName()
    {
        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (baseKey is null) return "";

            foreach (var sub in baseKey.GetSubKeyNames())
            {
                if (sub.Length != 4 || !int.TryParse(sub, out _)) continue;
                using var key = baseKey.OpenSubKey(sub);
                if (key?.GetValue("DriverDesc") is string desc && !string.IsNullOrWhiteSpace(desc))
                {
                    return desc;
                }
            }
        }
        catch
        {
            // ignored
        }

        return "";
    }

    private static (ulong Total, ulong Avail) GetRam()
    {
        var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref mem) ? (mem.TotalPhys, mem.AvailPhys) : (0, 0);
    }

    private static string FormatRam(ulong bytes)
    {
        var gb = bytes / 1024.0 / 1024.0 / 1024.0;
        return gb <= 0 ? "—" : $"{gb:0.#} GB";
    }

    private static string ReadDiskFree()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            return Loc.F("{0} GB boş", (drive.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0).ToString("0", Loc.Culture));
        }
        catch
        {
            return "—";
        }
    }
}
