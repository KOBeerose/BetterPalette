// BetterPalette.exe --verify-live <out.json> [names,…]: the features --selftest can only check on fakes, run for real
// against this PC, as far as that's safe without a person:
// - read-only looks at the real machine (the Screenshots folder and its OCR, the Uninstall keys, display modes with
//   CDS_TEST, process stats, the policy keys, the betterpalette:// registration, other launchers' files);
// - self-contained round trips in folders and windows of our own (script commands, the Recycle Bin on a throwaway
//   folder, menus read and run in a helper window, in 7-Zip's File Manager and in a Notepad this run started, that
//   Notepad's selection and a PrintWindow capture of it, one favicon from github.com into the test folder).
// It never sends keys or clicks, never changes a display mode, never runs an uninstaller, never writes the registry,
// and only closes the processes it started (by process id). Like --selftest it uses the per-run test data folder,
// never your settings or clipboard history, and the palette window stays cloaked. Windows it opens (the helpers,
// 7-Zip, Notepad) do show for a few seconds each.
// The report: {"checks": [{name, ok, status: pass|fail|skip, detail, ms}], "needsHuman": […]}. Text read from
// screenshots is never written, only its length.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

internal sealed partial class LiveChecks
{
    public static bool IsFlag(string[] args) => args.Contains("--verify-live");

    public static bool TryRun(string[] args, PaletteWindow palette, Action shutdown)
    {
        int at = Array.IndexOf(args, "--verify-live");
        if (at < 0) return false;
        string Arg(int i) => i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i] : "";
        var output = Arg(at + 1) is { Length: > 0 } o ? Path.GetFullPath(o) : Path.GetFullPath("verify-live.json");
        var only = Arg(at + 2) is { Length: > 0 } names ? names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
        var run = new LiveChecks(palette.Dispatcher, output, only);
        new Thread(() =>
        {
            JsonObject report;
            try { report = run.All(); }
            catch (Exception e) { report = new JsonObject { ["error"] = e.ToString() }; }
            finally { run.KillOwned(); }
            try { File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            palette.Dispatcher.BeginInvoke(shutdown);
        })
        { IsBackground = true, Name = "BetterPalette live checks" }.Start();
        return true;
    }

    /// <summary>What no run of this can show: it needs keys, clicks, a drag, a real change or eyes on the screen.</summary>
    private static readonly (string What, string Why)[] NeedsHuman =
    {
        ("Global hotkeys and double-tap", "RegisterHotKey and the keyboard hook only fire on real key presses; sending keys is off limits here"),
        ("Snippet expansion as you type (the typing hook)", "needs real typing into another app; injected input isn't watched by design"),
        ("Zooming the screen with Alt + scroll, and how smooth it feels", "the wheel hook acts on a real wheel turn with the keys held, and sending input is off limits here; the magnifier itself is driven directly"),
        ("Pasting into other apps (clipboard history, snippets, answers, Replace Selection)", "SendInput Ctrl+V into a window that has the focus"),
        ("The Ctrl+C round trip for selections and Explorer's selected files", "sends Ctrl+C; only the UI Automation half is checked here"),
        ("Drag and drop, in and out of the palette", "a real mouse drag"),
        ("Ctrl+M (Explorer's context menu)", "the menu is built and counted by --selftest, but showing it and choosing an item takes a click"),
        ("Changing the display resolution, keep-or-revert, presets", "would change the screen; only CDS_TEST runs here"),
        ("Running an app's uninstaller, recycling real leftovers", "destructive; the Recycle Bin is only exercised on a throwaway folder"),
        ("The tray icon and its menu", "Shell_NotifyIcon and a popup menu need clicks"),
        ("Menu items in apps this run didn't start (Electron, Qt, Office…)", "reading by UI Automation opens their menus; only our helper, 7-Zip and our own Notepad are driven"),
        ("Media keys, volume, Show Desktop, dark mode, Turn Off Displays", "they change the PC's state"),
        ("Pick Color and Copy Text from Screen", "an overlay and the Snipping Tool, both driven by the mouse"),
        ("How it all looks on screen (acrylic, focus, the HUD, the welcome tour opening by itself)", "the snapshots are off-screen renders"),
    };

    private readonly Dispatcher ui;
    private readonly string outputPath;
    private readonly string[]? only;
    private readonly JsonArray results = new();
    private readonly List<int> owned = new();
    private readonly string work;

    private LiveChecks(Dispatcher ui, string outputPath, string[]? only)
    {
        this.ui = ui;
        this.outputPath = outputPath;
        this.only = only;
        work = Path.Combine(Settings.LocalDirectory, "live");
        Directory.CreateDirectory(work);
    }

    private sealed class SkipException(string why) : Exception(why);

    /// <summary>Runs `body` on its own thread with a time limit. It adds what it saw to the list and returns a problem or null.</summary>
    private void Check(string name, int timeoutSeconds, Func<List<string>, string?> body)
    {
        if (only != null && !only.Any(o => name.StartsWith(o, StringComparison.OrdinalIgnoreCase))) return;
        var saw = new List<string>();
        var sw = Stopwatch.StartNew();
        string status = "pass";
        string? problem = null;
        var task = Task.Factory.StartNew(() => body(saw), TaskCreationOptions.LongRunning);
        try
        {
            if (task.Wait(TimeSpan.FromSeconds(timeoutSeconds))) problem = task.Result;
            else problem = $"timed out after {timeoutSeconds} s";
        }
        catch (AggregateException e)
        {
            var inner = e.Flatten().InnerExceptions[0];
            if (inner is SkipException) { status = "skip"; saw.Insert(0, inner.Message); }
            else problem = $"{inner.GetType().Name}: {inner.Message}";
        }
        if (problem != null) status = "fail";
        string detail;
        lock (saw) detail = string.Join("; ", saw);
        results.Add(new JsonObject
        {
            ["name"] = name, ["ok"] = status != "fail", ["status"] = status,
            ["detail"] = problem == null ? detail : detail.Length == 0 ? problem : $"{problem} | saw: {detail}",
            ["ms"] = sw.ElapsedMilliseconds,
        });
    }

