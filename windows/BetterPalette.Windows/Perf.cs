// BetterPalette.exe --perf out.json: the Windows counterpart of the Mac's --perf-live. Opens the real
// palette (own temp data folder, no hotkeys, tray or clipboard monitor), types queries one character at
// a time through the search field, opens modes, and times each step:
//   work   the UI thread's share: the change, layout and the render pass (until Loaded priority runs);
//   frame  until the second CompositionTarget.Rendering after the change, which also waits for the render
//          thread to finish the previous frame (it rasterises on its own thread in software mode).
// It also reports the private working set while hidden, which is what Task Manager shows by default.

using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Perf
{
    /// <summary>Set during --perf: the palette reports how long each phase of a refresh took.</summary>
    public static Action<string, double>? Trace;

    public static async Task Run(PaletteWindow palette, Dispatcher dispatcher, string output)
    {
        var report = new JsonObject();
        await Task.Delay(3500); // let startup work (answers and typing warm-up, the trim after it) settle
        report["hiddenAtStartMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1); // what Task Manager shows after login

        // BP_PERF_ROUNDS=n: a soak first, n rounds of open → type in every mode → close, with the private working set
        // after each, to show whether a long day's use grows the hidden footprint (a leak) or levels off.
        if (int.TryParse(Environment.GetEnvironmentVariable("BP_PERF_ROUNDS"), out int rounds) && rounds > 0)
        {
            var soak = new JsonArray();
            for (int r = 0; r < rounds; r++)
            {
                foreach (var text in new[] { "notepad", "e heart", "cb ", "2*(3+4)", "logo git", "f report", "sn ", "win ", "Search Fonts", "" })
                {
                    palette.ShowPalette(Mode.Root);
                    palette.SnapshotState(text, actions: false);
                    await Idle(dispatcher);
                    await Task.Delay(40);
                    palette.HidePalette();
                }
                await Task.Delay(300);
                soak.Add(Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1));
            }
            report["soakMB"] = soak;
        }

        // BP_PERF_MEMORY=1: only where hidden memory goes, step by step (hide, trim, measure after each), then exit.
        if (Environment.GetEnvironmentVariable("BP_PERF_MEMORY") == "1")
        {
            await MemorySteps(palette, dispatcher, output);
            return;
        }

        var showTraced = new Dictionary<string, List<double>>();
        Trace = (name, ms) => { if (!showTraced.TryGetValue(name, out var l)) showTraced[name] = l = new(); l.Add(ms); };
        var show = new List<double>();
        var showFrame = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            var sw = Stopwatch.StartNew();
            palette.ShowPalette(Mode.Root);
            await Idle(dispatcher);
            show.Add(sw.Elapsed.TotalMilliseconds);
            await Frames(2);
            showFrame.Add(sw.Elapsed.TotalMilliseconds);
            palette.HidePalette();
            await Task.Delay(120);
        }
        Trace = null;
        report["show:phases"] = new JsonObject(showTraced.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Stats(kv.Value))));
        // Hotkey to first frame (CLAUDE.md's budget): the window was rendered while cloaked, so it's on screen once it's
        // uncloaked. Taking the foreground comes after, and its cost depends on the app losing it (it must answer its
        // deactivation messages): reported in "show", not part of the frame.
        if (showTraced.TryGetValue("show:content", out var content) && showTraced.TryGetValue("show:position+uncloak", out var uncloak))
        {
            report["showVisible"] = Stats(content.Zip(uncloak, (a, b) => a + b).Skip(2).ToList());
        }
        report["show"] = Stats(show.Skip(2).ToList());
        report["showFrame"] = Stats(showFrame.Skip(2).ToList());

        palette.ShowPalette(Mode.Root);
        await Idle(dispatcher);
        var traced = new Dictionary<string, List<double>>();
        var stepPhases = new List<string>();
        Trace = (name, ms) =>
        {
            if (!traced.TryGetValue(name, out var l)) traced[name] = l = new();
            l.Add(ms);
            if (ms >= 1) stepPhases.Add($"{name} {ms:F1}");
        };
        var work = new List<double>();
        var frame = new List<double>();
        var slowest = new List<(double Ms, string Text)>();
        var late = new List<double>();
        int[] typingGcs = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
        var pausedBefore = GC.GetTotalPauseDuration();
        foreach (var query in new[] { "notepad", "bluetooth", "2*(3+4)", "!yt lofi", "display settings", "visual studio code", "days until 25 dec", "100 usd", "3pm paris in tokyo", "#ff8800" })
        {
            palette.SearchBox.Text = "";
            await Idle(dispatcher);
            for (int n = 1; n <= query.Length; n++)
                await Step(query[..n]);
            await Late(query);
            for (int n = query.Length - 1; n >= Math.Max(0, query.Length - 3); n--)
                await Step(query[..n]); // backspace
        }
        Trace = null;
        // The UI thread after a pause in typing: root file search answers then (150 ms debounce, then Windows Search) and
        // the list is redrawn, icons arrive. The longest UI-thread operation in that pause, per query.
        report["keystroke:late"] = Stats(late);
        // Every GC suspends the UI thread (concurrent GC is off): how many ran while typing, and the time paused.
        report["keystroke:gc"] = $"gen0 {GC.CollectionCount(0) - typingGcs[0]}, gen1 {GC.CollectionCount(1) - typingGcs[1]}, gen2 {GC.CollectionCount(2) - typingGcs[2]}, paused {(GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds:F1} ms";
        report["keystroke:phases"] = new JsonObject(traced.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Stats(kv.Value))));
        report["keystroke:work"] = Stats(work);
        report["keystroke:frame"] = Stats(frame);
        report["keystroke:slowest"] = new JsonArray(slowest.OrderByDescending(s => s.Ms).Take(5).Select(s => (JsonNode)JsonValue.Create($"{s.Ms:F1} ms  {s.Text}")!).ToArray());

        // Where a keystroke's time goes, stage by stage, on the same prefixes (no UI involved).
        var stages = new Dictionary<string, List<double>> { ["core"] = new(), ["worldClock"] = new(), ["dateMath"] = new(), ["colors"] = new(), ["cards"] = new() };
        foreach (var query in new[] { "notepad", "bluetooth", "2*(3+4)", "display settings", "days until 25 dec", "3pm paris in tokyo" })
        {
            for (int n = 1; n <= query.Length; n++)
            {
                var q = query[..n];
                var sw = Stopwatch.StartNew();
                var found = palette.RootIndex.Query(q);
                stages["core"].Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
                _ = Answers.WorldClock.Hit(q) ?? Answers.WorldClock.Conversion(q);
                stages["worldClock"].Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
                _ = Answers.DateMath.Hit(q);
                stages["dateMath"].Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
                _ = Answers.ColorFormats.Hits(q);
                stages["colors"].Add(sw.Elapsed.TotalMilliseconds); sw.Restart();
                if (found.Count > 0) _ = Answers.AnswerCards.For(found[0], q);
                stages["cards"].Add(sw.Elapsed.TotalMilliseconds);
            }
        }
        report["stages"] = new JsonObject(stages.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Stats(kv.Value))));

        // Hidden after a typical session (searching), before the modes: Search Fonts loads every installed family
        // and keeps those fonts in WPF's cache, which a session that never opens it doesn't pay for.
        palette.SearchBox.Text = "";
        palette.HidePalette();
        await Task.Delay(4000);
        report["hiddenAfterTypingMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1);
        palette.ShowPalette(Mode.Root);
        await Idle(dispatcher);

        // Opening a mode (the Mac's test.sh limit is 40 ms).
        var modes = new JsonObject();
        var modeNotes = new JsonObject();
        foreach (var keyword in new[] { "e ", "cb ", "Search Fonts", "win ", "sn ", "logo ", "clip " })
        {
            palette.SearchBox.Text = "";
            await Idle(dispatcher);
            var phases = new List<string>();
            Trace = (name, ms) => { if (ms >= 2) phases.Add($"{name} {ms:F1}"); };
            int gcBefore = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
            var sw = Stopwatch.StartNew();
            palette.SearchBox.Text = keyword;
            double change = sw.Elapsed.TotalMilliseconds;
            palette.UpdateLayout();
            double layout = sw.Elapsed.TotalMilliseconds - change;
            var after = await IdleTraced(dispatcher);
            double ms = sw.Elapsed.TotalMilliseconds;
            phases.Add($"change {change:F1}, layout {layout:F1}, render+rest {ms - change - layout:F1}");
            phases.AddRange(after);
            Trace = null;
            modes[keyword.Trim()] = Math.Round(ms, 2);
            // A slow one says where the time went (phases over 2 ms, and whether a GC ran).
            int gcs = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) - gcBefore;
            if (ms > 25) modeNotes[keyword.Trim()] = string.Join(", ", phases) + (gcs > 0 ? $", {gcs} GC" : "");
        }
        report["modeOpen"] = modes;
        if (modeNotes.Count > 0) report["modeOpenSlow"] = modeNotes;
        palette.SearchBox.Text = "";
        palette.HidePalette();

        // Hidden memory, after things settle.
        await Task.Delay(4000);
        report["hiddenPrivateWorkingSetMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1);
        report["hiddenPrivateBytesMB"] = Math.Round(Memory.PrivateBytes() / 1048576.0, 1);
        report["gcHeapMB"] = Math.Round(GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0, 1);
        report["assemblies"] = string.Join(", ", AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).Where(n => n != null && !n.StartsWith("System.", StringComparison.Ordinal)).OrderBy(n => n));
        report["threads"] = Process.GetCurrentProcess().Threads.Count;
        report["renderMode"] = RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly || RenderCapability.Tier >> 16 == 0 ? "software" : "hardware";

        // The theme switched while hidden (PaletteTheme.cs), after the memory figures above: the swap's own cost (cloaked,
        // never on screen), then the same keystrokes after a hidden pause without a switch (the control) and with one,
        // which must cost what the control does: nothing is left over for them. Then hidden memory once it's back.
        void UseTheme(string theme)
        {
            var next = Settings.Data.Clone();
            next.Theme = theme;
            Settings.Update(next);
            palette.ApplyTheme();
        }
        async Task<JsonObject> TypeAfterPause()
        {
            await Task.Delay(1500); // hidden: after a switch, the warm-up lays out the list's reused text in the new colours meanwhile
            palette.ShowPalette(Mode.Root);
            await Idle(dispatcher);
            var times = new List<double>();
            foreach (var query in new[] { "notepad", "bluetooth", "2*(3+4)", "display settings" })
            {
                palette.SearchBox.Text = "";
                await Idle(dispatcher);
                for (int n = 1; n <= query.Length; n++)
                {
                    var sw = Stopwatch.StartNew();
                    palette.SearchBox.Text = query[..n];
                    palette.SearchBox.CaretIndex = n;
                    palette.UpdateLayout();
                    await Idle(dispatcher);
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
            }
            palette.SearchBox.Text = "";
            palette.HidePalette();
            return Stats(times);
        }
        report["keystroke:afterHiddenPause"] = await TypeAfterPause();
        var themeWatch = Stopwatch.StartNew();
        UseTheme("light");
        report["themeSwitchHiddenMs"] = Math.Round(themeWatch.Elapsed.TotalMilliseconds, 2);
        report["keystroke:afterThemeSwitch"] = await TypeAfterPause();
        UseTheme("system");
        await Task.Delay(4000);
        report["hiddenAfterThemeSwitchMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1);

        // Settings (ROADMAP 6.34): opened off-screen until its first frame, once cold and three times warm (the median is
        // reported), and closed. It's created on open and released on close (App.OpenSettings trims after it:
        // PaletteWindow.TrimAfterSettings), so hidden memory comes back within the gates: measured after closing it, then
        // after the palette's next use (shown and hidden once), which is what Task Manager shows from then on.
        // With 30 extensions installed (copies of the fixture): each is a sidebar entry with its icon, and a row on the
        // overview; their own pages are built only when shown, so opening shouldn't grow with them.
        // $env:BP_PERF_EXTENSIONS: another number of them, to compare (0: none).
        report["settingsExtensions"] = Extensions.ExtensionTesting.InstallCopies(int.TryParse(Environment.GetEnvironmentVariable("BP_PERF_EXTENSIONS"), out var copies) ? copies : 30);
        var settingsOpen = new List<double>();
        var settingsPhases = new JsonArray();
        WeakReference? released = null;
        for (int i = 0; i < 4; i++)
        {
            var parts = new List<string>();
            Trace = (name, ms) => { if (ms >= 3) parts.Add($"{name[(name.IndexOf(':') + 1)..]} {ms:F0}"); };
            var sw = Stopwatch.StartNew();
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
            };
            Trace = null;
            double built = sw.Elapsed.TotalMilliseconds;
            w.Show();
            double shown = sw.Elapsed.TotalMilliseconds;
            await Idle(dispatcher);
            settingsOpen.Add(Math.Round(sw.Elapsed.TotalMilliseconds, 1));
            // Where a slow open went: building (its parts over 3 ms), showing (layout of the page's first screen), the first frame.
            settingsPhases.Add($"built {built:F0} ({string.Join(", ", parts)}), shown {shown - built:F0}, rendered {sw.Elapsed.TotalMilliseconds - shown:F0}");
            report["settingsNavItemsMade"] = w.RealizedNavItems();
            released = new WeakReference(w);
            w.Close();
            await Idle(dispatcher);
            await Task.Delay(200);
        }
        Extensions.ExtensionTesting.RemoveCopies();
        report["settingsOpenColdMs"] = settingsOpen[0];
        report["settingsOpenWarmMs"] = settingsOpen.Skip(1).Order().ElementAt(1);
        report["settingsOpenPhases"] = settingsPhases;
        palette.TrimAfterSettings(); // as App does when Settings closes
        await Task.Delay(8000);
        report["hiddenRightAfterSettingsMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1);
        palette.ShowPalette(Mode.Root);
        await Idle(dispatcher);
        await Frames(2);
        palette.HidePalette();
        await Task.Delay(4000);
        report["hiddenAfterSettingsMB"] = Math.Round(Memory.PrivateWorkingSet() / 1048576.0, 1);
        report["privateBytesAfterSettingsMB"] = Math.Round(Memory.PrivateBytes() / 1048576.0, 1);
        report["gcHeapAfterSettingsMB"] = Math.Round(GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0, 1);
        report["settingsReleased"] = released?.IsAlive == false; // nothing keeps the closed window alive

        File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        async Task Late(string text)
        {
            double longest = 0;
            string what = "";
            long opStart = 0;
            int gcs = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
            DispatcherHookEventHandler started = (_, _) => opStart = Stopwatch.GetTimestamp();
            DispatcherHookEventHandler completed = (_, e) =>
            {
                if (opStart == 0) return;
                double ms = Stopwatch.GetElapsedTime(opStart).TotalMilliseconds;
                opStart = 0;
                if (ms > longest) { longest = ms; what = $"{e.Operation.Priority} {OperationName?.GetValue(e.Operation)}"; }
            };
            dispatcher.Hooks.OperationStarted += started;
            dispatcher.Hooks.OperationCompleted += completed;
            await Task.Delay(450);
            dispatcher.Hooks.OperationStarted -= started;
            dispatcher.Hooks.OperationCompleted -= completed;
            late.Add(longest);
            gcs = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) - gcs;
            if (longest >= 12) slowest.Add((longest, $"after \"{text}\": {what}" + (gcs > 0 ? $", {gcs} GC" : "")));
        }

        async Task Step(string text)
        {
            stepPhases.Clear();
            int gcBefore = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
            var sw = Stopwatch.StartNew();
            palette.SearchBox.Text = text;
            palette.SearchBox.CaretIndex = text.Length;
            double change = sw.Elapsed.TotalMilliseconds;
            palette.UpdateLayout();
            double layout = sw.Elapsed.TotalMilliseconds - change;
            stepPhases.AddRange(await IdleTraced(dispatcher));
            double w = sw.Elapsed.TotalMilliseconds;
            await Frames(2);
            double f = sw.Elapsed.TotalMilliseconds;
            work.Add(w);
            frame.Add(f);
            // A slow one says where the time went (traced phases over 1 ms; the rest is layout and rendering).
            int gcs = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) - gcBefore;
            var where = w < 12 ? "" : $"  change {change:F1} (" + string.Join(", ", stepPhases) + $"), layout {layout:F1}, render+rest {w - change - layout:F1}" + (gcs > 0 ? $", {gcs} GC" : "");
            slowest.Add((w, $"\"{text}\"{where}"));
        }
    }

    /// <summary>Idle(), noting what the UI thread did meanwhile: dispatcher operations of 3 ms or more (priority and
    /// target), and the longest stretch between two things it picked up (operations, window messages) with what
    /// came before it. A long stretch after a window message is time outside WPF's operations (input, TSF, a GC).</summary>
    private static async Task<List<string>> IdleTraced(Dispatcher dispatcher)
    {
        var notes = new List<string>();
        var ops = new List<string>();
        long opStart = 0;
        var events = new List<(long At, string What)> { (Stopwatch.GetTimestamp(), "layout") };
        DispatcherHookEventHandler started = (_, e) => { opStart = Stopwatch.GetTimestamp(); events.Add((opStart, $"{e.Operation.Priority} {OperationName?.GetValue(e.Operation)}")); };
        DispatcherHookEventHandler completed = (_, e) =>
        {
            if (opStart == 0) return; // started before the hook was on
            double ms = Stopwatch.GetElapsedTime(opStart).TotalMilliseconds;
            opStart = 0;
            events.Add((Stopwatch.GetTimestamp(), "the end of an operation"));
            if (ms >= 3) ops.Add($"{e.Operation.Priority} {OperationName?.GetValue(e.Operation)} {ms:F1}");
        };
        System.Windows.Interop.ThreadMessageEventHandler message = (ref System.Windows.Interop.MSG m, ref bool _) => events.Add((Stopwatch.GetTimestamp(), $"message 0x{m.message:X}"));
        dispatcher.Hooks.OperationStarted += started;
        dispatcher.Hooks.OperationCompleted += completed;
        System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage += message;
        await Idle(dispatcher);
        dispatcher.Hooks.OperationStarted -= started;
        dispatcher.Hooks.OperationCompleted -= completed;
        System.Windows.Interop.ComponentDispatcher.ThreadPreprocessMessage -= message;
        events.Add((Stopwatch.GetTimestamp(), "idle"));
        if (ops.Count > 0) notes.Add("then " + string.Join("; ", ops));
        double gap = 0;
        string gapAt = "";
        for (int i = 1; i < events.Count; i++)
        {
            double ms = Stopwatch.GetElapsedTime(events[i - 1].At, events[i].At).TotalMilliseconds;
            if (ms > gap) { gap = ms; gapAt = $"{events[i - 1].What} → {events[i].What}"; }
        }
        if (gap >= 8) notes.Add($"longest stretch {gap:F1} ms: {MessageNames().Replace(gapAt, m => MessageName(Convert.ToInt32(m.Groups[1].Value, 16)))}");
        return notes;
    }

    [System.Text.RegularExpressions.GeneratedRegex("message 0x([0-9A-F]+)")]
    private static partial System.Text.RegularExpressions.Regex MessageNames();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClipboardFormatNameW(int format, System.Text.StringBuilder name, int size);

    /// <summary>A registered window message's name (they share the clipboard formats' atom table).</summary>
    private static string MessageName(int message)
    {
        if (message < 0xC000) return $"message 0x{message:X}";
        var sb = new System.Text.StringBuilder(256);
        return GetClipboardFormatNameW(message, sb, sb.Capacity) > 0 ? $"message \"{sb}\"" : $"message 0x{message:X}";
    }

    /// <summary>BP_PERF_MEMORY: hidden memory after start, after typing and after each mode, each measured hidden and
    /// trimmed (the trim-on-hide's GC run at once), with the GC's share and the assemblies each step loaded.</summary>
    private static async Task MemorySteps(PaletteWindow palette, Dispatcher dispatcher, string output)
    {
        var report = new JsonObject();
        var seen = new HashSet<string>(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? ""));
        async Task Measure(string name)
        {
            palette.SearchBox.Text = "";
            palette.HidePalette();
            // The private working set over time after hiding (the trim-on-hide runs at 2 s).
            var curve = new List<string>();
            int waited = 0;
            foreach (int at in new[] { 300, 1000, 1900, 2600, 4000, 6000 })
            {
                await Task.Delay(at - waited);
                waited = at;
                curve.Add($"{Memory.PrivateWorkingSet() / 1048576.0:F1}");
            }
            var gc = GC.GetGCMemoryInfo();
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? "").Where(n => seen.Add(n)).ToList();
            report[name] = $"{string.Join(" ", curve)} MB (gc heap {gc.HeapSizeBytes / 1048576.0:F1}, committed {gc.TotalCommittedBytes / 1048576.0:F1}, private bytes {Memory.PrivateBytes() / 1048576.0:F1})"
                + (loaded.Count > 0 ? " +" + string.Join(" +", loaded) : "");
            report["map:" + name] = MemoryMap.Top(14);
        }
        await Measure("start");
        palette.ShowPalette(Mode.Root);
        foreach (var query in new[] { "notepad", "bluetooth", "2*(3+4)", "!yt lofi", "display settings", "visual studio code", "days until 25 dec", "100 usd", "3pm paris in tokyo", "#ff8800", "report" })
        {
            for (int n = 1; n <= query.Length; n++) { palette.SearchBox.Text = query[..n]; await Idle(dispatcher); }
            await Task.Delay(300); // root file search answers
            await Idle(dispatcher);
        }
        await Measure("typing");
        foreach (var keyword in new[] { "e ", "cb ", "Search Fonts", "win ", "sn ", "logo ", "clip ", "f report", "ai " })
        {
            palette.ShowPalette(Mode.Root);
            palette.SearchBox.Text = keyword;
            await Idle(dispatcher);
            await Task.Delay(500); // thumbnails, icons, fonts
            await Frames(2);
            await Measure(keyword.Trim());
        }
        // What the caches hold: each one emptied in turn, with the GC heap and the private bytes it gave back.
        var census = new JsonArray();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
        var iconLoader = typeof(PaletteWindow).GetField("icons", flags)?.GetValue(palette);
        foreach (var (type, name, owner) in new (Type, string, object?)[]
        {
            (typeof(Perf), "nothing (a GC with finalizers)", null), (typeof(ResultsList), "Shared", null), (typeof(ResultsList), "FamilyFaces", null), (typeof(IconLoader), "cache", iconLoader),
            (typeof(Favicons), "memory", null), (typeof(EmojiArt), "packIndex", null), (typeof(LogoCatalog), "Paths", null), (typeof(LogoCatalog), "bySlug", null),
            (typeof(FontCatalog), "Cache", null), (typeof(FontCatalog), "families", null), (typeof(PaletteWindow), "emojiAll", palette), (typeof(PaletteWindow), "emojiNames", palette),
        })
        {
            var field = type.GetField(name, flags);
            var value = field?.GetValue(owner);
            int count = value is System.Collections.ICollection c ? c.Count : -1;
            long heap = GC.GetTotalMemory(true), bytes = Memory.PrivateBytes();
            if (value is System.Collections.IDictionary d) d.Clear(); else if (value is System.Collections.IList l && !l.IsFixedSize) l.Clear(); else if (field != null && !field.IsInitOnly) field.SetValue(owner, null);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Memory.Trim();
            await Task.Delay(300);
            census.Add((JsonNode)JsonValue.Create($"{type.Name}.{name}: {count} entries, gc heap -{(heap - GC.GetTotalMemory(true)) / 1048576.0:F2} MB, private bytes -{(bytes - Memory.PrivateBytes()) / 1048576.0:F2} MB")!);
        }
        report["census"] = census;
        File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // DispatcherOperation's own description of its target (internal; the report only, and absent is fine).
    private static readonly System.Reflection.PropertyInfo? OperationName =
        typeof(DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Returns once the dispatcher has run everything above Loaded priority: input, data binding,
    /// layout and the render pass that hands the frame to the render thread.</summary>
    private static async Task Idle(Dispatcher dispatcher) => await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

    private static Task Frames(int count)
    {
        var done = new TaskCompletionSource();
        int left = count;
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (--left > 0) return;
            CompositionTarget.Rendering -= handler;
            done.TrySetResult();
        };
        CompositionTarget.Rendering += handler;
        return done.Task;
    }

    private static JsonObject Stats(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        double P(double q) => sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(q * sorted.Count) - 1)];
        return new JsonObject
        {
            ["n"] = sorted.Count,
            ["p50"] = Math.Round(P(0.5), 2),
            ["p95"] = Math.Round(P(0.95), 2),
            ["max"] = Math.Round(sorted.LastOrDefault(), 2),
        };
    }
}

