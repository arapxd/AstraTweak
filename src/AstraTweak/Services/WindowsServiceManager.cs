using System.Diagnostics;
using Microsoft.Win32;

namespace AstraTweak.Services;

public static class WindowsServiceManager
{
    public static bool Exists(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
        return key is not null;
    }

    /// <summary>Returns true when the service is enabled (not Disabled start type).</summary>
    public static bool IsEnabled(string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            if (key is null) return false;
            var start = key.GetValue("Start");
            return start is int i && i != 4; // 4 = Disabled
        }
        catch { return false; }
    }

    public static bool IsRunning(string name)
    {
        var r = Exec("sc.exe", $"query \"{name}\"");
        return r.output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    public static (bool ok, string message) SetEnabled(string name, bool enabled)
    {
        if (!Exists(name)) return (false, Loc.T("Servis bulunamadı."));
        var mode = enabled ? "demand" : "disabled";
        var r = Exec("sc.exe", $"config \"{name}\" start= {mode}");
        if (r.exitCode != 0 && !r.output.Contains("SUCCESS", StringComparison.OrdinalIgnoreCase))
            return (false, r.output.Length > 0 ? r.output : Loc.T("Servis yapılandırılamadı. Yönetici izni gerekebilir."));

        if (!enabled) Exec("sc.exe", $"stop \"{name}\"");
        else Exec("sc.exe", $"start \"{name}\"");
        return (true, Loc.T(enabled ? "Servis etkinleştirildi." : "Servis devre dışı bırakıldı."));
    }

    private static (int exitCode, string output) Exec(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (-1, "");
            var text = (p.StandardOutput.ReadToEnd() + " " + p.StandardError.ReadToEnd()).Trim();
            p.WaitForExit(15000);
            return (p.ExitCode, text.Length > 250 ? text[..250] : text);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }
}