    private JsonObject All()
    {
        var realSettings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterPalette");
        var before = new[] { "settings.json", "snippets.json" }.ToDictionary(f => f, f => Stamp(Path.Combine(realSettings, f)));

        MenuChecks();        // LiveChecks.Windows.cs
        NotepadChecks();     // LiveChecks.Windows.cs
        BrowserChecks();     // LiveChecks.Browser.cs
        ScreenshotChecks();
        UninstallChecks();
        DisplayChecks();
        ZoomChecks();        // LiveChecks.Zoom.cs
        StatsChecks();
        FaviconChecks();
        ScriptChecks();
        ImportChecks();
        ManagedChecks();
        DeepLinkChecks();
        ChildRunChecks();

        Check("isolation: your settings and snippets untouched", 10, saw =>
        {
            saw.Add($"test data folder {Settings.Directory}");
            foreach (var (file, stamp) in before)
            {
                var now = Stamp(Path.Combine(realSettings, file));
                saw.Add($"{file} {(stamp == null ? "absent" : now == stamp ? "unchanged" : "CHANGED")}");
                if (now != stamp) return $"{Path.Combine(realSettings, file)} changed during the run (a running BetterPalette may have saved it; this run never opens it)";
            }
            return Settings.Directory.StartsWith(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BP_HOME")) ? null : "the data folder isn't a test folder";
        });
        Check("cleanup: every process this run started is gone", 15, saw =>
        {
            KillOwned();
            Thread.Sleep(300);
            var alive = owned.Where(Alive).ToList();
            saw.Add($"{owned.Count} started, {alive.Count} still running");
            return alive.Count == 0 ? null : "still running: " + string.Join(", ", alive);
        });

        var list = results.Select(r => r!.AsObject()).ToList();
        return new JsonObject
        {
            ["when"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["exe"] = Environment.ProcessPath,
            ["windows"] = Environment.OSVersion.Version.ToString(),
            ["passed"] = list.Count(r => r["status"]!.GetValue<string>() == "pass"),
            ["failed"] = list.Count(r => r["status"]!.GetValue<string>() == "fail"),
            ["skipped"] = list.Count(r => r["status"]!.GetValue<string>() == "skip"),
            ["checks"] = results,
            ["needsHuman"] = new JsonArray(NeedsHuman.Select(n => (JsonNode)new JsonObject { ["what"] = n.What, ["why"] = n.Why }).ToArray()),
        };
    }

    private static string? Stamp(string file) => File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks + ":" + new FileInfo(file).Length : null;

    // ---- Processes of our own ---------------------------------------------------------------------------

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>Ends what this run started and is still up. Only ever by the ids recorded when they were started.</summary>
    private void KillOwned()
    {
        foreach (var pid in owned.ToList())
        {
            try { using var p = Process.GetProcessById(pid); if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() => { try { result = work(); } catch (Exception e) { error = e; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new InvalidOperationException(error.GetType().Name + ": " + error.Message, error);
        return result;
    }

    private static string Mb(long bytes) => bytes >= 1_048_576 ? $"{bytes / 1_048_576.0:0.#} MB" : $"{bytes / 1024.0:0.#} KB";

    // ---- Screenshots ------------------------------------------------------------------------------------

    private void ScreenshotChecks()
    {
        List<Screenshot> shots = new();
        Check("screenshots: the real folder", 30, saw =>
        {
            var folder = Screenshots.Folder;
            var sw = Stopwatch.StartNew();
            shots = Screenshots.Scan(folder);
            saw.Add($"{FileSearch.Tilde(folder)}: {shots.Count} pictures listed in {sw.ElapsedMilliseconds} ms (400 at most)");
            if (!Directory.Exists(folder)) throw new SkipException("no Screenshots folder on this PC");
            if (shots.Count == 0) throw new SkipException("the Screenshots folder is empty");
            saw.Add($"newest {shots[0].Modified.ToLocalTime():yyyy-MM-dd}, oldest listed {shots[^1].Modified.ToLocalTime():yyyy-MM-dd}");
            saw.Add("types " + string.Join(" ", shots.GroupBy(s => Path.GetExtension(s.Path).ToLowerInvariant()).Select(g => $"{g.Key}×{g.Count()}")));
            if (shots.Zip(shots.Skip(1)).Any(p => p.First.Modified < p.Second.Modified)) return "not newest first";
            return shots.All(s => File.Exists(s.Path)) ? null : "a listed file doesn't exist";
        });
        Check("screenshots: thumbnails for the first rows", 30, saw =>
        {
            if (shots.Count == 0) throw new SkipException("no screenshots");
            var times = new List<long>();
            int failed = 0;
            foreach (var s in shots.Take(12))
            {
                var sw = Stopwatch.StartNew();
                var image = Screenshots.Decode(s.Path, 64);
                times.Add(sw.ElapsedMilliseconds);
                if (image == null || image.Width <= 0 || Math.Abs(image.Width - image.Height) > 0.01) failed++;
            }
            saw.Add($"{times.Count} thumbnails at 64 px: {times.Average():0} ms each on average, slowest {times.Max()} ms, {failed} failed");
            return failed == 0 ? null : $"{failed} of the first {times.Count} pictures gave no square thumbnail";
        });
        Check("screenshots: OCR of the newest 3", 60, saw =>
        {
            if (shots.Count == 0) throw new SkipException("no screenshots");
            var sw = Stopwatch.StartNew();
            global::Windows.Media.Ocr.OcrEngine engine;
            try { engine = Ocr.CreateEngine(); }
            catch (Ocr.UnavailableException) { throw new SkipException("no OCR language installed"); }
            saw.Add($"engine {engine.RecognizerLanguage.LanguageTag} ready in {sw.ElapsedMilliseconds} ms");
            int withText = 0;
            foreach (var s in shots.Take(3))
            {
                sw.Restart();
                var text = Ocr.RecognizeAsync(engine, File.ReadAllBytes(s.Path)).GetAwaiter().GetResult();
                saw.Add($"{Mb(new FileInfo(s.Path).Length)} picture: {text.Length} characters on {text.Split('\n').Length} lines in {sw.ElapsedMilliseconds} ms");
                if (text.Length > 0) withText++;
            }
            return withText > 0 ? null : "none of the newest three screenshots had any text";
        });
        Check("screenshots: date words filter the real list", 20, saw =>
        {
            if (shots.Count == 0) throw new SkipException("no screenshots");
            var culture = CultureInfo.CurrentCulture;
            var newest = shots[0].Modified.ToLocalTime();
            foreach (var word in new[] { newest.ToString("MMMM", culture), newest.ToString("dddd", culture), newest.ToString("yyyy", culture) })
            {
                var hits = shots.Where(s => Screenshots.Matches(s, "", word, culture)).ToList();
                saw.Add($"“{word.ToLower(culture)}” → {hits.Count}");
                if (!hits.Contains(shots[0])) return $"“{word}” doesn't find the newest screenshot, taken on {newest.ToString("D", culture)}";
                // Every hit has the word in its date or its name.
                var wrong = hits.FirstOrDefault(s => !(s.Modified.ToLocalTime().ToString("dddd", culture) + " " + s.Modified.ToLocalTime().ToString("D", culture)).Contains(word, StringComparison.CurrentCultureIgnoreCase)
                                                     && !s.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
                if (wrong != null) return $"“{word}” matched a picture from {wrong.Modified.ToLocalTime().ToString("D", culture)}";
            }
            int none = shots.Count(s => Screenshots.Matches(s, "", "zzqqxxj", culture));
            saw.Add($"“zzqqxxj” → {none}");
            return none == 0 ? null : "a nonsense word matched";
        });
        Check("screenshots: background reading keeps the UI thread free (8 s)", 60, saw =>
        {
            if (shots.Count == 0) throw new SkipException("no screenshots");
            var s = Screenshots.Shared;
            int notified = 0;
            ui.Invoke(() => s.Refresh(ui, () => notified++));
            long worst = 0;
            var until = DateTime.UtcNow.AddSeconds(8);
            var probe = new Stopwatch();
            while (DateTime.UtcNow < until)
            {
                probe.Restart();
                ui.Invoke(() => { }, DispatcherPriority.Input);
                worst = Math.Max(worst, probe.ElapsedMilliseconds);
                Thread.Sleep(40);
            }
            var (scanned, count, pending, unavailable, newestRead) = ui.Invoke(() => (s.Scanned, s.Shots.Count, s.Pending, s.OcrUnavailable, s.Shots.Count > 0 && s.TextOf(s.Shots[0].Path) != null));
            saw.Add($"{count} listed, {count - pending} read in 8 s ({(count - pending) / 8.0:0.#} a second), {notified} refreshes of the list, UI thread never blocked longer than {worst} ms");
            if (!scanned) return "the folder wasn't scanned";
            if (unavailable) throw new SkipException("no OCR language installed");
            if (!newestRead) return "the newest screenshot wasn't read first";
            if (count - pending < 2) return $"only {count - pending} pictures read in 8 s";
            return worst <= 250 ? null : $"the UI thread waited {worst} ms while pictures were read";
        });
    }

    // ---- Uninstall --------------------------------------------------------------------------------------

    private void UninstallChecks()
    {
        Check("apps: shortcuts to one program with different arguments are separate apps", 60, saw =>
        {
            var (links, indexed) = Sta(() =>
            {
                var found = new List<(string File, string Target, string Arguments)>();
                foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) }.Where(Directory.Exists))
                {
                    foreach (var file in Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    {
                        var target = Shell.LinkTarget(file, out var arguments);
                        if (target.Length > 0) found.Add((file, target, arguments));
                    }
                }
                var index = new Core.CoreIndex();
                Providers.Apps(index);
                return (found, index.Catalog.Where(h => h.Kind == Core.Kind.App).ToList());
            });
            var shared = links.GroupBy(l => l.Target, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(l => l.Arguments).Distinct().Count() > 1).ToList();
            saw.Add($"{links.Count} Start Menu shortcuts with a target, {indexed.Count} apps indexed; {shared.Count} programs have shortcuts with different arguments"
                    + (shared.Count == 0 ? "" : ": " + string.Join(", ", shared.Take(5).Select(g => $"{Path.GetFileName(g.Key)} ×{g.Select(l => l.Arguments).Distinct().Count()}"))));
            var titles = indexed.Select(h => h.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = shared.SelectMany(g => g).Select(l => Path.GetFileNameWithoutExtension(l.File))
                .Where(n => !n.Contains("uninstall", StringComparison.OrdinalIgnoreCase) && !titles.Contains(n)).Distinct().ToList();
            return missing.Count == 0 ? null : $"{missing.Count} shortcuts aren't in the index because another shortcut runs the same exe: {string.Join(", ", missing.Take(6))}";
        });

        Check("uninstall: real apps against the registry (read-only)", 90, saw =>
        {
            var (apps, entries) = Sta(() =>
            {
                var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Providers.Apps(new Core.CoreIndex(), targets);
                return (targets, Uninstaller.Entries());
            });
            var candidates = apps.Where(a => Uninstaller.CanUninstall(a.Value)).OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase).ToList();
            var matched = new List<(string Name, string Link, string Exe, UninstallEntry Entry)>();
            foreach (var (link, exe) in candidates)
            {
                var name = Path.GetFileNameWithoutExtension(link);
                if (Uninstaller.Find(name, new[] { link, exe }, entries) is { } entry) matched.Add((name, link, exe, entry));
            }
            saw.Add($"{entries.Count} Uninstall entries, {apps.Count} Start Menu apps with an exe, {candidates.Count} offered Uninstall…, {matched.Count} matched to an entry");
            var problems = new List<string>();
            var roots = Uninstaller.Roots().Select(r => r.TrimEnd('\\')).ToList();
            foreach (var m in matched)
            {
                var (file, args) = Uninstaller.Command(m.Entry);
                bool msi = Path.GetFileName(file).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase);
                if (file.Length == 0) problems.Add($"{m.Name}: no uninstaller in “{m.Entry.UninstallString}”");
                else if (msi && !args.StartsWith("/X{", StringComparison.Ordinal)) problems.Add($"{m.Name}: MSI command {file} {args}");
                else if (!msi && Path.IsPathRooted(file) && !File.Exists(file)) problems.Add($"{m.Name}: {file} doesn't exist (from “{m.Entry.UninstallString}”)");
                foreach (var l in Uninstaller.Leftovers(m.Name, m.Exe, m.Entry))
                {
                    var parent = Path.GetDirectoryName(l.Path.TrimEnd('\\')) ?? "";
                    bool inside = roots.Any(r => l.Path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase) && l.Path.Length > r.Length + 3);
                    if (!inside || roots.Contains(l.Path.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)) problems.Add($"{m.Name}: leftover {l.Path} isn't inside a data folder");
                }
            }
            // One entry claimed by apps in different folders: the match would run the wrong uninstaller for one of them.
            foreach (var g in matched.GroupBy(m => m.Entry.KeyName + "|" + m.Entry.DisplayName).Where(g => g.Select(m => Path.GetDirectoryName(m.Exe)).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1
                                                                                                          && g.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
            {
                var first = g.First();
                var location = Environment.ExpandEnvironmentVariables(first.Entry.InstallLocation).Trim().Trim('"').TrimEnd('\\');
                // Fine when they all live under the entry's install folder (a suite); wrong when the folder is a shared one.
                if (location.Length == 0 || !g.All(m => m.Exe.StartsWith(location + "\\", StringComparison.OrdinalIgnoreCase)) || IsSharedFolder(location))
                    problems.Add($"“{first.Entry.DisplayName}” matched {g.Count()} apps in different folders: {string.Join(", ", g.Select(m => m.Name).Take(4))}");
            }
            foreach (var m in matched.Where(m => Uninstaller.NormalizeName(m.Entry.DisplayName).Length > 0).Take(5))
            {
                var (file, args) = Uninstaller.Command(m.Entry);
                var leftovers = Uninstaller.Leftovers(m.Name, m.Exe, m.Entry);
                var left = leftovers.Count == 0 ? "no leftovers" : string.Join(", ", leftovers.Select(l => $"{FileSearch.Tilde(l.Path)} {Mb(Uninstaller.Size(l.Path))}{(l.Checked ? "" : " (unchecked: holds the uninstaller)")}"));
                saw.Add($"{m.Name} → “{m.Entry.DisplayName}” [{m.Entry.KeyName}] would run {FileSearch.Tilde(file)} {args} · {left}".TrimEnd());
            }
            var unmatched = candidates.Select(c => Path.GetFileNameWithoutExtension(c.Key)).Except(matched.Select(m => m.Name)).Take(8).ToList();
            if (unmatched.Count > 0) saw.Add("no entry for: " + string.Join(", ", unmatched) + (candidates.Count - matched.Count > 8 ? "…" : ""));
            if (problems.Count > 0) return string.Join(" / ", problems.Take(6)) + (problems.Count > 6 ? $" (+{problems.Count - 6} more)" : "");
            return matched.Count > 0 ? null : "no installed app matched an Uninstall entry";
        });

        Check("uninstall: Recycle Bin on a throwaway folder", 60, saw =>
        {
            var name = "BetterPalette live check " + Guid.NewGuid().ToString("N")[..8] + " (safe to delete)";
            var dir = Path.Combine(Path.GetTempPath(), name);
            Directory.CreateDirectory(Path.Combine(dir, "Cache", "deep"));
            File.WriteAllText(Path.Combine(dir, "settings.ini"), "made by BetterPalette --verify-live");
            File.WriteAllBytes(Path.Combine(dir, "Cache", "deep", "blob.bin"), new byte[64 * 1024]);
            var single = Path.Combine(Path.GetTempPath(), name + ".txt");
            File.WriteAllText(single, "made by BetterPalette --verify-live");
            long size = Uninstaller.Size(dir);
            saw.Add($"made {FileSearch.Tilde(dir)} ({Mb(size)}, 2 files) and a file next to it");
            if (size != 64 * 1024 + 35) return $"Size() says {size} bytes";
            using var done = new ManualResetEventSlim();
            int moved = -1;
            string? problem = null;
            var sw = Stopwatch.StartNew();
            Uninstaller.Recycle(new[] { dir, single, Path.Combine(Path.GetTempPath(), name + ".missing") }, IntPtr.Zero, (n, p) => { moved = n; problem = p; done.Set(); });
            if (!done.Wait(45000)) return "IFileOperation didn't finish in 45 s";
            saw.Add($"Recycle() moved {moved} in {sw.ElapsedMilliseconds} ms{(problem == null ? "" : ", problem: " + problem)}");
            if (Directory.Exists(dir) || File.Exists(single)) return "they're still there";
            if (moved != 2 || problem != null) return $"reported {moved} moved, {problem ?? "no problem"}";
            // In the bin, not destroyed: the Recycle Bin's own list (read-only).
            int inBin = Sta(() =>
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return -1;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic bin = shell.NameSpace(10);
                int found = 0;
                foreach (dynamic item in bin.Items())
                {
                    string itemName = item.Name;
                    if (itemName.StartsWith(name, StringComparison.OrdinalIgnoreCase)) found++;
                }
                return found;
            });
            saw.Add(inBin < 0 ? "couldn't list the Recycle Bin" : $"{inBin} of 2 found in the Recycle Bin (restorable)");
            return inBin is 2 or < 0 ? null : "not in the Recycle Bin: were they deleted outright?";
        });
    }

    private static bool IsSharedFolder(string path)
    {
        var p = path.TrimEnd('\\');
        if (p.Length <= 3) return true; // a drive
        foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.Windows,
                                  Environment.SpecialFolder.System, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
                                  Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.DesktopDirectory })
        {
            if (p.Equals(Environment.GetFolderPath(f).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return p.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), StringComparison.OrdinalIgnoreCase);
    }

    // ---- Displays ---------------------------------------------------------------------------------------

    private void DisplayChecks()
    {
        Check("displays: real modes, CDS_TEST only", 30, saw =>
        {
            var sw = Stopwatch.StartNew();
            var (displays, options) = DisplayModes.Options();
            saw.Add($"{displays.Count} display(s), {options.Count} rows in {sw.ElapsedMilliseconds} ms");
            if (displays.Count == 0) return "no display found";
            foreach (var d in displays)
            {
                var mine = options.Where(o => o.Device == d.Device).ToList();
                int all = DisplayModes.Modes(d.Device).Count;
                int current = mine.Count(o => o.IsCurrent);
                int test = DisplayModes.Test(d.Device, d.Current);
                int accepted = mine.Count(o => DisplayModes.Test(d.Device, o.Spec) == DesktopNative.DISP_CHANGE_SUCCESSFUL);
                int bogus = DisplayModes.Test(d.Device, new DisplayModeSpec { Width = 123, Height = 45, Frequency = 7, BitsPerPixel = 32 });
                saw.Add($"{d.Name}{(d.Primary ? " (primary)" : "")}: {d.Current.Label} @ {d.Current.Frequency} Hz, {all} driver modes → {mine.Count} rows, {current} marked current, "
                        + $"CDS_TEST of the current mode → {test}, {accepted}/{mine.Count} rows pass CDS_TEST, 123 × 45 → {bogus}, key {(d.Key.StartsWith(@"\\?\", StringComparison.Ordinal) ? "a device path" : d.Key)}");
                if (current != 1) return $"{d.Name}: {current} rows marked current";
                if (test != DesktopNative.DISP_CHANGE_SUCCESSFUL) return $"{d.Name}: the driver refuses its own current mode in CDS_TEST ({test})";
                if (accepted != mine.Count) return $"{d.Name}: {mine.Count - accepted} listed resolutions fail CDS_TEST";
                if (bogus == DesktopNative.DISP_CHANGE_SUCCESSFUL) return $"{d.Name}: CDS_TEST accepted 123 × 45";
                if (d.Name.Length == 0) return "a display without a name";
            }
            var after = DisplayModes.Displays();
            return after.Select(d => d.Current.Label + d.Current.Frequency).SequenceEqual(displays.Select(d => d.Current.Label + d.Current.Frequency)) ? null : "the mode changed during the test";
        });
    }

    // ---- App stats --------------------------------------------------------------------------------------

    private void StatsChecks()
    {
        Check("app stats: two real samples against Process", 30, saw =>
        {
            var stats = new AppStats();
            var sw = Stopwatch.StartNew();
            var first = stats.Collect();
            long firstMs = sw.ElapsedMilliseconds;
            Thread.Sleep(1000);
            sw.Restart();
            var second = stats.Collect();
            long secondMs = sw.ElapsedMilliseconds;
            // The best of three more: one pass can lose its time slice on a busy PC.
            for (int i = 0; i < 3; i++) { Thread.Sleep(200); sw.Restart(); second = stats.Collect(); secondMs = Math.Min(secondMs, sw.ElapsedMilliseconds); }
            saw.Add($"{second.Count} apps; first pass {firstMs} ms, later passes {secondMs} ms at best");
            if (first.Values.Any(s => s.Cpu != null)) return "CPU on the first pass (there's nothing to compare with yet)";
            foreach (var (label, path) in new[] { ("this process", Environment.ProcessPath ?? ""), ("explorer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) })
            {
                if (!second.TryGetValue(path.ToLowerInvariant(), out var stat)) return $"{label} ({path}) wasn't measured";
                long workingSet = 0, privateBytes = 0;
                int count = 0;
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                {
                    using (p)
                    {
                        try
                        {
                            if (!string.Equals(Processes.ImagePath((uint)p.Id), path, StringComparison.OrdinalIgnoreCase)) continue;
                            workingSet += p.WorkingSet64;
                            privateBytes += p.PrivateMemorySize64;
                            count++;
                        }
                        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    }
                }
                saw.Add($"{label}: {string.Join(" ", AppStats.Badges(stat, CultureInfo.InvariantCulture))} over {count} process(es); Process says working set {Mb(workingSet)}, private bytes {Mb(privateBytes)}");
                if (stat.Cpu is not { } cpu || cpu < 0 || cpu > 100.0 * Environment.ProcessorCount) return $"{label}: CPU {stat.Cpu}";
                // The private working set is part of the working set, and of the same order as the private bytes.
                if (stat.Memory < 1_048_576 || (long)stat.Memory > workingSet * 1.25 + 8 * 1_048_576) return $"{label}: {Mb((long)stat.Memory)} doesn't fit a working set of {Mb(workingSet)}";
            }
            return secondMs <= 250 ? null : $"a pass took {secondMs} ms";
        });
    }

    // ---- Favicons ---------------------------------------------------------------------------------------

    private void FaviconChecks()
    {
        Check("favicons: one real fetch, own origin only", 40, saw =>
        {
            var requested = new List<Uri>();
            Favicons.RequestObserver = u => { lock (requested) requested.Add(u); };
            try
            {
                var rules = Settings.Data.Clone();
                rules.PrivateDomains = new() { "github" };
                ui.Invoke(() => Settings.Update(rules));
                var refused = new[] { "https://github.com/anthropics", "https://gist.github.com/x", "http://localhost:3000/", "http://127.0.0.1:8080/x", "https://[::1]/", "https://intranet/wiki", "https://printer.local/", "ftp://github.com/" }
                    .Where(link => Favicons.Request(link, ui, _ => { })).ToList();
                Thread.Sleep(400);
                int early;
                lock (requested) early = requested.Count;
                saw.Add($"private (“github” on the list), localhost, IPs, single-label and .local hosts: {(refused.Count == 0 && early == 0 ? "no request" : $"{early} requests, accepted {string.Join(", ", refused)}")}");
                if (refused.Count > 0 || early > 0) return "a request was made (or promised) for a host that must never be asked";

                rules = Settings.Data.Clone();
                rules.PrivateDomains = new();
                ui.Invoke(() => Settings.Update(rules));
                var sw = Stopwatch.StartNew();
                var image = Favicons.Fetch("github.com").GetAwaiter().GetResult();
                List<Uri> urls;
                lock (requested) urls = requested.ToList();
                saw.Add($"github.com: {urls.Count} request(s) in {sw.ElapsedMilliseconds} ms ({string.Join(", ", urls)})");
                if (urls.Count == 0) return "nothing was requested";
                if (urls.Any(u => u.Scheme != Uri.UriSchemeHttps || !Favicons.SameSite(u, "github.com"))) return "a request left the site";
                if (image is not BitmapSource bitmap) return "no icon came back";
                var file = Favicons.CacheFile("github.com");
                if (!File.Exists(file)) return "nothing was cached";
                if (!file.StartsWith(Settings.LocalDirectory, StringComparison.OrdinalIgnoreCase)) return "cached outside the test folder: " + file;
                var again = Favicons.Decode(File.ReadAllBytes(file));
                saw.Add($"decoded {bitmap.PixelWidth}×{bitmap.PixelHeight}, cached as a {new FileInfo(file).Length}-byte PNG in the test folder");
                if (again == null || again.PixelWidth != 32 || again.PixelHeight != 32) return "the cached PNG isn't 32 × 32";
                var pixels = new byte[32 * 32 * 4];
                again.CopyPixels(pixels, 32 * 4, 0);
                int opaque = Enumerable.Range(0, 32 * 32).Count(i => pixels[i * 4 + 3] > 0);
                if (opaque < 100) return $"the icon is nearly empty ({opaque} pixels drawn)";
                // The palette's own entry point, from the disk cache this time (test runs never fetch).
                Favicons.ClearMemory();
                using var got = new ManualResetEventSlim();
                int before = urls.Count;
                bool promised = Favicons.Request("https://github.com/pulls", ui, _ => got.Set());
                bool delivered = got.Wait(5000);
                lock (requested) urls = requested.ToList();
                saw.Add($"Request() from the disk cache: {(delivered ? "icon delivered" : "nothing")}, {urls.Count - before} new requests");
                return promised && delivered && urls.Count == before ? null : "the cached icon wasn't served from disk";
            }
            catch (System.Net.Http.HttpRequestException e) { throw new SkipException("no network: " + e.Message); }
            finally { Favicons.RequestObserver = null; }
        });
    }

    // ---- Script commands --------------------------------------------------------------------------------

    private const string Header = "@raycast.schemaVersion 1\n{0} @raycast.title {1}\n{0} @raycast.mode {2}\n{0} @raycast.argument1 {{ \"type\": \"text\", \"placeholder\": \"one\" }}\n"
        + "{0} @raycast.argument2 {{ \"type\": \"text\", \"placeholder\": \"two\", \"optional\": true }}\n{0} @raycast.argument3 {{ \"type\": \"text\", \"placeholder\": \"three\", \"optional\": true }}\n";

    private static string Head(string comment, string title, string mode = "fullOutput") => comment + " " + string.Format(CultureInfo.InvariantCulture, Header, comment, title, mode);

    private void ScriptChecks()
    {
        var dir = ScriptCommands.Directory;
        Directory.CreateDirectory(dir);
        var bom = new UTF8Encoding(true);
        var plain = new UTF8Encoding(false);
        void Put(string name, string text, Encoding encoding, bool unix = false) =>
            File.WriteAllText(Path.Combine(dir, name), unix ? text.Replace("\r\n", "\n") : text.Replace("\r\n", "\n").Replace("\n", "\r\n"), encoding);
        Put("bp live args.ps1", Head("#", "BP Live PS Args") + "param([string]$One, [string]$Two, [string]$Three)\n\"[$One][$Two][$Three]\"\n\"env[$env:BP_ARGUMENT1][$env:BP_ARGUMENT2][$env:BP_ARGUMENT3]\"\n\"café\"\n", bom);
        Put("bp-live-fail.ps1", Head("#", "BP Live PS Fail", "compact") + "\"before\"\n[Console]::Error.WriteLine(\"boom\")\nexit 3\n", bom);
        Put("bp live args.cmd", "@echo off\n" + Head("REM", "BP Live CMD Args") + "echo \"%~1\" \"%~2\" \"%~3\"\nset BP_ARGUMENT\nexit /b 0\n", plain);
        Put("bp-live-fail.cmd", "@echo off\n" + Head("::", "BP Live CMD Fail", "compact") + "echo before\nexit /b 5\n", plain);
        Put("bp-live-args.py", Head("#", "BP Live PY Args") + "import sys, json, os\nprint(json.dumps(sys.argv[1:], ensure_ascii=False))\nprint('env[' + os.environ.get('BP_ARGUMENT1', '') + ']')\nprint('café ✓')\n", plain);
        Put("bp-live-fail.py", Head("#", "BP Live PY Fail", "compact") + "import sys\nprint('before')\nsys.exit(4)\n", plain);
        Put("bp-live-args.sh", "#!/bin/bash\n" + Head("#", "BP Live SH Args") + "printf '[%s]' \"$@\"; echo\necho \"env[$BP_ARGUMENT1]\"\necho 'café ✓'\n", plain, unix: true);
        Put("bp-live-fail.sh", "#!/bin/bash\n" + Head("#", "BP Live SH Fail", "compact") + "echo before\nexit 6\n", plain, unix: true);
        Put("bp-live-long.cmd", "@echo off\n" + Head("REM", "BP Live Long") + "echo started\npowershell -NoProfile -Command \"$PID | Out-File -Encoding ascii '%~dp0long.pid'; Start-Sleep 60\"\necho finished\n", plain);
        Put("bp-live-detached.cmd", "@echo off\n" + Head("REM", "BP Live Detached", "compact") + "echo launched\nstart \"\" /b powershell -NoProfile -Command \"$PID | Out-File -Encoding ascii '%~dp0detached.pid'; Start-Sleep 12\"\n", plain);
        Put("bp-live-inline.ps1", "# @raycast.schemaVersion 1\n# @raycast.title BP Live Inline\n# @raycast.mode inline\n# @raycast.refreshTime 30s\n# @raycast.packageName Live\n# @raycast.needsConfirmation true\n\"one\"\n\"\"\n\"last line\"\n\"\"\n", bom);

        IReadOnlyList<ScriptCommand> all = Array.Empty<ScriptCommand>();
        (bool Ok, string Output, long Ms)? Run(string title, string[] args, TimeSpan? timeout = null, int waitSeconds = 40)
        {
            var c = all.First(x => x.Title == title);
            using var done = new ManualResetEventSlim();
            bool ok = false;
            string output = "";
            var sw = Stopwatch.StartNew();
            ScriptCommands.Run(c, args, (o, text) => { ok = o; output = text; done.Set(); }, timeout);
            return done.Wait(TimeSpan.FromSeconds(waitSeconds)) ? (ok, output.Replace("\r\n", "\n"), sw.ElapsedMilliseconds) : null;
        }
        // Spaces, quotes, a percent sign, cmd's operators, angle brackets, an empty argument in the middle.
        string[] tricky = { "hello world", "say \"hi\" 100%", "a&b|c^d <x>" };
        string[] gap = { "x", "", "z" };

        Check("scripts: the folder scan", 20, saw =>
        {
            all = ScriptCommands.Scan(dir);
            saw.Add($"{all.Count} commands from {Directory.GetFiles(dir).Length} files in the test scripts folder: {string.Join(", ", all.Select(c => $"{Path.GetExtension(c.Path)} {c.Mode}").Distinct())}");
            var inline = all.FirstOrDefault(c => c.Title == "BP Live Inline");
            if (inline == null || inline.Mode != "inline" || inline.RefreshSeconds != 30 || inline.Package != "Live" || !inline.NeedsConfirmation) return "the inline script's headers were misread";
            var args = all.FirstOrDefault(c => c.Title == "BP Live CMD Args");
            if (args == null || args.Arguments.Count != 3 || args.Arguments[0].Optional || !args.Arguments[1].Optional) return "REM-style headers were misread";
            return all.Count == 11 ? null : $"expected 11 commands, found {all.Count}";
        });
        Check("scripts: PowerShell for real", 90, saw =>
        {
            if (Run("BP Live PS Args", tricky) is not { } a) return "didn't finish in 40 s";
            saw.Add($"arguments with spaces, quotes, % and & arrive intact: {a.Ok && a.Output.StartsWith("[hello world][say \"hi\" 100%][a&b|c^d <x>]\n", StringComparison.Ordinal)} ({a.Ms} ms)");
            if (!a.Ok || a.Output != "[hello world][say \"hi\" 100%][a&b|c^d <x>]\nenv[hello world][say \"hi\" 100%][a&b|c^d <x>]\ncafé") return "output: " + a.Output.Replace("\n", "⏎");
            if (Run("BP Live PS Args", gap) is not { } g) return "didn't finish";
            saw.Add("an empty middle argument: " + g.Output.Split('\n')[0]);
            if (!g.Output.StartsWith("[x][][z]\nenv[x][][z]", StringComparison.Ordinal)) return "an empty argument shifted the others: " + g.Output.Replace("\n", "⏎");
            if (Run("BP Live PS Fail", Array.Empty<string>()) is not { } f) return "didn't finish";
            saw.Add($"exit 3 → failed: {!f.Ok}, last line “{ScriptCommands.LastLine(f.Output)}”");
            if (f.Ok || !f.Output.Contains("before", StringComparison.Ordinal) || !f.Output.Contains("boom", StringComparison.Ordinal)) return "exit 3: ok " + f.Ok + ", output " + f.Output.Replace("\n", "⏎");
            if (Run("BP Live Inline", Array.Empty<string>()) is not { } i) return "didn't finish";
            saw.Add($"inline: last line “{ScriptCommands.LastLine(i.Output)}”");
            return ScriptCommands.LastLine(i.Output) == "last line" ? null : "inline last line: " + i.Output.Replace("\n", "⏎");
        });
        Check("scripts: batch files for real", 60, saw =>
        {
            string[] safe = { "hello world", "a&b|c^d <x>", "ok" };
            if (Run("BP Live CMD Args", safe) is not { } a) return "didn't finish in 40 s";
            saw.Add($"spaces and cmd operators stay text: {a.Output.Split('\n')[0]} ({a.Ms} ms)");
            var lines = a.Output.Split('\n');
            if (!a.Ok || lines[0].TrimEnd() != "\"hello world\" \"a&b|c^d <x>\" \"ok\"") return "output: " + a.Output.Replace("\n", "⏎");
            if (!lines.Contains("BP_ARGUMENT1=hello world") || !lines.Contains("BP_ARGUMENT2=a&b|c^d <x>")) return "BP_ARGUMENT variables: " + a.Output.Replace("\n", "⏎");
            if (Run("BP Live CMD Args", gap) is not { } g) return "didn't finish";
            saw.Add("an empty middle argument: " + g.Output.Split('\n')[0]);
            if (g.Output.Split('\n')[0].TrimEnd() != "\"x\" \"\" \"z\"") return "an empty argument shifted the others: " + g.Output.Replace("\n", "⏎");
            foreach (var bad in new[] { "say \"hi\"", "100%", "%PATH%", "two\nlines" })
            {
                if (Run("BP Live CMD Args", new[] { bad }) is not { } r) return "didn't answer";
                if (r.Ok || !r.Output.StartsWith("Batch scripts can't take", StringComparison.Ordinal)) return $"“{bad}” wasn't refused: {r.Output}";
            }
            saw.Add("\", % and line breaks in an argument are refused before cmd.exe starts");
            if (Run("BP Live CMD Fail", Array.Empty<string>()) is not { } f) return "didn't finish";
            saw.Add($"exit /b 5 → failed: {!f.Ok}");
            return !f.Ok && f.Output == "before" ? null : "exit 5: ok " + f.Ok + ", output " + f.Output;
        });
        Check("scripts: Python for real", 60, saw =>
        {
            var c = all.First(x => x.Title == "BP Live PY Args");
            var (start, problem) = ScriptCommands.StartInfo(c, tricky);
            if (start == null) throw new SkipException(problem ?? "no Python");
            saw.Add("interpreter " + start.FileName);
            if (Run("BP Live PY Args", tricky) is not { } a) return "didn't finish in 40 s";
            var want = JsonSerializer.Serialize(tricky, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var got = a.Output.Split('\n')[0];
            saw.Add($"sys.argv {got} ({a.Ms} ms)");
            if (!a.Ok || JsonSerializer.Serialize(JsonSerializer.Deserialize<string[]>(got)) != JsonSerializer.Serialize(tricky)) return $"arguments: {got}, want {want}";
            if (!a.Output.EndsWith("env[hello world]\ncafé ✓", StringComparison.Ordinal)) return "UTF-8 output or BP_ARGUMENT1: " + a.Output.Replace("\n", "⏎");
            if (Run("BP Live PY Args", gap) is not { } g) return "didn't finish";
            if (g.Output.Split('\n')[0] != "[\"x\", \"\", \"z\"]") return "an empty argument: " + g.Output.Split('\n')[0];
            if (Run("BP Live PY Fail", Array.Empty<string>()) is not { } f) return "didn't finish";
            saw.Add($"sys.exit(4) → failed: {!f.Ok}");
            return !f.Ok && f.Output == "before" ? null : "exit 4: ok " + f.Ok + ", output " + f.Output;
        });
        Check("scripts: Git Bash for real", 60, saw =>
        {
            if (ScriptCommands.GitBash() is not { } bash) throw new SkipException("Git for Windows isn't installed");
            saw.Add("interpreter " + bash);
            string[] args = { "hello world", "say \"hi\" 100%", "/tmp/a&b" };
            if (Run("BP Live SH Args", args) is not { } a) return "didn't finish in 40 s";
            saw.Add($"{a.Output.Split('\n')[0]} ({a.Ms} ms)");
            if (!a.Ok || a.Output != "[hello world][say \"hi\" 100%][/tmp/a&b]\nenv[hello world]\ncafé ✓") return "output: " + a.Output.Replace("\n", "⏎");
            if (Run("BP Live SH Args", gap) is not { } g) return "didn't finish";
            if (g.Output.Split('\n')[0] != "[x][][z]") return "an empty argument: " + g.Output.Split('\n')[0];
            if (Run("BP Live SH Fail", Array.Empty<string>()) is not { } f) return "didn't finish";
            saw.Add($"exit 6 → failed: {!f.Ok}");
            return !f.Ok && f.Output == "before" ? null : "exit 6: ok " + f.Ok + ", output " + f.Output;
        });
        Check("scripts: a 3 s time limit ends the script and what it started", 40, saw =>
        {
            var pidFile = Path.Combine(dir, "long.pid");
            File.Delete(pidFile);
            if (Run("BP Live Long", Array.Empty<string>(), TimeSpan.FromSeconds(3), 20) is not { } r) return "the time limit never fired";
            saw.Add($"stopped after {r.Ms} ms: “{r.Output.Replace("\n", " / ")}”");
            if (r.Ok || !r.Output.EndsWith("Stopped after 3 s", StringComparison.Ordinal) || r.Output.Contains("finished", StringComparison.Ordinal)) return "the result: ok " + r.Ok + ", " + r.Output;
            if (r.Ms is < 2900 or > 6000) return $"it took {r.Ms} ms";
            if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile).Trim(), out int child)) { saw.Add("the child PowerShell hadn't started yet, so there was nothing to orphan"); return null; }
            for (int i = 0; i < 20 && Alive(child); i++) Thread.Sleep(100);
            saw.Add($"its child PowerShell (pid {child}) is {(Alive(child) ? "STILL RUNNING" : "gone")}");
            if (Alive(child)) { owned.Add(child); return "the script's child process was orphaned"; }
            return null;
        });
        Check("scripts: a script that leaves a program running reports at once", 60, saw =>
        {
            var pidFile = Path.Combine(dir, "detached.pid");
            File.Delete(pidFile);
            var r = Run("BP Live Detached", Array.Empty<string>(), null, 30);
            for (int i = 0; i < 30 && !File.Exists(pidFile); i++) Thread.Sleep(100);
            if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out int child)) owned.Add(child); // ours to end: it would sleep on
            if (r is not { } done) return "the script's result didn't come while the program it started was still running (it holds the output pipe)";
            saw.Add($"result after {done.Ms} ms: “{done.Output}”, while the program it started ran on");
            if (!done.Ok || ScriptCommands.LastLine(done.Output) != "launched") return "the result: ok " + done.Ok + ", " + done.Output;
            return done.Ms < 5000 ? null : $"the result waited {done.Ms} ms for the background program";
        });
    }

    // ---- Import -----------------------------------------------------------------------------------------

    private void ImportChecks()
    {
        Check("import: the sources on this PC, into the test settings", 40, saw =>
        {
            string? problem = null;
            foreach (var source in Importers.All)
            {
                string? detail;
                try { detail = source.Detect(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { saw.Add($"{source.Name}: couldn't be read ({e.Message})"); problem ??= $"{source.Name}: {e.Message}"; continue; }
                if (detail == null) { saw.Add($"{source.Name}: {Absent(source.Id)}"); continue; }
                var items = source.Read();
                int linksBefore = Settings.Data.Quicklinks.Count, snippetsBefore = SnippetStore.Shared.All.Count;
                var first = ui.Invoke(() => Importers.Apply(items));
                var second = ui.Invoke(() => Importers.Apply(source.Read()));
                // The numbers only: names and links are the user's.
                var found = System.Text.RegularExpressions.Regex.Replace(detail, @" · .*\.json$", "");
                saw.Add($"{source.Name}: found {found}; first import “{first.Status}” (+{Settings.Data.Quicklinks.Count - linksBefore} quicklinks, +{SnippetStore.Shared.All.Count - snippetsBefore} snippets), second “{second.Status}”");
                if (!first.Ok || !second.Ok) problem ??= $"{source.Name}: {first.Detail} / {second.Detail}";
                else if (items.Quicklinks.Count + items.Snippets.Count > 0 && second.Status != "Up to date") problem ??= $"{source.Name}: importing twice added more ({second.Status})";
                else if (items.Quicklinks.Any(q => string.IsNullOrWhiteSpace(q.Name) || string.IsNullOrWhiteSpace(q.Url))) problem ??= $"{source.Name}: a quicklink without a name or a link";
            }
            return problem;
        });
    }

    private static string Absent(string id)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        switch (id)
        {
            case "raycast": return "no raycast*.json export on the Desktop or in Downloads";
            case "flow": return Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FlowLauncher")) || Directory.Exists(Path.Combine(local, "FlowLauncher")) ? "installed, no web searches file" : "not installed";
            case "autohotkey": return Importers.AutoHotkeyFiles().Count == 0 ? "no .ahk scripts in Documents or Startup" : $"{Importers.AutoHotkeyFiles().Count} scripts, no hotstrings";
            case "powertoys":
            {
                if (Importers.CmdPalFile() is { } file) return $"{Path.GetFileName(file)} has no bookmarks";
                var packages = Path.Combine(local, "Packages");
                var state = Directory.Exists(packages) ? Directory.EnumerateDirectories(packages, "Microsoft.CommandPalette*").Select(d => Path.Combine(d, "LocalState")).FirstOrDefault(Directory.Exists) : null;
                if (state == null) return "Command Palette isn't installed";
                var names = Directory.EnumerateFileSystemEntries(state).Select(Path.GetFileName).ToList();
                return $"Command Palette is installed; no bookmarks.json in its LocalState ({(names.Count == 0 ? "empty" : string.Join(", ", names.Take(8)))})";
            }
            default: return "not found";
        }
    }

    // ---- Managed settings -------------------------------------------------------------------------------

    private void ManagedChecks()
    {
        Check("managed settings: the real policy keys (read-only)", 15, saw =>
        {
            foreach (var (hive, label) in new[] { (Registry.LocalMachine, "HKLM"), (Registry.CurrentUser, "HKCU") })
            {
                using var key = hive.OpenSubKey(ManagedPolicy.RegistryPath, writable: false);
                saw.Add(key == null ? $"{label}: no policy key" : $"{label}: {key.ValueCount} values ({string.Join(", ", key.GetValueNames())}), {key.SubKeyCount} lists ({string.Join(", ", key.GetSubKeyNames())})");
            }
            var policy = ManagedPolicy.Load(_ => null, isTestRun: false, ManagedPolicy.RegistrySources());
            saw.Add(policy.IsActive ? $"in force: {policy.Summary}" : "no policy in force");
            if (policy.Ignored.Count > 0) saw.Add("ignored: " + string.Join(", ", policy.Ignored));
            // What this test run itself uses must not be the registry.
            return ManagedPolicy.Current.Source.Contains("registry", StringComparison.Ordinal) ? "this test run read the registry policy" : null;
        });
        Check("managed settings: the ADMX template and its strings", 15, saw =>
        {
            var dir = FindUp(Path.Combine("docs", "managed"));
            if (dir == null) throw new SkipException("docs\\managed isn't next to this build (run from the repository)");
            var admx = XDocument.Load(Path.Combine(dir, "BetterPalette.admx"));
            var adml = XDocument.Load(Path.Combine(dir, "en-US", "BetterPalette.adml"));
            XNamespace ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
            if (admx.Root?.Name != ns + "policyDefinitions" || adml.Root?.Name != ns + "policyDefinitionResources") return "wrong root elements or namespace";
            var strings = adml.Descendants(ns + "string").Select(s => (string?)s.Attribute("id") ?? "").ToList();
            var presentations = adml.Descendants(ns + "presentation").ToDictionary(p => (string?)p.Attribute("id") ?? "", p => p);
            var attributes = admx.Descendants().Attributes().Select(a => a.Value).ToList();
            var usedStrings = attributes.Where(v => v.StartsWith("$(string.", StringComparison.Ordinal)).Select(v => v[9..^1]).Distinct().ToList();
            var usedPresentations = attributes.Where(v => v.StartsWith("$(presentation.", StringComparison.Ordinal)).Select(v => v[15..^1]).Distinct().ToList();
            var policies = admx.Descendants(ns + "policy").ToList();
            saw.Add($"{policies.Count} policies, {usedStrings.Count} strings used of {strings.Count} defined, {usedPresentations.Count} presentations used of {presentations.Count}");
            if (strings.Count != strings.Distinct().Count()) return "a string id is defined twice: " + strings.GroupBy(s => s).First(g => g.Count() > 1).Key;
            if (usedStrings.Except(strings).ToList() is { Count: > 0 } missing) return "strings used but not defined: " + string.Join(", ", missing);
            if (strings.Except(usedStrings).ToList() is { Count: > 0 } unused) return "strings defined but never used: " + string.Join(", ", unused);
            if (usedPresentations.Except(presentations.Keys).ToList() is { Count: > 0 } noPresentation) return "presentations used but not defined: " + string.Join(", ", noPresentation);
            if (presentations.Keys.Except(usedPresentations).ToList() is { Count: > 0 } unusedPresentation) return "presentations never used: " + string.Join(", ", unusedPresentation);
            var names = new List<string>();
            foreach (var p in policies)
            {
                var name = (string?)p.Attribute("name") ?? "";
                names.Add(name);
                if ((string?)p.Attribute("key") != ManagedPolicy.RegistryPath) return $"{name}: key {(string?)p.Attribute("key")}";
                if ((string?)p.Attribute("class") != "Both") return $"{name}: class {(string?)p.Attribute("class")}";
                var elements = p.Element(ns + "elements")?.Elements().ToList() ?? new();
                // Where the value lands: the policy's own valueName, an element's valueName, or a list's subkey.
                var lands = new List<string>();
                if ((string?)p.Attribute("valueName") is { } own) lands.Add(own);
                foreach (var e in elements)
                {
                    if (e.Name == ns + "list")
                    {
                        var key = (string?)e.Attribute("key") ?? "";
                        if (!key.StartsWith(ManagedPolicy.RegistryPath + "\\", StringComparison.Ordinal)) return $"{name}: list key {key}";
                        lands.Add(key[(ManagedPolicy.RegistryPath.Length + 1)..]);
                    }
                    else if ((string?)e.Attribute("valueName") is { } v) lands.Add(v);
                    var id = (string?)e.Attribute("id") ?? "";
                    var presentationId = ((string?)p.Attribute("presentation") ?? "") is { Length: > 16 } pr ? pr[15..^1] : "";
                    if (!presentations.TryGetValue(presentationId, out var presentation) || !presentation.Elements().Any(x => (string?)x.Attribute("refId") == id))
                        return $"{name}: element {id} has no control in presentation “{presentationId}”";
                }
                if (lands.Count != 1 || lands[0] != name) return $"{name}: writes {string.Join(", ", lands)}";
                if (elements.Count == 0 && (p.Element(ns + "enabledValue") == null || p.Element(ns + "disabledValue") == null)) return $"{name}: no enabled/disabled value";
            }
            if (!names.Order().SequenceEqual(ManagedPolicy.Keys.Order())) return "policies differ from the 13 keys: " + string.Join(", ", names.Except(ManagedPolicy.Keys).Concat(ManagedPolicy.Keys.Except(names)));
            var categories = admx.Descendants(ns + "category").Select(c => (string?)c.Attribute("name")).ToList();
            var badRef = admx.Descendants(ns + "parentCategory").Select(c => (string?)c.Attribute("ref")).FirstOrDefault(r => !categories.Contains(r));
            return badRef == null ? null : "unknown category " + badRef;
        });
    }

    /// <summary>A folder of the repository, found by walking up from the exe (dist\ is inside windows\).</summary>
    private static string? FindUp(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    // ---- Deep links -------------------------------------------------------------------------------------

    private void DeepLinkChecks()
    {
        Check("deep links: the betterpalette:// registration (read-only) and every documented form", 15, saw =>
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + DeepLinks.Scheme, writable: false))
            {
                if (key == null) saw.Add("not registered for this account yet (the app registers it at its first normal launch)");
                else
                {
                    using var cmd = key.OpenSubKey(@"shell\open\command", writable: false);
                    var command = cmd?.GetValue(null) as string ?? "";
                    var exe = Uninstaller.Split(command).File;
                    saw.Add($"registered: {command}{(File.Exists(exe) ? "" : " (that exe is gone)")}");
                    if (key.GetValue("URL Protocol") == null) return "the key has no “URL Protocol” value, so Windows won't treat it as a link scheme";
                    if (!command.EndsWith(" \"%1\"", StringComparison.Ordinal) || exe.Length == 0) return "the command doesn't pass the link as one quoted argument";
                    if (!File.Exists(exe)) return "it points at an exe that no longer exists";
                }
            }
            foreach (var (link, want) in new[]
            {
                ("betterpalette://open", "open|"), ("betterpalette://open/", "open|"), ("BetterPalette://OPEN", "open|"),
                ("betterpalette://search?q=100%20usd", "search|100 usd"), ("betterpalette://search?q=5+km+to+mi", "search|5 km to mi"), ("betterpalette://search?q=a%26b%3Dc&x=1", "search|a&b=c"),
                ("betterpalette://search?q=caf%C3%A9", "search|café"), ("betterpalette://search", "search|"),
                ("betterpalette://mode/clipboard", "mode|clipboard"), ("betterpalette://mode/Emoji/", "mode|emoji"), ("betterpalette://mode", "-"),
                ("betterpalette://run?action=sys:lock", "run|sys:lock"), ("betterpalette://run?action=sys%3Alock", "run|sys:lock"), ("betterpalette://run?action=ext:svgl/index", "run|ext:svgl/index"),
                ("betterpalette://run", "-"), ("betterpalette://settings", "settings|"), ("betterpalette://settings/ai", "settings|ai"), ("betterpalette://settings/Keywords", "settings|keywords"),
                ("betterpalette://nonsense", "-"), ("https://open", "-"), ("betterpalette:", "-"), ("", "-"),
            })
            {
                var parsed = DeepLinks.Parse(link);
                var got = parsed is { } p ? $"{p.Verb}|{p.Argument}" : "-";
                if (got != want) return $"{link} → {got}, want {want}";
            }
            saw.Add("22 link forms parse as documented");
            var fromArgs = DeepLinks.FromArgs(new[] { "--settings", "betterpalette://mode/files" });
            return fromArgs == "betterpalette://mode/files" && DeepLinks.FromArgs(new[] { "--selftest", "x.json" }) == null ? null : "FromArgs";
        });
    }

    // ---- The other test modes, as child runs ------------------------------------------------------------

    private (int Exit, bool TimedOut) RunSelf(int timeoutSeconds, params string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = work };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        owned.Add(p.Id);
        if (p.WaitForExit(timeoutSeconds * 1000)) return (p.ExitCode, false);
        try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        return (-1, true);
    }