/// <summary>This process's memory as Task Manager reports it.</summary>
internal static class Memory
{

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage,
            PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref PROCESS_MEMORY_COUNTERS_EX2 counters, uint size);

    private static PROCESS_MEMORY_COUNTERS_EX2 Read()
    {
        var c = new PROCESS_MEMORY_COUNTERS_EX2 { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>() };
        GetProcessMemoryInfo(Process.GetCurrentProcess().Handle, ref c, c.cb);
        return c;
    }

    /// <summary>"Memory (active private working set)", Task Manager's default column (Windows 10 1709+).</summary>
    public static long PrivateWorkingSet() => (long)Read().PrivateWorkingSetSize;

    public static long PrivateBytes() => (long)Read().PrivateUsage;

    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);

    /// <summary>After the Settings window (PaletteWindow.TrimAfterSettings): the process's pages leave its working set
    /// (to Windows' standby list, still committed), so what the closed window touched stops counting as resident; the
    /// palette's own pages come back on its next show, a few milliseconds of soft faults on that one frame (--perf).</summary>
    public static void ReleaseWorkingSet() => EmptyWorkingSet(Process.GetCurrentProcess().Handle);

    /// <summary>The trim-on-hide: one full GC that compacts and decommits, the large object heap too. (Measured and not
    /// kept: HeapCompact on the native heaps, and a second GC after the finalizers: the private working set didn't move.)</summary>
    public static void Trim()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}

