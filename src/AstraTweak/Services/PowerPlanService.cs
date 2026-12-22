using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AstraTweak.Services;

/// <summary>Creates/activates the "Astra Performance" plan and applies the gaming power values.</summary>
public static class PowerPlanService
{
    public const string PlanName = "Astra Performance";

    private static readonly Regex GuidRx = new(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.Compiled);

    private const string SUB_DISK = "0012ee47-9041-4b5d-9b77-535fba8b1442";
    private const string SUB_IE = "02f815b5-a5cf-4c84-bf20-649d1f75d3d8";
    private const string SUB_DESKTOP = "0d7dbae2-4294-402a-ba8e-26777e8488cd";
    private const string SUB_WIFI = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    private const string SUB_SLEEP = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
    private const string SUB_USB = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string SUB_PCIE = "501a4d13-42af-4429-9fd1-a8218c268e20";
    private const string SUB_PROC = "54533251-82be-4824-96c1-47b60b740d00";
    private const string SUB_VIDEO = "7516b95f-f776-4464-8c53-06167f40cc99";
    private const string SUB_MEDIA = "9596fb26-9850-41fd-ac3e-f7c3c00afd4b";

    // (subgroup, setting, value) — AC and DC both written.
    private static readonly (string Sub, string Setting, int Value, string Label)[] Values =
    [
        (SUB_VIDEO, "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", 0, "Ekranı kapatma: Hiçbir Zaman"),
        (SUB_SLEEP, "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", 0, "Uyku: Hiçbir Zaman"),
        (SUB_DISK, "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0, "Sabit disk kapatma: Hiçbir Zaman"),
        (SUB_IE, "4c793e7d-a264-42e1-87d3-7a0d2f523ccd", 1, "JavaScript timer: En Yüksek Performans"),
        (SUB_DESKTOP, "309dce9b-bef4-4119-9921-a851fb12f0f4", 0, "Slayt gösterisi: Kullanılabilir"),
        (SUB_WIFI, "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, "Kablosuz güç tasarrufu: En Yüksek Performans"),
        (SUB_SLEEP, "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d", 1, "Uyandırma zamanlayıcıları: Etkinleştir"),
        (SUB_USB, "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, "USB seçmeli askıya alma: Devre dışı"),
        (SUB_PCIE, "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, "PCI Express güç yönetimi: Kapalı"),
        (SUB_PROC, "893dee8e-2bef-41e0-89c6-b55d0929964c", 100, "En düşük işlemci durumu: %100"),
        (SUB_PROC, "94d3a615-a899-4ac5-ae2b-e4d8f634367f", 1, "Sistem soğuma ilkesi: Etkin"),
        (SUB_PROC, "bc5038f7-23e0-4960-96da-33abaf5935ec", 100, "En yüksek işlemci durumu: %100"),
        (SUB_PROC, "be337238-0d82-4146-a960-4f3749d470c7", 2, "İşlemci performansını artırma: Agresif"),
        (SUB_MEDIA, "03680956-93bc-4294-bba6-4e0f09bb717f", 1, "Medya paylaşırken uykuyu engelle"),
        (SUB_MEDIA, "10778347-1370-4ee0-8bbd-33bdacaade49", 1, "Video kayıttan yürütme: performans sapması"),
        (SUB_MEDIA, "34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4", 0, "Video yürütülürken: kaliteyi iyileştir")
    ];

    public static string? ActivePlanGuid()
    {
        var output = Run("powercfg", "/getactivescheme");
        var m = GuidRx.Match(output);
        return m.Success ? m.Value : null;
    }

    public static string? FindPlan(string name)
    {
        var list = Run("powercfg", "/list");
        foreach (var line in list.Split('\n'))
            if (line.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                var m = GuidRx.Match(line);
                if (m.Success) return m.Value;
            }
        return null;
    }

    /// <summary>Creates (if needed), activates "Astra Performance" and writes every gaming value. Returns log lines.</summary>
    public static (bool Ok, string PreviousGuid, List<string> Log) EnsureAndApply()
    {
        var log = new List<string>();
        var previous = ActivePlanGuid() ?? "";
        try
        {
            var guid = FindPlan(PlanName);
            if (guid == null)
            {
                // Ultimate Performance first, then High Performance as fallback.
                var dup = Run("powercfg", "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61");
                var m = GuidRx.Match(dup);
                if (!m.Success)
                {
                    dup = Run("powercfg", "-duplicatescheme 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
                    m = GuidRx.Match(dup);
                }
                if (!m.Success)
                {
                    dup = Run("powercfg", $"-duplicatescheme {(previous.Length > 0 ? previous : "381b4222-f694-41f0-9685-ff5bb260df2e")}");
                    m = GuidRx.Match(dup);
                }
                if (!m.Success)
                {
                    log.Add("Plan oluşturulamadı: " + dup.Trim());
                    return (false, previous, log);
                }
                guid = m.Value;
                Run("powercfg", $"-changename {guid} \"{PlanName}\"");
            }

            foreach (var (sub, setting, value, label) in Values)
            {
                var ac = Run("powercfg", $"/setacvalueindex {guid} {sub} {setting} {value}");
                var dc = Run("powercfg", $"/setdcvalueindex {guid} {sub} {setting} {value}");
                log.Add((string.IsNullOrWhiteSpace(ac) && string.IsNullOrWhiteSpace(dc)) ? "OK " + label : "HATA " + label + " " + ac + dc);
            }

            Run("powercfg", $"/setactive {guid}");
            // Readback verification
            var query = Run("powercfg", $"/query {guid}");
            var applied = 0;
            foreach (var (sub, setting, value, label) in Values)
            {
                if (VerifyValue(query, sub, setting, value)) applied++;
                else log.Add("Doğrulanamadı: " + label);
            }
            log.Add($"Astra Performance etkin · {applied}/{Values.Length} değer doğrulandı");
            AppLog.Write("PowerPlan: " + string.Join(" | ", log));
            return (applied == Values.Length, previous, log);
        }
        catch (Exception ex)
        {
            log.Add(ex.Message);
            AppLog.Write("PowerPlan hata: " + ex);
            return (false, previous, log);
        }
    }

    /// <summary>Re-activates a previously active plan GUID.</summary>
    public static bool Activate(string guid)
    {
        if (string.IsNullOrWhiteSpace(guid)) return false;
        Run("powercfg", $"/setactive {guid}");
        return true;
    }

    private static bool VerifyValue(string query, string sub, string setting, int value)
    {
        // Find the setting block, then its first "Current AC Power Setting Index: 0x..."
        var lines = query.Split('\n');
        var settingIdx = -1;
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].IndexOf(setting, StringComparison.OrdinalIgnoreCase) >= 0) { settingIdx = i; break; }
        if (settingIdx < 0) return false;
        for (var i = settingIdx; i < Math.Min(lines.Length, settingIdx + 20); i++)
        {
            var line = lines[i];
            if (line.IndexOf("Current AC Power Setting Index", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var hex = line.Substring(line.LastIndexOf("0x", StringComparison.OrdinalIgnoreCase) + 2).Trim();
                return int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v) && v == value;
            }
        }
        return false;
    }

    private static string Run(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return output;
        }
        catch (Exception ex) { AppLog.Write($"powercfg {args}: {ex.Message}"); return ""; }
    }
}
