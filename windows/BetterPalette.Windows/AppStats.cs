// CPU and memory of running apps, as pills on app rows (macos/Sources/AppStats.swift, PARITY item 16). Sampled only
// while the palette is on screen: about once a second, entirely on the thread pool. Every process with the same exe
// counts together (Chrome's and Electron's helpers are copies of the main exe), as the Mac adds an app's children.
// Memory is the private working set (Task Manager's "Memory" column); CPU is the share of one core over the last
// interval, so it can pass 100%, as on the Mac. Per process: OpenProcess (limited information, so elevated
// processes count too), GetProcessTimes and K32GetProcessMemoryInfo; the exe path is read once per process.

using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class AppStats
{
    public static AppStats Shared { get; } = new();

    public readonly record struct Stat(double? Cpu, ulong Memory);

    /// <summary>Keyed by exe path, lower case. UI thread only.</summary>
    private Dictionary<string, Stat> byPath = new();
    public event Action? Updated;

    private DispatcherTimer? timer;
    private Func<bool> wanted = () => true;
    private bool sampling;
    // Reused by Collect (under gate): one pass makes no garbage beyond the dictionaries it returns.
    private readonly uint[] ids = new uint[4096];
    private readonly char[] pathBuffer = new char[1024];
    private readonly object gate = new();
    // Thread-pool side (under gate): the last CPU time per process, and each process's exe.
    private Dictionary<uint, (long Created, long Cpu)> previous = new();
    private long previousAt;
    private readonly Dictionary<uint, (long Created, string? Path)> paths = new();

    public bool Running => timer != null || testing;
    public int Count => byPath.Count;
    private bool testing;

    /// <summary>For the self-test: these stats, as if sampled (Stop ends it).</summary>
    internal void UseForTest(Dictionary<string, Stat> stats)
    {
        byPath = stats;
        testing = true;
    }

    /// <summary>Samples while `wanted` says app rows are on screen (root search, Running Applications), so the emoji
    /// grid or a mode opening right after the hotkey never shares the machine with a pass over every process.</summary>
    public void Start(Dispatcher ui, Func<bool>? wanted = null)
    {
        if (timer != null) return;
        this.wanted = wanted ?? (() => true);
        int passes = 0;
        // The first pass waits for the palette's first frames; the second follows quickly (CPU needs two), then 1 s.
        timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (!this.wanted()) return;
            Sample(ui);
            if (timer != null) timer.Interval = TimeSpan.FromMilliseconds(++passes == 1 ? 350 : 1000);
        };
        timer.Start();
    }

    public void Stop()
    {
        timer?.Stop();
        timer = null;
        if (testing) { testing = false; byPath = new(); }
        // A stale baseline would average CPU over the hidden time.
        lock (gate) { previous = new(); previousAt = 0; }
    }

    public Stat? For(string exePath) => exePath.Length > 0 && byPath.TryGetValue(exePath.ToLowerInvariant(), out var s) ? s : null;

    private void Sample(Dispatcher ui)
    {
        if (sampling) return;
        sampling = true;
        Task.Run(Collect).ContinueWith(t => ui.BeginInvoke(() =>
        {
            sampling = false;
            if (timer == null || !t.IsCompletedSuccessfully) return;
            var next = t.Result;
            if (next.Count == byPath.Count && next.All(kv => byPath.TryGetValue(kv.Key, out var old) && old == kv.Value)) return;
            byPath = next;
            Updated?.Invoke();
        }), TaskScheduler.Default);
    }

    /// <summary>One pass over every process (thread pool). Also used by the self-test, once.</summary>
    internal Dictionary<string, Stat> Collect()
    {
        lock (gate)
        {
            if (!DesktopNative.EnumProcesses(ids, (uint)(ids.Length * sizeof(uint)), out uint needed)) return new();
            int count = (int)(needed / sizeof(uint));
            long now = Stopwatch.GetTimestamp();
            var next = new Dictionary<uint, (long Created, long Cpu)>(count);
            var cpu = new Dictionary<string, long>();
            var counted = new HashSet<string>();
            var memory = new Dictionary<string, ulong>();
            var counters = new DesktopNative.PROCESS_MEMORY_COUNTERS_EX2 { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.PROCESS_MEMORY_COUNTERS_EX2>() };
            var alive = new HashSet<uint>();
            for (int i = 0; i < count; i++)
            {
                uint pid = ids[i];
                if (pid <= 4) continue; // Idle, System
                var handle = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (handle == IntPtr.Zero) continue;
                try
                {
                    if (!DesktopNative.GetProcessTimes(handle, out long created, out _, out long kernel, out long user)) continue;
                    alive.Add(pid);
                    if (!paths.TryGetValue(pid, out var known) || known.Created != created)
                    {
                        known = (created, ImagePath(handle, pathBuffer));
                        paths[pid] = known;
                    }
                    if (known.Path is not { } path) continue;
                    var key = path.ToLowerInvariant();
                    ulong mem = 0;
                    if (DesktopNative.GetProcessMemoryInfo(handle, ref counters, counters.cb)) mem = (ulong)counters.PrivateWorkingSetSize;
                    memory[key] = memory.GetValueOrDefault(key) + mem;
                    long total = kernel + user;
                    next[pid] = (created, total);
                    if (previous.TryGetValue(pid, out var before) && before.Created == created && total >= before.Cpu)
                    {
                        cpu[key] = cpu.GetValueOrDefault(key) + (total - before.Cpu);
                        counted.Add(key);
                    }
                }
                finally { Win32.CloseHandle(handle); }
            }
            foreach (var gone in paths.Keys.Where(p => !alive.Contains(p)).ToList()) paths.Remove(gone);
            // CPU times are in 100 ns units; so is the wall clock here.
            double elapsed = previousAt == 0 ? 0 : (now - previousAt) * 10_000_000.0 / Stopwatch.Frequency;
            previous = next;
            previousAt = now;
            var output = new Dictionary<string, Stat>(memory.Count);
            foreach (var (key, mem) in memory)
            {
                if (mem == 0) continue;
                double? share = elapsed > 0 && counted.Contains(key) ? cpu.GetValueOrDefault(key) / elapsed * 100 : null;
                output[key] = new Stat(share is { } s ? Math.Round(s, 1) : null, mem);
            }
            return output;
        }
    }

    private static string? ImagePath(IntPtr process, char[] buffer)
    {
        uint size = (uint)buffer.Length;
        return Win32.QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    /// <summary>"CPU 1.2%", "Mem 312 MB" for a row's pills (the Mac's badges, same formats).</summary>
    public static List<string> Badges(Stat s, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        double mb = s.Memory / 1_048_576.0;
        var mem = mb >= 1024 ? string.Format(culture, "Mem {0:0.0} GB", mb / 1024)
            : mb >= 100 ? string.Format(culture, "Mem {0:0} MB", mb)
            : string.Format(culture, "Mem {0:0.0} MB", mb);
        if (s.Cpu is not { } cpu) return new() { mem };
        return new() { string.Format(culture, cpu >= 100 ? "CPU {0:0}%" : "CPU {0:0.0}%", cpu), mem };
    }
}