/// <summary>BP_PERF_MEMORY's map: this process's private resident memory, grouped by what holds it (a module's
/// copy-on-write pages, a heap, one private allocation), largest first.</summary>
internal static class MemoryMap
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public UIntPtr RegionSize;
        public uint State, Protect, Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WORKING_SET_EX
    {
        public IntPtr VirtualAddress;
        public UIntPtr Attributes;
    }

    [DllImport("kernel32.dll")] private static extern UIntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION info, UIntPtr length);
    [DllImport("psapi.dll")] private static extern bool QueryWorkingSetEx(IntPtr process, [In, Out] WORKING_SET_EX[] info, int size);
    [DllImport("kernel32.dll")] private static extern int GetProcessHeaps(int count, IntPtr[] heaps);
    [DllImport("psapi.dll", CharSet = CharSet.Unicode)] private static extern uint GetMappedFileNameW(IntPtr process, IntPtr address, System.Text.StringBuilder name, uint size);

    public static JsonArray Top(int count)
    {
        var process = Process.GetCurrentProcess().Handle;
        var heaps = new IntPtr[256];
        int n = GetProcessHeaps(heaps.Length, heaps);
        var heapSet = new HashSet<IntPtr>(heaps.Take(Math.Min(n, heaps.Length)));
        var groups = new Dictionary<string, (long Resident, long Committed)>();
        long address = 0;
        int size = Marshal.SizeOf<MEMORY_BASIC_INFORMATION>();
        // Known allocations, by one address inside each: the GC heap, the process heap, a type's method table (loader
        // heap), JIT-compiled code, this thread's stack.
        var labels = new Dictionary<IntPtr, string>();
        void Label(IntPtr inside, string name)
        {
            if (VirtualQuery(inside, out var at, (UIntPtr)size) != UIntPtr.Zero) labels.TryAdd(at.AllocationBase, name);
        }
        var probe = new byte[64];
        var pin = GCHandle.Alloc(probe, GCHandleType.Pinned);
        Label(pin.AddrOfPinnedObject(), "gc");
        pin.Free();
        var big = new byte[200_000];
        pin = GCHandle.Alloc(big, GCHandleType.Pinned);
        Label(pin.AddrOfPinnedObject(), "gc-loh");
        pin.Free();
        var native = Marshal.AllocHGlobal(64);
        Label(native, "process heap (small)");
        Marshal.FreeHGlobal(native);
        native = Marshal.AllocHGlobal(300_000);
        Label(native, "process heap (large)");
        Marshal.FreeHGlobal(native);
        Label(typeof(PaletteWindow).TypeHandle.Value, "loader heap");
        Label(typeof(MemoryMap).GetMethod(nameof(Top))!.MethodHandle.GetFunctionPointer(), "code");        while (address < 0x7FFF_FFFF_0000 && VirtualQuery((IntPtr)address, out var m, (UIntPtr)size) != UIntPtr.Zero)
        {
            long length = (long)m.RegionSize;
            if (m.State == 0x1000) // MEM_COMMIT
            {
                string key = m.Type switch
                {
                    0x1000000 => "image " + Name(process, m.BaseAddress),
                    0x40000 => "mapped " + Name(process, m.BaseAddress),
                    _ => heapSet.Contains(m.AllocationBase) ? $"heap {m.AllocationBase:X}"
                        : $"private {m.AllocationBase:X}" + (labels.TryGetValue(m.AllocationBase, out var label) ? " " + label : $" protect {m.AllocationProtect:X}"),
                };
                int pages = (int)(length / 4096);
                var info = new WORKING_SET_EX[pages];
                for (int i = 0; i < pages; i++) info[i].VirtualAddress = (IntPtr)(address + i * 4096L);
                long resident = 0;
                if (pages > 0 && QueryWorkingSetEx(process, info, pages * Marshal.SizeOf<WORKING_SET_EX>()))
                {
                    foreach (var p in info)
                    {
                        ulong a = (ulong)p.Attributes;
                        if ((a & 1) != 0 && (a & (1UL << 15)) == 0) resident += 4096; // valid and not shared
                    }
                }
                var g = groups.GetValueOrDefault(key);
                groups[key] = (g.Resident + resident, g.Committed + (m.Type == 0x20000 ? length : 0));
            }
            address = (long)m.BaseAddress + length;
        }
        var result = new JsonArray();
        result.Add((JsonNode)JsonValue.Create($"total private resident {groups.Values.Sum(g => g.Resident) / 1048576.0:F1} MB")!);
        foreach (var kind in new[] { "image", "mapped", "heap", "private" })
        {
            var of = groups.Where(g => g.Key.StartsWith(kind, StringComparison.Ordinal)).ToList();
            result.Add((JsonNode)JsonValue.Create($"{kind}: {of.Sum(g => g.Value.Resident) / 1048576.0:F1} MB resident in {of.Count}")!);
        }
        foreach (var g in groups.OrderByDescending(g => g.Value.Resident).Take(count))
        {
            result.Add((JsonNode)JsonValue.Create($"{g.Value.Resident / 1048576.0,6:F2} MB  {g.Key}" + (g.Value.Committed > 0 ? $" (committed {g.Value.Committed / 1048576.0:F1})" : ""))!);
        }
        return result;
    }

    private static string Name(IntPtr process, IntPtr address)
    {
        var sb = new System.Text.StringBuilder(512);
        return GetMappedFileNameW(process, address, sb, 512) > 0 ? Path.GetFileName(sb.ToString()) : "?";
    }
}
