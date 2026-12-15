using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraTweak.Models;
using Microsoft.Win32;

namespace AstraTweak.Services;

/// <summary>Reads startup entries and toggles them through the StartupApproved registry keys Task Manager uses.</summary>
public static class StartupService
{
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public static List<StartupEntry> Read()
    {
        var entries = new List<StartupEntry>();

        void ReadKey(RegistryKey hive, string runPath, string approvedPath, string sourceKey)
        {
            try
            {
                using var key = hive.OpenSubKey(runPath);
                if (key is null) return;
                foreach (var name in key.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var command = key.GetValue(name) as string ?? "";
                    var entry = new StartupEntry
                    {
                        Name = name,
                        Command = command,
                        Source = Loc.T(sourceKey),
                        Hive = hive,
                        RunPath = runPath,
                        ApprovedPath = approvedPath,
                        ValueName = name,
                        Enabled = IsEnabled(hive, approvedPath, name)
                    };
                    entry.Icon = LoadIcon(command);
                    entry.Impact = ComputeImpact(entry);
                    entries.Add(entry);
                }
            }
            catch
            {
                // access denied keys are skipped
            }
        }

        ReadKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run",
            $@"{ApprovedRoot}\Run", "Kullanıcı");
        ReadKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run",
            $@"{ApprovedRoot}\Run", "Sistem");
        ReadKey(Registry.LocalMachine, @"Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Run",
            $@"{ApprovedRoot}\Run32", "Sistem");

        void ReadFolder(string folder, RegistryKey hive, string sourceKey)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    var ext = Path.GetExtension(file);
                    if (ext is not (".lnk" or ".url" or ".exe" or ".bat")) continue;
                    var fileName = Path.GetFileName(file);
                    var entry = new StartupEntry
                    {
                        Name = Path.GetFileNameWithoutExtension(file),
                        Command = file,
                        Source = Loc.T(sourceKey),
                        Hive = hive,
                        RunPath = folder,
                        ApprovedPath = $@"{ApprovedRoot}\StartupFolder",
                        ValueName = fileName,
                        Enabled = IsEnabled(hive, $@"{ApprovedRoot}\StartupFolder", fileName)
                    };
                    entry.Icon = LoadIcon(file);
                    entry.Impact = ComputeImpact(entry);
                    entries.Add(entry);
                }
            }
            catch
            {
                // unreadable folder entries are skipped
            }
        }

        ReadFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Registry.CurrentUser, "Başlangıç");
        ReadFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            Registry.LocalMachine, "Başlangıç");

        return entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool TrySetEnabled(StartupEntry entry, bool enabled, out string error)
    {
        error = "";
        try
        {
            using var key = entry.Hive.CreateSubKey(entry.ApprovedPath, writable: true);
            if (key is null)
            {
                error = Loc.T("Bu girdiyi değiştirmek için yönetici izni gerekiyor.");
                return false;
            }

            // Task Manager format: 4-byte state + 8-byte FILETIME. 0x02 enabled, 0x03 disabled.
            var data = new byte[12];
            data[0] = enabled ? (byte)2 : (byte)3;
            if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            key.SetValue(entry.ValueName, data, RegistryValueKind.Binary);
            entry.Enabled = enabled;
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            error = Loc.T("Bu girdiyi değiştirmek için yönetici izni gerekiyor.");
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string ComputeImpact(StartupEntry e)
    {
        if (!e.Enabled) return "Düşük";
        var name = (e.Name ?? "").ToLowerInvariant();
        var cmd = (e.Command ?? "").ToLowerInvariant();
        string[] low = ["securityhealth", "windows security", "onedrive", "defender", "microsoft", "edgeupdate"];
        if (low.Any(x => name.Contains(x) || cmd.Contains(x))) return "Düşük";
        if (e.Source == "Sistem" || e.Source == Loc.T("Sistem")) return "Yüksek";
        return "Orta";
    }

    private static bool IsEnabled(RegistryKey hive, string approvedPath, string valueName)
    {
        try
        {
            using var key = hive.OpenSubKey(approvedPath);
            if (key?.GetValue(valueName) is not byte[] { Length: > 0 } raw) return true;
            return (raw[0] & 1) == 0;
        }
        catch
        {
            return true;
        }
    }

    private static ImageSource? LoadIcon(string commandOrPath)
    {
        try
        {
            var path = ExtractExePath(commandOrPath);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var sh = new SHFILEINFO();
            var res = SHGetFileInfo(path, 0, ref sh, (uint)System.Runtime.InteropServices.Marshal.SizeOf(sh), SHGFI_ICON | SHGFI_SMALLICON);
            if (res == IntPtr.Zero || sh.hIcon == IntPtr.Zero) return null;
            try
            {
                var img = Imaging.CreateBitmapSourceFromHIcon(sh.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                img.Freeze();
                return img;
            }
            finally { DestroyIcon(sh.hIcon); }
        }
        catch { return null; }
    }

    private static string? ExtractExePath(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.StartsWith('"'))
        {
            var end = v.IndexOf('"', 1);
            if (end > 1) return v.Substring(1, end - 1);
        }
        if (File.Exists(v)) return v;
        var lower = v.ToLowerInvariant();
        var exeIdx = lower.IndexOf(".exe");
        if (exeIdx >= 0)
        {
            var candidate = v.Substring(0, exeIdx + 4).Trim('"');
            if (File.Exists(candidate)) return candidate;
        }
        var space = v.IndexOf(' ');
        if (space > 0)
        {
            var candidate = v.Substring(0, space);
            if (File.Exists(candidate)) return candidate;
        }
        return v;
    }

    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_SMALLICON = 0x1;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
