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

internal static class ExtensionTesting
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
                if (snap >= 0) Snapshot(palette, Arg(snap, "ext-snapshots"));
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
        else
        {
            var real = Environment.GetEnvironmentVariable("BP_EXT_ROOT");
            if (string.IsNullOrEmpty(real)) real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterPalette", "extensions");
            var name = target.Split('/')[0];
            CopyDirectory(Path.Combine(real, name), Path.Combine(ExtensionRegistry.InstallDirectory, name));
            if (File.Exists(Path.Combine(real, "extensions.lock.json"))) File.Copy(Path.Combine(real, "extensions.lock.json"), ExtensionRegistry.LockFile, true);
            ExtensionRegistry.Reload();
        }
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
        palette.TestLeaveExtension();
        return report;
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
            ("preferences", s => s.ShowPreferences(ExtensionSession.After.Relaunch)),
        })
        {
            var command = name.Split('-')[0] is "preferences" ? "list" : name.Split('-')[0];
            var session = palette.TestOpenExtension($"ext:bp-fixture/{command}", (_, _) => { });
            if (session == null) continue;
            Pump(() => session.HasRendered && !session.IsLoading || session.Failure != null, 15000);
            setup?.Invoke(session);
            Pump(() => false, 400); // icons and layout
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
