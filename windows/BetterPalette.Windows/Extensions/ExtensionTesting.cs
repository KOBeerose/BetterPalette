// Headless checks for Raycast extensions on Windows: the named --selftest checks (ExtensionChecks.Run, called from
// SelfTestChecks.cs) and three command-line tools, all in a test run's own temp folder:
//   BetterPalette.exe --ext-test <name/cmd|@fixture> [out.json]   runs a command through the real host and sandbox, like
//                                                               the Mac's --ext-test (rows, actions, requests, isolation)
//   BetterPalette.exe --ext-snapshot <dir>                       the fixture's list, detail, form and grid as PNGs
//   BetterPalette.exe --sandbox-probe [out.json]                 what an extension process can and can't reach
// Nothing is opened, pasted or copied for real: side effects are recorded. The fixture extension is
// windows/fixtures/extensions/bp-fixture (plain JS against the vendored runtime, no npm packages).

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static partial class ExtensionTesting
{
    public static readonly string[] Flags = { "--ext-test", "--ext-snapshot", "--sandbox-probe" };

    public static bool IsTestFlag(string[] args) => args.Any(a => Flags.Contains(a));

    /// <summary>windows\fixtures (next to dist\), found by walking up from the exe; or $BP_EXT_FIXTURES.</summary>
    public static string? FixturesDirectory()
    {
        var env = Environment.GetEnvironmentVariable("BP_EXT_FIXTURES");
        if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures");
            if (Directory.Exists(Path.Combine(candidate, "extensions", "bp-fixture"))) return candidate;
            candidate = Path.Combine(dir.FullName, "windows", "fixtures");
            if (Directory.Exists(Path.Combine(candidate, "extensions", "bp-fixture"))) return candidate;
        }
        return null;
    }

    /// <summary>Copies the fixture into this test run's extensions folder and records it in extensions.lock.json the way
    /// install-extension.ps1 would (no capabilities: no network, no child processes).</summary>
    public static InstalledExtension? InstallFixture(string name = "bp-fixture", params string[] capabilities)
    {
        if (!Settings.IsTestRun || FixturesDirectory() is not { } fixtures) return null;
        var source = Path.Combine(fixtures, "extensions", name);
        var dest = Path.Combine(ExtensionRegistry.InstallDirectory, name);
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        JsonObject lockJson;
        try { lockJson = JsonNode.Parse(File.ReadAllText(ExtensionRegistry.LockFile)) as JsonObject ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { lockJson = new(); }
        if (lockJson["extensions"] is not JsonObject all) lockJson["extensions"] = all = new JsonObject();
        all[name] = new JsonObject
        {
            ["title"] = "BP Fixture", ["source"] = new JsonObject { ["repo_path"] = "windows/fixtures/extensions/" + name, ["commit"] = "fixture" },
            ["capabilities"] = new JsonArray(capabilities.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
        };
        File.WriteAllText(ExtensionRegistry.LockFile, lockJson.ToJsonString());
        ExtensionRegistry.Reload();
        return ExtensionRegistry.Installed.FirstOrDefault(e => e.Name == name);
    }

    /// <summary>--perf: `count` copies of the fixture under other names (bp-perf-01, "Perf Extension 01"…), as on a PC with
    /// many extensions, so opening Settings is measured with a long "Extensions" sidebar. RemoveCopies takes them away.</summary>
    public static int InstallCopies(int count)
    {
        if (!Settings.IsTestRun || FixturesDirectory() is not { } fixtures) return 0;
        var source = Path.Combine(fixtures, "extensions", "bp-fixture");
        JsonObject lockJson;
        try { lockJson = JsonNode.Parse(File.ReadAllText(ExtensionRegistry.LockFile)) as JsonObject ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { lockJson = new(); }
        if (lockJson["extensions"] is not JsonObject all) lockJson["extensions"] = all = new JsonObject();
        for (int i = 1; i <= count; i++)
        {
            var name = $"bp-perf-{i:00}";
            var dest = Path.Combine(ExtensionRegistry.InstallDirectory, name);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(dest, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
            var manifest = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(dest, "package.json")))!;
            manifest["name"] = name;
            manifest["title"] = $"Perf Extension {i:00}";
            File.WriteAllText(Path.Combine(dest, "package.json"), manifest.ToJsonString());
            all[name] = new JsonObject { ["title"] = manifest["title"]!.ToString(), ["source"] = new JsonObject { ["commit"] = "fixture" }, ["capabilities"] = new JsonArray("network") };
        }
        Directory.CreateDirectory(ExtensionRegistry.InstallDirectory);
        File.WriteAllText(ExtensionRegistry.LockFile, lockJson.ToJsonString());
        ExtensionRegistry.Reload();
        return ExtensionRegistry.Installed.Count(e => e.Name.StartsWith("bp-perf-", StringComparison.Ordinal));
    }

    public static void RemoveCopies()
    {
        // Only their folders and lock entries: they never ran, so there's no sandbox profile, secret or setting to undo.
        if (!Settings.IsTestRun || !Directory.Exists(ExtensionRegistry.InstallDirectory)) return;
        foreach (var dir in Directory.EnumerateDirectories(ExtensionRegistry.InstallDirectory, "bp-perf-*").ToList()) Directory.Delete(dir, recursive: true);
        try
        {
            if (JsonNode.Parse(File.ReadAllText(ExtensionRegistry.LockFile)) is JsonObject lockJson && lockJson["extensions"] is JsonObject all)
            {
                foreach (var name in all.Select(x => x.Key).Where(k => k.StartsWith("bp-perf-", StringComparison.Ordinal)).ToList()) all.Remove(name);
                File.WriteAllText(ExtensionRegistry.LockFile, lockJson.ToJsonString());
            }
        }
        catch (Exception e) when (e is IOException or JsonException) { }
        ExtensionRegistry.Reload();
    }

    /// <summary>Runs the dispatcher until `until` holds or the time is up (the host's callbacks arrive through it).</summary>
    public static bool Pump(Func<bool> until, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        var dispatcher = Dispatcher.CurrentDispatcher;
        while (!until() && sw.ElapsedMilliseconds < timeoutMs)
        {
            var frame = new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        return until();
    }

    // ---- Command-line tools ------------------------------------------------------------------------------------------

    /// <summary>Handles --ext-test, --ext-snapshot and --sandbox-probe once the palette exists; true if it did.</summary>
    public static bool TryRun(string[] args, PaletteWindow palette, Action shutdown)
    {
        int test = Array.IndexOf(args, "--ext-test"), snap = Array.IndexOf(args, "--ext-snapshot"), probe = Array.IndexOf(args, "--sandbox-probe");
        if (test < 0 && snap < 0 && probe < 0) return false;
        string Arg(int i, string fallback) => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : fallback;
        palette.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (probe >= 0) File.WriteAllText(Arg(probe, "sandbox-probe.json"), Indented(new JsonObject { ["appContainer"] = SandboxProbe(), ["runsPrograms"] = SandboxProbe(runsPrograms: true) }));
                if (test >= 0)
                {
                    var target = Arg(test, "@fixture");
                    var output = test + 2 < args.Length && !args[test + 2].StartsWith("--", StringComparison.Ordinal) ? args[test + 2] : "ext-test.json";
                    File.WriteAllText(output, Indented(ExtTest(palette, target)));
                }
                if (snap >= 0)
                {
                    Snapshot(palette, Arg(snap, "ext-snapshots"));
                    // --ext-snapshot <dir> <name/cmd>: an installed grid command too, with its real images (see SnapshotInstalled).
                    if (snap + 2 < args.Length && !args[snap + 2].StartsWith("--", StringComparison.Ordinal)) SnapshotInstalled(palette, Arg(snap, "ext-snapshots"), args[snap + 2]);
                }
            }
            catch (Exception e)
            {
                File.WriteAllText("ext-error.txt", e.ToString());
            }
            shutdown();
        });
        return true;
    }

    private static string Indented(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>--ext-test: "@fixture" installs and runs the fixture's list; "name/cmd" runs an installed command
    /// (from %LOCALAPPDATA%\BetterPalette\extensions, or $BP_EXT_ROOT).</summary>
    private static JsonObject ExtTest(PaletteWindow palette, string target)
    {
        var report = new JsonObject { ["target"] = target };
        if (target == "@fixture") { InstallFixture(); target = "bp-fixture/list"; }
        else if (target.StartsWith("bp-fixture/", StringComparison.Ordinal)) InstallFixture();
        else CopyInstalled(target);
        var effects = new JsonArray();
        var session = palette.TestOpenExtension("ext:" + target, (m, p) => effects.Add(new JsonObject { ["method"] = m, ["params"] = p.DeepClone() }));
        if (session == null) { report["error"] = "not installed"; return report; }
        var sw = Stopwatch.StartNew();
        Pump(() => session.HasRendered && !session.IsLoading || session.Failure != null || session.Prefs != null, 20000);
        report["firstRenderMs"] = session.Host.FirstRenderAt is { } first ? (int)(first - session.Host.StartedAt).TotalMilliseconds : -1;
        report["failure"] = session.Failure;
        report["isolation"] = session.Host.Isolation;
        report["isolationNote"] = session.Host.IsolationNote;
        report["node"] = session.Host.NodePath + (session.Host.NodePinned ? "" : " (test stand-in)");
        report["kind"] = session.Current?.Kind;
        report["rows"] = new JsonArray(palette.TestRows.Take(40).Select(r => (JsonNode?)JsonValue.Create($"{(r.Section != null ? "§" + r.Section + " " : "")}{r.Title} | {r.Subtitle} | {r.Accessory}")).ToArray());
        report["rowCount"] = palette.TestRows.Count;
        report["actions"] = new JsonArray(palette.TestExtensionActions().Select(a => (JsonNode?)JsonValue.Create($"{a.Title} [{a.Shortcut}]")).ToArray());
        report["detail"] = palette.TestDetailText;
        report["requests"] = JsonSerializer.SerializeToNode(session.Host.RequestCounts);
        report["unimplemented"] = JsonSerializer.SerializeToNode(session.Host.Unimplemented);
        report["sideEffects"] = effects;
        if (palette.TestTiles is { Count: > 0 } tiles)
        {
            palette.Prewarm();
            report["grid"] = GridReport(palette, session, tiles);
        }
        palette.TestLeaveExtension();
        return report;
    }

    /// <summary>A real copy of an installed extension (and the lock file) into this test run's folder.</summary>
    private static void CopyInstalled(string target)
    {
        var real = Environment.GetEnvironmentVariable("BP_EXT_ROOT");
        if (string.IsNullOrEmpty(real)) real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterPalette", "extensions");
        var name = target.Split('/')[0];
        CopyDirectory(Path.Combine(real, name), Path.Combine(ExtensionRegistry.InstallDirectory, name));
        if (File.Exists(Path.Combine(real, "extensions.lock.json"))) File.Copy(Path.Combine(real, "extensions.lock.json"), ExtensionRegistry.LockFile, true);
        ExtensionRegistry.Reload();
    }

    /// <summary>A grid's layout and what scrolling it costs on the UI thread: every wheel notch from top to bottom is
    /// laid out and drawn (OnRender) and timed, then a typed filter. Images only load where the run may fetch them.</summary>
    private static JsonObject GridReport(PaletteWindow palette, ExtensionSession session, IReadOnlyList<ResultsList.Tile> tiles)
    {
        var grid = new JsonObject
        {
            ["tiles"] = tiles.Count,
            ["style"] = session.Current?.GridStyle.ToString(),
            ["firstContent"] = session.Visible.Count > 0 ? ExtTileContent.From(session.Visible[0].Icon, session.Host.Ext).Kind.ToString() + " " + ExtTileContent.From(session.Visible[0].Icon, session.Host.Ext).Key : null,
        };
        Pump(() => false, 300);
        palette.TestRenderList();
        var frames = new List<double>();
        var draws = new List<double>();
        int drawn = 0, lastFirst = -1, still = 0, notches = 0;
        var trace = Perf.Trace;
        var phases = new Dictionary<string, List<double>>();
        Perf.Trace = (name, ms) =>
        {
            if (name == "render:list") draws.Add(ms);
            else if (name.StartsWith("tiles:", StringComparison.Ordinal)) { if (!phases.TryGetValue(name, out var l)) phases[name] = l = new(); l.Add(ms); }
        };
        try
        {
            for (; notches < 600 && still < 6; notches++)
            {
                palette.TestScrollResults(1);
                frames.Add(Stopwatch.GetElapsedTime(0, palette.TestRenderList()).TotalMilliseconds);
                drawn = Math.Max(drawn, palette.TestTileDraw.Drawn);
                int first = palette.TestFirstVisibleRow;
                still = first == lastFirst ? still + 1 : 0; // the bottom: the first tile on screen no longer changes
                lastFirst = first;
            }
        }
        finally { Perf.Trace = trace; }
        grid["scrollNotches"] = notches;
        grid["scrollFirstFrameMs"] = Math.Round(frames[0], 2); // includes first-use costs (JIT, fonts)
        var warm = frames.Skip(3).Order().ToList();
        draws.Sort();
        if (warm.Count > 0)
        {
            grid["scrollFrameMsP50"] = Math.Round(warm[warm.Count / 2], 2);
            grid["scrollFrameMsP95"] = Math.Round(warm[(int)(warm.Count * 0.95)], 2);
            grid["scrollFrameMsMax"] = Math.Round(warm[^1], 2);
        }
        if (draws.Count > 0)
        {
            grid["drawMsP50"] = Math.Round(draws[draws.Count / 2], 2);
            grid["drawMsP95"] = Math.Round(draws[(int)(draws.Count * 0.95)], 2);
            grid["drawMsMax"] = Math.Round(draws[^1], 2);
        }
        foreach (var (name, list) in phases)
        {
            list.Sort();
            grid[name + "MsP50/P95/Max"] = $"{list[list.Count / 2]:0.00} / {list[(int)(list.Count * 0.95)]:0.00} / {list[^1]:0.00}";
        }
        grid["tilesDrawnPerFrameMax"] = drawn;
        // A keystroke: filter, rebuild the rows and lay the tiles out (the first one pays for first use).
        var typing = new List<double>();
        foreach (var text in new[] { "a", "", "s", "", "c", "co", "cod", "" })
        {
            var sw = Stopwatch.StartNew();
            palette.TestType(text);
            palette.TestRenderList();
            typing.Add(Math.Round(sw.Elapsed.TotalMilliseconds, 2));
            if (text == "a") grid["filterRows"] = palette.TestRows.Count;
        }
        grid["keystrokeMs"] = new JsonArray(typing.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray());
        if (palette.TestTileCache is { } cache)
        {
            Pump(() => cache.Idle, 5000);
            grid["imagesDecoded"] = cache.Loaded;
            grid["imagesKept"] = cache.Count;
            grid["imageCacheMB"] = Math.Round(cache.Bytes / 1048576.0, 1);
        }
        return grid;
    }

    /// <summary>--ext-snapshot &lt;dir&gt; &lt;name/cmd&gt;: an installed command's grid as PNGs (top, and a few screens down),
    /// with its real images. This is the one test tool that lets the tiles on screen be fetched from the extension's own
    /// image hosts (ExtensionIcons.AllowRemoteInTests); nothing else in a test run touches the network.</summary>
    private static void SnapshotInstalled(PaletteWindow palette, string dir, string target)
    {
        CopyInstalled(target);
        ExtensionIcons.AllowRemoteInTests = true;
        try
        {
            var session = palette.TestOpenExtension("ext:" + target, (_, _) => { });
            if (session == null) return;
            Pump(() => session.HasRendered && !session.IsLoading || session.Failure != null, 30000);
            var name = target.Replace('/', '-');
            var report = new JsonObject { ["target"] = target, ["failure"] = session.Failure, ["rows"] = palette.TestRows.Count };
            void Shot(string suffix)
            {
                var sw = Stopwatch.StartNew();
                palette.TestRenderList();
                // Until every tile on screen has its image, or a few seconds.
                Pump(() => { palette.TestRenderList(); var d = palette.TestTileDraw; return d.Drawn > 0 && d.WithImage == d.Drawn && palette.TestTileCache?.Idle == true; }, 12000);
                report["imagesMs" + suffix] = sw.ElapsedMilliseconds;
                report["tiles" + suffix] = $"{palette.TestTileDraw.WithImage} of {palette.TestTileDraw.Drawn} drawn tiles have their image";
                Save(palette, Path.Combine(dir, $"palette-ext-{name}{suffix}.png"));
            }
            Shot("");
            if (palette.TestTiles != null)
            {
                var frames = new List<double>();
                for (int i = 0; i < 12; i++)
                {
                    palette.TestScrollResults(1);
                    frames.Add(Stopwatch.GetElapsedTime(0, palette.TestRenderList()).TotalMilliseconds);
                }
                report["scrollFrameMs"] = new JsonArray(frames.Select(f => (JsonNode?)JsonValue.Create(Math.Round(f, 2))).ToArray());
                Shot("-scrolled");
                if (palette.TestTileCache is { } cache)
                {
                    report["imageCache"] = $"{cache.Loaded} decoded, {cache.Count} kept, {cache.Bytes / 1048576.0:0.0} MB";
                    report["failed"] = new JsonArray(cache.FailedKeys.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                    // What couldn't be drawn, kept next to the PNGs (to see what SvgLite lacks).
                    foreach (var key in cache.FailedKeys.Where(k => k.StartsWith("url:", StringComparison.Ordinal)).Take(8))
                    {
                        var url = key[4..key.LastIndexOf('@')];
                        var cached = ExtensionIcons.RemoteCacheFile(url);
                        if (File.Exists(cached)) File.Copy(cached, Path.Combine(dir, "failed-" + Path.GetFileName(new Uri(url).AbsolutePath)), true);
                    }
                }
            }
            File.WriteAllText(Path.Combine(dir, $"palette-ext-{name}.json"), Indented(report));
            palette.TestLeaveExtension();
        }
        finally { ExtensionIcons.AllowRemoteInTests = false; }
    }

    private static void CopyDirectory(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    /// <summary>--ext-snapshot: the fixture's commands rendered in the cloaked palette, saved as PNGs.</summary>
    private static void Snapshot(PaletteWindow palette, string dir)
    {
        Directory.CreateDirectory(dir);
        InstallFixture();
        palette.Prewarm();
        foreach (var (name, setup) in new (string, Action<ExtensionSession>?)[]
        {
            ("list", null),
            ("list-actions", _ => palette.TestKey(Key.K, ModifierKeys.Control)),
            ("detail", null),
            ("form", null),
            ("grid", null),
            ("tiles", null),
            ("tiles-scrolled", _ => palette.TestSelect(47)),
            ("preferences", s => s.ShowPreferences(ExtensionSession.After.Relaunch)),
        })
        {
            var command = name.Split('-')[0] is "preferences" ? "list" : name.Split('-')[0];
            var session = palette.TestOpenExtension($"ext:bp-fixture/{command}", (_, _) => { });
            if (session == null) continue;
            Pump(() => session.HasRendered && !session.IsLoading || session.Failure != null, 15000);
            setup?.Invoke(session);
            Pump(() => false, 400); // icons and layout
            if (palette.TestTiles != null) Pump(() => { palette.TestRenderList(); return palette.TestTileCache?.Idle == true; }, 5000); // the tiles' images
            Pump(() => false, 100);
            Save(palette, Path.Combine(dir, $"palette-ext-{name}.png"));
            palette.TestLeaveExtension();
        }
        // Settings → Raycast Extensions with the fixture installed (off-screen, as --snapshot-settings does).
        var settings = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
        };
        settings.Show();
        var pages = Path.Combine(dir, "settings");
        settings.Snapshot(pages);
        settings.Close();
        var page = Path.Combine(pages, "settings-extensions.png");
        if (File.Exists(page)) File.Copy(page, Path.Combine(dir, "settings-extensions.png"), true);
        SnapshotStore(palette, dir); // the Extension Store against the local mock (ExtensionTesting.Store.cs)
    }

    private static void Save(Window palette, string file)
    {
        var root = (FrameworkElement)palette.Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(palette);
        double w = root.ActualWidth, h = root.ActualHeight;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x33)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    // ---- Sandbox probe -----------------------------------------------------------------------------------------------

    /// <summary>Starts node in an extension's sandbox with a script that tries to read and write various places, and
    /// reports what happened, plus whether its token really is an AppContainer token (asked from outside).</summary>
    public static JsonObject SandboxProbe(bool network = false, bool runsPrograms = false)
    {
        var report = new JsonObject();
        var (node, pinned, why) = NodeRuntime.Resolve();
        if (node == null) { report["error"] = why; return report; }
        report["node"] = node + (pinned ? "" : " (test stand-in)");
        var ext = Path.Combine(ExtensionRegistry.InstallDirectory, "bp-probe");
        var support = ExtensionRegistry.SupportDirectory("bp-probe");
        Directory.CreateDirectory(ext);
        Directory.CreateDirectory(support);
        File.WriteAllText(Path.Combine(ext, "package.json"), "{\"name\":\"bp-probe\"}");
        var secret = Path.Combine(Settings.LocalDirectory, "secrets-probe.txt");
        File.WriteAllText(secret, "not for extensions");
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var targets = new JsonObject
        {
            ["ownPackageJson"] = Path.Combine(ext, "package.json"),
            ["documents"] = documents,
            ["userProfile"] = profile,
            ["betterPaletteData"] = secret,
            ["writeOwnFolder"] = Path.Combine(ext, "written.txt"),
            ["writeSupport"] = Path.Combine(support, "written.txt"),
            ["writeProfile"] = Path.Combine(profile, "bp-probe-written.txt"),
        };
        // node -e: no file needed; reports each attempt as ok or its error code.
        const string script = """
            const fs = require("fs"); const t = JSON.parse(process.argv[1]); const out = {};
            const tryIt = (k, f) => { try { f(); out[k] = "ok"; } catch (e) { out[k] = e.code || String(e.message); } };
            tryIt("ownPackageJson", () => fs.readFileSync(t.ownPackageJson));
            tryIt("documents", () => fs.readdirSync(t.documents));
            tryIt("userProfile", () => fs.readdirSync(t.userProfile));
            tryIt("betterPaletteData", () => fs.readFileSync(t.betterPaletteData));
            tryIt("writeOwnFolder", () => fs.writeFileSync(t.writeOwnFolder, "x"));
            tryIt("writeSupport", () => fs.writeFileSync(t.writeSupport, "x"));
            tryIt("writeProfile", () => fs.writeFileSync(t.writeProfile, "x"));
            tryIt("tempDir", () => fs.writeFileSync(require("path").join(require("os").tmpdir(), "bp-probe.txt"), "x"));
            tryIt("childProcess", () => require("child_process").execFileSync(process.env.SystemRoot + "\\System32\\whoami.exe"));
            process.stdout.write(JSON.stringify(out));
            """;
        var policy = new SandboxPolicy
        {
            ContainerName = SandboxPolicy.ContainerFor("bp-probe"), Network = network, AppContainer = !runsPrograms, ChildProcesses = runsPrograms,
            SharedReadDirs = new[] { Path.GetDirectoryName(node)!, NodeRuntime.RuntimeDirectory }, ReadDirs = new[] { ext }, WriteDirs = new[] { support },
        };
        var sw = Stopwatch.StartNew();
        var custom = Environment.GetEnvironmentVariable("BP_PROBE_SCRIPT"); // debugging a launch: any other script
        using var p = ExtensionSandbox.Start(node, new[] { "--preserve-symlinks", "--preserve-symlinks-main", "-r", NodeRuntime.WindowsOverlayScript, "-e", string.IsNullOrEmpty(custom) ? script : custom, targets.ToJsonString() }, ext,
            ExtensionHost.ChildEnvironment(runsPrograms), policy, out var note);
        p.Input.Dispose();
        var readOut = Task.Run(() => new StreamReader(p.Output, Encoding.UTF8).ReadToEnd());
        var readErr = Task.Run(() => new StreamReader(p.Error, Encoding.UTF8).ReadToEnd());
        if (!p.WaitForExit(15000)) { report["timedOut"] = true; p.Kill(); }
        var stdout = readOut.Wait(3000) ? readOut.Result : "";
        var stderr = readErr.Wait(1000) ? readErr.Result : "";
        report["isolation"] = p.Isolation;
        report["isolationNote"] = note;
        report["containerSid"] = p.ContainerSid;
        report["ms"] = sw.ElapsedMilliseconds;
        report["exitCode"] = p.ExitCode;
        try { report["results"] = JsonNode.Parse(stdout); }
        catch (JsonException) { report["stdout"] = stdout; }
        if (stderr.Length > 0) report["stderr"] = stderr.Length > 2000 ? stderr[..2000] : stderr;
        // A sandbox that let the write through mustn't leave the file behind in the profile.
        try { File.Delete(targets["writeProfile"]!.ToString()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return report;
    }

    /// <summary>Whether a token is an AppContainer token: a probe that stays up long enough to be asked.</summary>
    public static (bool AppContainer, string Isolation) ContainerCheck()
    {
        var (node, _, _) = NodeRuntime.Resolve();
        if (node == null) return (false, "no node");
        var dir = Path.Combine(ExtensionRegistry.InstallDirectory, "bp-probe");
        Directory.CreateDirectory(dir);
        var policy = new SandboxPolicy { ContainerName = SandboxPolicy.ContainerFor("bp-probe"), SharedReadDirs = new[] { Path.GetDirectoryName(node)! }, ReadDirs = new[] { dir } };
        using var p = ExtensionSandbox.Start(node, new[] { "-e", "process.stdin.resume()" }, dir, ExtensionHost.ChildEnvironment(false), policy, out _);
        Thread.Sleep(150);
        bool appContainer = p.TokenIsAppContainer();
        p.Input.Dispose(); // stdin closes: node exits
        p.WaitForExit(3000);
        return (appContainer, p.Isolation);
    }
}