    private void ChildRunChecks()
    {
        Check("welcome tour: every page renders, light and dark", 120, saw =>
        {
            foreach (var theme in new[] { "light", "dark" })
            {
                var dir = Path.Combine(work, "onboarding-" + theme);
                var (_, timedOut) = RunSelf(50, "--snapshot-onboarding", dir, theme);
                if (timedOut) return $"{theme}: timed out";
                if (File.Exists(Path.Combine(dir, "error.txt"))) return $"{theme}: {File.ReadAllText(Path.Combine(dir, "error.txt")).Split('\n')[0]}";
                var pages = Directory.Exists(dir) ? Directory.GetFiles(dir, "onboarding-*.png") : Array.Empty<string>();
                var luma = new List<double>();
                foreach (var png in pages.Order())
                {
                    var (_, _, mean, colours) = Picture(File.ReadAllBytes(png));
                    luma.Add(mean);
                    if (colours < 12) return $"{theme}: {Path.GetFileName(png)} is nearly blank ({colours} colours)";
                }
                saw.Add($"{theme}: {pages.Length} pages, mean brightness {(luma.Count == 0 ? 0 : luma.Average()):0}");
                if (pages.Length != 5) return $"{theme}: {pages.Length} pages";
                if (theme == "light" ? luma.Average() < 150 : luma.Average() > 100) return $"{theme}: the pages aren't {theme} (brightness {luma.Average():0})";
            }
            return null;
        });
        Check("extensions: the sandbox probe", 90, saw =>
        {
            var file = Path.Combine(work, "sandbox-probe.json");
            File.Delete(file);
            var (_, timedOut) = RunSelf(70, "--sandbox-probe", file);
            if (timedOut || !File.Exists(file)) return timedOut ? "timed out" : "no report";
            var report = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            string? problem = null;
            foreach (var mode in new[] { "appContainer", "runsPrograms" })
            {
                var m = report[mode]?.AsObject();
                if (m == null) { problem ??= mode + " missing"; continue; }
                if (m["error"] is { } error) throw new SkipException(error.ToString());
                var results = m["results"] as JsonObject;
                saw.Add($"{mode}: {m["isolation"]} with {m["node"]}, exit {m["exitCode"]}, {m["ms"]} ms: " + (results == null ? "no results" : string.Join(", ", results.Select(kv => $"{kv.Key}={kv.Value}"))));
                if (results == null || m["timedOut"] != null) problem ??= $"{mode}: no results";
            }
            return problem;
        });
        Check("extensions: svgl for real (ext-test svgl/index)", 150, saw =>
        {
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterPalette", "extensions", "svgl");
            if (!Directory.Exists(installed)) throw new SkipException("svgl isn't installed (windows\\install-extension.ps1 svgl)");
            var file = Path.Combine(work, "ext-svgl.json");
            File.Delete(file);
            var (_, timedOut) = RunSelf(120, "--ext-test", "svgl/index", file);
            if (timedOut || !File.Exists(file)) return timedOut ? "timed out" : "no report";
            var r = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            if (r["error"] is { } error) return error.ToString();
            int rows = r["rowCount"]?.GetValue<int>() ?? 0;
            var unimplemented = r["unimplemented"]?.ToJsonString() ?? "";
            saw.Add($"{rows} rows, first render {r["firstRenderMs"]} ms, {r["kind"]} view, isolation {r["isolation"]}, node {r["node"]}, {(r["actions"] as JsonArray)?.Count ?? 0} actions on the first row, unimplemented calls {unimplemented}");
            if (r["failure"] is { } failure) return "the command failed: " + failure;
            return rows > 100 ? null : $"only {rows} rows (svgl lists about a thousand icons; no network?)";
        });
    }

    /// <summary>A PNG's size, mean brightness (0-255) and how many distinct colours a sample of it has.</summary>
    private static (int Width, int Height, double Mean, int Colours) Picture(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        var colours = new HashSet<int>();
        double sum = 0;
        int n = 0;
        for (int i = 0; i < px.Length; i += 4 * 7)
        {
            colours.Add(px[i] | px[i + 1] << 8 | px[i + 2] << 16);
            sum += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
            n++;
        }
        return (w, h, n == 0 ? 0 : sum / n, colours.Count);
    }
}
