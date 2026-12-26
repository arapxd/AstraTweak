using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraTweak.Services;

/// <summary>
/// Astra Guard: Process Lasso-style ProBalance + SmartTrim + 0.5 ms timer, active only while a fullscreen game is in the foreground.
/// Never changes the power plan, never kills processes, never injects into games.
/// </summary>
public sealed class GuardService : IDisposable
{
    private static GuardService? _instance;
    public static GuardService Instance => _instance ??= new GuardService();
    public static GuardService? Existing => _instance;

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;

    // per-process original priority, lowered by ProBalance
    private readonly Dictionary<int, ProcessPriorityClass> _lowered = new();
    // background CPU usage counters for ProBalance (pid -> consecutive heavy samples)
    private readonly Dictionary<int, int> _heavySamples = new();
    // processes we lowered priority for at game start
    private int _gamePid;
    private ProcessPriorityClass? _gameOriginalPriority;
    private bool _timerHeld;
    private long _tick;

    public bool Running { get; private set; }
    public bool GameActive { get; private set; }
    public string GameName { get; private set; } = "";
    public string StatusText { get; private set; } = "Beklemede";

    public event Action? StatusChanged;

    private GuardService() { }

    public void Start()
    {
        lock (_gate)
        {
            if (Running) return;
            Running = true;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => LoopAsync(token), token);
        }
        Raise();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!Running) return;
            Running = false;
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
            _cts = null;
        }
        RestoreAll();
        Raise();
    }

    public void Toggle()
    {
        if (Running) Stop(); else Start();
    }

    public void Dispose() => Stop();

    private void Raise()
    {
        try { StatusChanged?.Invoke(); } catch { }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try { Tick(); } catch (Exception ex) { AppLog.Write("Guard tick: " + ex.Message); }
                await Task.Delay(2000, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppLog.Write("Guard loop: " + ex.Message); }
        finally { RestoreAll(); }
    }

    private void Tick()
    {
        _tick++;
        if (!App.Current.Settings.GuardEnabled)
        {
            if (GameActive) EndGame();
            return;
        }

        var (pid, name) = GetForegroundGame();
        if (pid > 0 && !GameActive)
            BeginGame(pid, name);
        else if (pid <= 0 && GameActive)
            EndGame();
        else if (pid > 0 && GameActive)
        {
            // Alt-tab to another fullscreen thing (e.g. another game) — switch target
            if (pid != _gamePid)
            {
                EndGame();
                BeginGame(pid, name);
            }
            else
            {
                _gamePid = pid;
                ProBalance(pid);
            }
        }
    }

    // ------------------------------------------------------------ game start/end

    private void BeginGame(int pid, string name)
    {
        GameActive = true;
        GameName = name;
        _gamePid = pid;
        StatusText = "Oyun modu: " + name;
        AppLog.Write($"Guard: game start {name} ({pid})");

        // 0.5 ms timer resolution (only while game is active)
        try
        {
            if (NtSetTimerResolution(5000, true, out _) == 0) _timerHeld = true;
        }
        catch { }

        // Boost the game process (Above Normal is safer than High; Process Lasso uses AboveNormal/High)
        try
        {
            using var game = Process.GetProcessById(pid);
            _gameOriginalPriority = game.PriorityClass;
            if (game.PriorityClass < ProcessPriorityClass.High)
            {
                try { game.PriorityClass = ProcessPriorityClass.High; }
                catch { game.PriorityClass = ProcessPriorityClass.AboveNormal; }
            }
        }
        catch { }

        // SmartTrim once at game start: release idle working sets of background processes
        try { SmartTrim(pid); } catch (Exception ex) { AppLog.Write("SmartTrim: " + ex.Message); }

        // First ProBalance sample
        try { ProBalance(pid); } catch { }

        Raise();
    }

    private void EndGame()
    {
        if (!GameActive) return;
        GameActive = false;
        GameName = "";
        StatusText = "Beklemede";
        AppLog.Write("Guard: game end");

        // Restore game priority
        if (_gamePid > 0 && _gameOriginalPriority is { } orig)
        {
            try
            {
                using var game = Process.GetProcessById(_gamePid);
                game.PriorityClass = orig;
            }
            catch { }
        }
        _gamePid = 0;
        _gameOriginalPriority = null;

        RestoreLowered();
        _heavySamples.Clear();

        // Release timer resolution
        if (_timerHeld)
        {
            try { NtSetTimerResolution(5000, false, out _); } catch { }
            _timerHeld = false;
        }
        Raise();
    }

    private void RestoreLowered()
    {
        foreach (var kv in _lowered.ToList())
        {
            try
            {
                using var p = Process.GetProcessById(kv.Key);
                if (p.PriorityClass != kv.Value) p.PriorityClass = kv.Value;
            }
            catch { }
        }
        _lowered.Clear();
    }

    private void RestoreAll()
    {
        if (GameActive) EndGame();
        else
        {
            RestoreLowered();
            if (_timerHeld)
            {
                try { NtSetTimerResolution(5000, false, out _); } catch { }
                _timerHeld = false;
            }
        }
        GameActive = false;
        StatusText = "Beklemede";
    }

    // ------------------------------------------------------------ ProBalance

    // Anti-cheat / koruma servislerine asla dokunma (oncelik degistirme, trim yapma)
    private static readonly string[] AntiCheatHints =
    [
        "vgc", "vgk", "easyanticheat", "beservice", "battleye", "esea", "faceit", "xhunter",
        "anticheat", "anti-cheat", "sguard", "tenprotect", "tphelper", "ace-base", "ace-guard",
        "nprotect", "gameguard", "mhyprot", "hoopro", "vanguard", "riotclient", "valve",
        "steamservice", "steamwebhelper", "overwolf", "eac", "pnkbstr", "xigncode", "punkbuster"
    ];

    private static bool IsAntiCheat(string name)
    {
        foreach (var h in AntiCheatHints)
            if (name.Contains(h, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services", "lsass", "winlogon",
        "svchost", "dwm", "fontdrvhost", "MsMpEng", "NisSrv", "audiodg", "ctfmon", "explorer",
        "AstraTweak", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "SecurityHealthService", "SgrmBroker", "WUDFHost", "Memory Compression"
    };

    private static readonly HashSet<string> IgnorePriority = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "AstraTweak", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "TextInputHost", "LockApp", "ApplicationFrameHost", "RuntimeBroker", "ctfmon"
    };

    private void ProBalance(int gamePid)
    {
        var procs = Process.GetProcesses();
        var totalCores = Math.Max(1, Environment.ProcessorCount);
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out var fgPid);

        foreach (var p in procs)
        {
            try
            {
                var pid = p.Id;
                if (pid == gamePid || pid == fgPid || pid <= 4) continue;
                var name = p.ProcessName;
                if (Critical.Contains(name) || IsAntiCheat(name)) continue;
                var hasWindow = p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle);
                // Only touch background/heavy processes; leave visible foreground-adjacent apps alone except heavy CPU users
                var cpu = SampleCpu(p);
                if (cpu > 12.0)
                {
                    _heavySamples[pid] = _heavySamples.GetValueOrDefault(pid) + 1;
                    if (_heavySamples[pid] >= 2 && !_lowered.ContainsKey(pid))
                    {
                        try
                        {
                            _lowered[pid] = p.PriorityClass;
                            if (p.PriorityClass > ProcessPriorityClass.BelowNormal)
                                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                        }
                        catch { _lowered.Remove(pid); }
                    }
                }
                else
                {
                    _heavySamples[pid] = 0;
                    if (_lowered.TryGetValue(pid, out var orig) && cpu < 4.0)
                    {
                        try
                        {
                            if (p.PriorityClass != orig) p.PriorityClass = orig;
                        }
                        catch { }
                        _lowered.Remove(pid);
                    }
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    // rolling CPU sampling (total processor time deltas between 2s ticks)
    private readonly Dictionary<int, (TimeSpan cpu, DateTime at)> _lastCpu = new();

    private double SampleCpu(Process p)
    {
        try
        {
            var now = DateTime.UtcNow;
            var cpu = p.TotalProcessorTime;
            if (!_lastCpu.TryGetValue(p.Id, out var prev)) { _lastCpu[p.Id] = (cpu, now); return 0; }
            var dt = (now - prev.at).TotalMilliseconds;
            if (dt < 500) return 0;
            var deltaMs = (cpu - prev.cpu).TotalMilliseconds;
            _lastCpu[p.Id] = (cpu, now);
            var pct = deltaMs / (dt * Environment.ProcessorCount) * 100.0;
            return Math.Max(0, pct);
        }
        catch { return 0; }
    }

    // ------------------------------------------------------------ SmartTrim

    private void SmartTrim(int gamePid)
    {
        var procs = Process.GetProcesses();
        foreach (var p in procs)
        {
            try
            {
                var pid = p.Id;
                if (pid == gamePid || pid <= 4) continue;
                var name = p.ProcessName;
                if (Critical.Contains(name) || IsAntiCheat(name)) continue;
                if (p.WorkingSet64 < 60L * 1024 * 1024) continue; // skip small ones
                // Only trim processes that are not in the foreground with a visible window
                if (p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle)) continue;
                var h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, false, (uint)pid);
                if (h == IntPtr.Zero) continue;
                try { EmptyWorkingSet(h); } finally { CloseHandle(h); }
            }
            catch { }
            finally { p.Dispose(); }
        }
        _lastCpu.Clear();
    }

    // ------------------------------------------------------------ game detection

    private static readonly HashSet<string> ShellApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "AstraTweak", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "TextInputHost", "LockApp", "ApplicationFrameHost", "SystemSettings", "Taskmgr",
        "ScreenClippingHost", "GamingOverlay", "GameBar"
    };

    private static (int pid, string name) GetForegroundGame()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return (0, "");
            GetWindowThreadProcessId(fg, out var pid);
            if (pid <= 4) return (0, "");
            using var p = Process.GetProcessById((int)pid);
            var name = p.ProcessName;
            if (ShellApps.Contains(name) || IsAntiCheat(name)) return (0, "");

            // Fullscreen / borderless-fullscreen detection: foreground window covers >= 85% of the primary screen
            if (!GetWindowRect(fg, out var r)) return (0, "");
            var sw = GetSystemMetrics(0);
            var sh = GetSystemMetrics(1);
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return (0, "");
            var covers = (double)w * h / ((double)sw * sh) >= 0.85;
            if (!covers) return (0, "");

            if (p.MainWindowHandle == IntPtr.Zero) return (0, "");
            return ((int)pid, name);
        }
        catch { return (0, ""); }
    }

    // ------------------------------------------------------------ native

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("ntdll.dll")] private static extern int NtSetTimerResolution(uint desired, bool set, out uint actual);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint PROCESS_SET_QUOTA = 0x0100;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
}
