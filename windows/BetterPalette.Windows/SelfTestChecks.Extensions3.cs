// --selftest checks for the third milestone of Raycast extensions on Windows (PARITY item 28), run after the first
// milestone's and before the second's (which ends by uninstalling the fixture), with the same fixture extension
// (windows/fixtures/extensions/bp-fixture). Nothing on screen moves, no terminal opens, nothing is installed: windows
// are the host's fake world, side effects are recorded, and the only HTTP goes to local mocks on 127.0.0.1.
//   - WindowManagement (getDesktops, getWindowsOnActiveDesktop, getActiveWindow, setWindowBounds), gated on the scan

using System.Text.Json.Nodes;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal static void ExtensionsThirdMilestone(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var effects = new List<(string Method, JsonObject Params)>();
        string Effects() => string.Join(" | ", effects.Select(e => $"{e.Method} {e.Params.ToJsonString()}"));
        string? Hud() => effects.FirstOrDefault(e => e.Method == "UI/showHud").Params?["text"]?.ToString();

        // Runs a no-view command of the fixture headless and returns its HUD (or what went wrong).
        string RunHeadless(string command, Action<ExtensionHost>? prepare = null)
        {
            effects.Clear();
            if (ExtensionRegistry.Find("ext:bp-fixture/" + command) is not { } found) return "not installed";
            string? failure = null;
            var host = new ExtensionHost(found.Ext, found.Command, palette.Dispatcher) { SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f };
            prepare?.Invoke(host);
            host.Start();
            ExtensionTesting.Pump(() => Hud() != null || failure != null, 25000);
            var hud = Hud();
            host.Stop();
            ExtensionTesting.Pump(() => !host.IsRunning, 3000);
            host.Dispose();
            return failure ?? hud ?? "no HUD: " + Effects();
        }

        // ---- WindowManagement ------------------------------------------------------------------------------------------
        Check("extensions: WindowManagement (desktops, windows, setWindowBounds across monitors, full screen), gated on the scan", () =>
        {
            try
            {
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture("bp-fixture", "windows");
                var hud = RunHeadless("windows");
                if (JsonNode.Parse(hud) is not JsonObject r) return hud;
                string S(string key) => r[key]?.ToString() ?? "";
                var desktops = (r["desktops"] as JsonArray)?.Select(d => d?.ToString()).ToList() ?? new();
                var windows = (r["windows"] as JsonArray)?.Select(d => d?.ToString()).ToList() ?? new();
                if (S("canAccess") != "true") return "canAccess " + S("canAccess");
                if (desktops.Count != 2 || desktops[0] != "1 1440x800 active type=0" || desktops[1] != "2 1920x1080 type=0") return "desktops " + string.Join("; ", desktops);
                if (windows.Count != 3 || windows[0] != """101 Microsoft Edge {"position":{"x":100,"y":100},"size":{"width":800,"height":600}} resizable=true desktop=1 active""") return "windows " + string.Join("; ", windows);
                if (S("activeWindow") != "101 Microsoft Edge") return "active " + S("activeWindow");
                if (S("moveToDesktop2") != "ok" || S("fullscreen") != "ok") return $"set: {S("moveToDesktop2")} / {S("fullscreen")}";
                if (!S("resizeFixed").StartsWith("error: This window can't be resized", StringComparison.Ordinal)) return "fixed size: " + S("resizeFixed");
                if (!S("missingWindow").StartsWith("error: No window with id 999", StringComparison.Ordinal)) return "missing: " + S("missingWindow");
                var layout = ExtensionWindows.Fake!.Layout;
                if (layout[0] != "101@1 100,100 800×600 fullscreen" || layout[1] != "102@2 10,20 900×500" || layout[2] != "103@1 50,35 230×400") return "layout " + string.Join("; ", layout);
                if (effects.Count(e => e.Method == "BP/setWindowBounds") != 3) return "recorded: " + Effects(); // the three on known windows (as on the Mac, before the checks)
                Notes["extensionsWindows"] = string.Join("; ", layout);
                // Without the capability: refused, and canAccess says so.
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture();
                hud = RunHeadless("windows");
                if (JsonNode.Parse(hud) is not JsonObject denied) return "ungated: " + hud;
                if (denied["canAccess"]?.ToString() != "false") return "canAccess without the capability";
                return denied["desktops"]?.ToString().StartsWith("error: WindowManagement isn't allowed for BP Fixture: its install-time scan didn't find it", StringComparison.Ordinal) == true
                    ? null : "ungated: " + denied["desktops"];
            }
            finally
            {
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture();
            }
        });

        // ---- runInTerminal -----------------------------------------------------------------------------------------------
        Check("extensions: runInTerminal (shown and asked first, outside the sandbox; arguments as PowerShell literals)", () =>
        {
            ExtensionTesting.InstallFixture(); // no capability needed: the question is the gate, as on the Mac
            var hud = RunHeadless("terminal");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            const string want = "ran ok · quote error: runInTerminal: argument 2 contains a double quote, which can't be passed to a Windows program intact · folder error: No such folder: C:\\no\\such\\bp-folder";
            if (hud != want) return hud;
            var ran = effects.Where(e => e.Method == "Application/runInTerminal").ToList();
            if (ran.Count != 1) return "recorded: " + Effects();
            var target = ran[0].Params["target"]?.ToString();
            if (target != $"echo \"it's ok\" \"$HOME; & | ‘curly’\" in {home}") return "shown as " + target;
            var script = ran[0].Params["script"]?.ToString() ?? "";
            if (!script.Contains("& 'echo' 'it''s ok' '$HOME; & | ‘‘curly’’'\n", StringComparison.Ordinal) || !script.Contains($"Set-Location -LiteralPath '{home.Replace("'", "''")}'", StringComparison.Ordinal)
                || !script.Contains("$Host.UI.RawUI.WindowTitle = 'Fixture Terminal'", StringComparison.Ordinal) || !script.Contains("ReadKey", StringComparison.Ordinal)) return "script: " + script;
            // PowerShell itself reads the arguments back as plain strings (parsed, not run).
            var (plan, _) = ExtensionTerminal.Prepare(new JsonObject { ["cmdline"] = new JsonArray("echo", "it's ok", "$HOME; & | ‘curly’ `n $(calc)") });
            const string parse = "$e=$null; $a=[System.Management.Automation.Language.Parser]::ParseInput([Console]::In.ReadToEnd(),[ref]$null,[ref]$e); "
                                 + "$c=$a.FindAll({$args[0] -is [System.Management.Automation.Language.CommandAst]},$true)|Select-Object -Last 1; "
                                 + "[Console]::Out.Write((@($e.Count) + @($c.CommandElements|ForEach-Object{ $_.GetType().Name + '=' + $_.Value })) -join '|')";
            var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new System.Text.UTF8Encoding(false), StandardInputEncoding = new System.Text.UTF8Encoding(false),
            };
            foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$u=New-Object Text.UTF8Encoding $false; [Console]::InputEncoding=$u; [Console]::OutputEncoding=$u; " + parse }) info.ArgumentList.Add(a);
            using var ps = System.Diagnostics.Process.Start(info)!;
            ps.StandardInput.Write(plan!.Script);
            ps.StandardInput.Close();
            var parsed = ps.StandardOutput.ReadToEnd();
            ps.WaitForExit(20000);
            if (parsed != "0|StringConstantExpressionAst=echo|StringConstantExpressionAst=it's ok|StringConstantExpressionAst=$HOME; & | ‘curly’ `n $(calc)") return "parsed: " + parsed;
            // Windows Terminal when it's there (a new window), else a console; the command is the encoded script.
            var (file, args, terminal) = ExtensionTerminal.Command(plan, @"C:\wt.exe");
            if (file != @"C:\wt.exe" || string.Join(" ", args.Take(3)) != "-w new new-tab" || args[^2] != "-EncodedCommand"
                || System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(args[^1])) != plan.Script) return $"wt: {file} {string.Join(" ", args.Take(4))}";
            var console = ExtensionTerminal.Command(plan, null);
            if (!console.File.EndsWith(@"WindowsPowerShell\v1.0\powershell.exe", StringComparison.OrdinalIgnoreCase) || console.Terminal != "console") return "console: " + console.File;
            Notes["extensionsTerminal"] = $"would open {ran[0].Params["terminal"]} ({ran[0].Params["file"]})";
            return ExtensionTerminal.Prepare(new JsonObject { ["cmdline"] = new JsonArray() }).Error == "Nothing to run" ? null : "empty cmdline";
        });

        // ---- Form.FilePicker ----------------------------------------------------------------------------------------------
        Check("extensions: Form.FilePicker (Windows' file dialog with the field's options, typed paths as a fallback)", () =>
        {
            if (FileOpenDialog.For(multiple: true, folders: false, files: true, hidden: false) != (FileOpenDialog.Options.ForceFileSystem | FileOpenDialog.Options.PathMustExist | FileOpenDialog.Options.FileMustExist | FileOpenDialog.Options.AllowMultiSelect)
                || !FileOpenDialog.For(false, true, false, true).HasFlag(FileOpenDialog.Options.PickFolders | FileOpenDialog.Options.ForceShowHidden)
                || FileOpenDialog.For(false, true, true, false).HasFlag(FileOpenDialog.Options.PickFolders)) return "dialog options";
            ExtensionTesting.InstallFixture();
            effects.Clear();
            ExtFormField? asked = null;
            ExtensionSession.FilePickerOverride = f => { asked = f; return new List<string> { @"C:\Temp\one", @"C:\Temp\two" }; };
            try
            {
                var session = palette.TestOpenExtension("ext:bp-fixture/form", (m, p) => effects.Add((m, p)));
                if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
                if (session.Failure != null) return session.Failure;
                var row = palette.TestRows.Select((r, i) => (r, i)).FirstOrDefault(x => x.r.Title == "Folder");
                if (row.r == null) return "no Folder row: " + string.Join(", ", palette.TestRows.Select(r => r.Title));
                palette.TestSelect(row.i);
                var actions = palette.TestExtensionActions().Select(a => a.Title).ToList();
                if (actions.Count < 3 || actions[0] != "Choose Folder…" || actions[1] != "Submit Fixture" || !actions.Contains("Type Folder Paths…")) return "actions " + string.Join(", ", actions);
                palette.TestKey(System.Windows.Input.Key.Enter);
                if (asked is not { ChooseDirectories: true, ChooseFiles: false, AllowMultiple: false }) return $"asked {asked?.ChooseDirectories} {asked?.ChooseFiles} {asked?.AllowMultiple}";
                if (palette.TestRows[row.i].Accessory != @"C:\Temp\one") return "after the dialog: " + palette.TestRows[row.i].Accessory;
                palette.TestKey(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control);
                if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showToast"), 5000)) return "submit showed nothing";
                var toast = effects.First(e => e.Method == "UI/showToast").Params["text"]?.ToString() ?? "";
                if (!toast.EndsWith(@" files=C:\Temp\one", StringComparison.Ordinal)) return "submitted " + toast;
                // Without a dialog (none here): typing edits the paths, "a | b" → two of them, ~ expanded.
                ExtensionSession.FilePickerOverride = null;
                session.PickFiles = null;
                effects.Clear();
                palette.TestSelect(row.i);
                palette.TestType(@"C:\x | ~\y");
                if (session.Editing?.Field.Id != "files") return "typing didn't edit the paths";
                palette.TestKey(System.Windows.Input.Key.Enter);
                var value = session.FormValue(session.Editing?.Field ?? session.Current!.Fields.First(f => f.Id == "files"), session.ActiveForm!.Value.Key) as JsonArray;
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return value?.Count == 2 && value[0]?.ToString() == @"C:\x" && value[1]?.ToString() == Path.Combine(home, "y") ? null : "typed: " + value?.ToJsonString();
            }
            finally
            {
                ExtensionSession.FilePickerOverride = null;
                palette.TestLeaveExtension();
            }
        });

        // ---- The Store, against the Mac's mock (scripts/fixtures/store_mock.py) -------------------------------------------
        Check("extensions: Store (listing, search, hash-checked download, scan before install, palette mode, Store window, update check)", () =>
        {
            if (ExtensionStore.Current != null) return "the Store reaches the network in a test run";
            var python = Python();
            var mockScript = Fixture("store_mock.py");
            if (python == null || mockScript == null || ExtensionStore.Python() == null)
            {
                Notes["extensionsStore"] = $"skipped: python {python ?? "not found"}, mock {mockScript ?? "not found"}";
                return null;
            }
            using var mock = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(python, $"-u \"{mockScript}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            mock.ErrorDataReceived += (_, _) => { };
            mock.BeginErrorReadLine();
            var downloads = new List<StoreDownload>();
            StoreWindow? window = null;
            string step = "mock";
            try
            {
                var portLine = mock.StandardOutput.ReadLineAsync();
                if (!portLine.Wait(TimeSpan.FromSeconds(15)) || !int.TryParse(portLine.Result, out int port)) return "the mock didn't start";
                var baseUrl = $"http://127.0.0.1:{port}";
                Environment.SetEnvironmentVariable("BP_STORE_MOCK", baseUrl);
                // Listing and search.
                step = "listing";
                var front = ExtensionStore.List("");
                if (string.Join(",", front.Select(e => e.Name)) != "bp-store-fixture,bp-store-tampered") return "listed " + string.Join(",", front.Select(e => e.Name));
                var fixture = front[0];
                if (fixture.Commands.Count != 2 || !fixture.MacOnly || fixture.Downloads != 1234 || fixture.StoreUrl != "https://www.raycast.com/bp-test/bp-store-fixture") return "listing " + fixture;
                if (string.Join(",", ExtensionStore.List("hello").Select(e => e.Name)) != "bp-store-fixture") return "search";
                step = "download";
                // Tampered source is refused before anything is written outside the temp folder.
                try { downloads.Add(ExtensionStore.Download(front[1], _ => { })); return "tampered source accepted"; }
                catch (StoreException e) when (e.Message.Contains("doesn't match the hash", StringComparison.Ordinal)) { }
                // The fixture: every file hash-checked, no symlink, no store screenshots; scanned.
                var progress = new List<string>();
                var d = ExtensionStore.Download(fixture, progress.Add);
                downloads.Add(d);
                var written = Directory.EnumerateFiles(d.Source, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(d.Source, f).Replace('\\', '/')).Order().ToList();
                if (string.Join(",", written) != "assets/icon.png,package-lock.json,package.json,src/index.tsx,src/ping.ts" || d.Files != 5) return "written " + string.Join(",", written);
                if (!d.Scan.Capabilities.Any(c => c.Key == "network") || progress.LastOrDefault() != "Scanning what it can do…") return $"scan {string.Join(",", d.Scan.Capabilities.Select(c => c.Key))} / {string.Join(" > ", progress)}";
                // What the install would run (never run here): install-extension.ps1 with the store's commit, tree and page;
                // its dry run (-Plan, no network) accepts them.
                var root = ExtensionStore.InstallerRoot();
                if (root == null) return "no installer next to the exe";
                var (exe, args) = ExtensionStore.InstallCommand(d, root);
                var line = string.Join(" ", args);
                if (!line.Contains($"bp-store-fixture -From {Path.Combine(d.Work, "src")} -Commit {fixture.Commit} -Tree {d.Tree} -Store https://www.raycast.com/bp-test/bp-store-fixture", StringComparison.Ordinal)) return "install command " + line;
                var plan = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in args) plan.ArgumentList.Add(a);
                plan.ArgumentList.Add("-Plan");
                plan.Environment["BP_HOME"] = ExtensionRegistry.Root;
                using (var p = System.Diagnostics.Process.Start(plan)!)
                {
                    var err = p.StandardError.ReadToEndAsync();
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(60000);
                    if (p.ExitCode != 0 || !output.Contains($"commit {fixture.Commit} (given), tree {d.Tree}", StringComparison.Ordinal) || !output.Contains("would install", StringComparison.Ordinal))
                        return $"-Plan exit {p.ExitCode}: {output[Math.Max(0, output.Length - 400)..]} {err.Result}";
                }

                step = "palette";
                // The palette's Extension Store: the front page, a search, ↵ opens the install flow.
                palette.TestForgetStore();
                palette.TestEnterStore();
                if (!ExtensionTesting.Pump(() => palette.TestStoreIdle && palette.TestRows.Count == 2, 10000)) return "palette: " + string.Join(", ", palette.TestRows.Select(r => r.Title));
                if (palette.TestRows[0] is not { Title: "BP Store Fixture", Section: "Popular", Accessory: "1.2k installs" }) return $"row {palette.TestRows[0].Title} | {palette.TestRows[0].Section} | {palette.TestRows[0].Accessory}";
                palette.TestType("hello");
                if (!ExtensionTesting.Pump(() => palette.TestStoreIdle && palette.TestRows.Count == 1 && palette.TestRows[0].Section == "Results", 10000)) return "palette search: " + string.Join(", ", palette.TestRows.Select(r => r.Title));
                var actions = palette.TestExtensionActions();
                if (actions.FirstOrDefault()?.Title != "Install…" || !actions.Any(a => a.Title == "Open Store Page") || !actions.Any(a => a.Shortcut == "Ctrl+R")) return "actions " + string.Join(", ", actions.Select(a => a.Title));
                (string Name, bool Install)? opened = null;
                palette.StoreOpenOverride = (n, i) => opened = (n, i);
                actions[0].Run();
                palette.StoreOpenOverride = null;
                if (opened != ("bp-store-fixture", true)) return $"↵ opened {opened}";

                step = "window";
                // The Store window: ↵'s flow downloads and scans, then asks; nothing is built until you agree.
                var built = new List<StoreDownload>();
                StoreWindow.InstallOverride = dl => { built.Add(dl); return null; };
                window = StoreWindow.Open("bp-store-fixture", select: "bp-store-fixture", install: true, show: false);
                if (!ExtensionTesting.Pump(() => window.PhaseOf("bp-store-fixture")?.Kind is StoreWindow.PhaseKind.Confirm or StoreWindow.PhaseKind.Failed, 20000)) return "window: " + window.PhaseOf("bp-store-fixture");
                var text = window.DetailText();
                if (window.PhaseOf("bp-store-fixture")?.Kind != StoreWindow.PhaseKind.Confirm || built.Count != 0) return "window phase " + window.PhaseOf("bp-store-fixture") + " " + text;
                foreach (var want in new[] { "{Install BP Store Fixture?}", "5 files", "each matching GitHub's hash", "Talks to the network", "[Install]", "[Cancel]", "Its listing names macOS only" })
                    if (!text.Contains(want, StringComparison.Ordinal)) return $"window lacks “{want}”: {text}";
                var work = window.DownloadOf("bp-store-fixture")!.Work;
                window.Confirm("bp-store-fixture");
                if (!ExtensionTesting.Pump(() => window.PhaseOf("bp-store-fixture")?.Kind == StoreWindow.PhaseKind.Installed, 10000) || built.Count != 1) return "confirm: " + window.PhaseOf("bp-store-fixture");
                if (Directory.Exists(work)) return "the downloaded source was left in " + work;

                step = "updates";
                // Update check: as installed at the listed commit and tree, up to date; once the mock publishes v2, an update.
                var dest = Path.Combine(ExtensionRegistry.InstallDirectory, "bp-store-fixture");
                Directory.CreateDirectory(dest);
                File.Copy(Path.Combine(d.Source, "package.json"), Path.Combine(dest, "package.json"), true);
                foreach (var c in fixture.Commands) File.WriteAllText(Path.Combine(dest, c.Name + ".js"), "module.exports = { default: async () => {} };"); // stand-ins for the bundles
                var lockJson = File.Exists(ExtensionRegistry.LockFile) ? (JsonObject)JsonNode.Parse(File.ReadAllText(ExtensionRegistry.LockFile))! : new JsonObject();
                if (lockJson["extensions"] is not JsonObject all) lockJson["extensions"] = all = new JsonObject();
                all["bp-store-fixture"] = new JsonObject { ["source"] = new JsonObject { ["commit"] = fixture.Commit, ["tree"] = d.Tree }, ["installed_at"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss+00:00"), ["capabilities"] = new JsonArray("network") };
                File.WriteAllText(ExtensionRegistry.LockFile, lockJson.ToJsonString());
                ExtensionRegistry.Reload();
                var installed = ExtensionRegistry.Installed.First(e => e.Name == "bp-store-fixture");
                if (ExtensionStore.CheckUpdate(installed, ExtensionRegistry.LockEntry("bp-store-fixture")).State != ExtensionStore.UpdateState.UpToDate || ExtensionStore.InstalledTag(fixture) != "Installed") return "not up to date as installed";
                ExtensionStore.Get(new Uri(baseUrl + "/control/v2"));
                var (state, listing) = ExtensionStore.CheckUpdate(installed, ExtensionRegistry.LockEntry("bp-store-fixture"));
                if (state != ExtensionStore.UpdateState.Available || listing?.Commit != new string('c', 40)) return $"after v2: {state} {listing?.Commit}";
                // The palette's Ctrl+R lists it under Updates.
                palette.TestType("");
                palette.CheckStoreUpdates();
                if (!ExtensionTesting.Pump(() => palette.TestStoreIdle && palette.TestRows.FirstOrDefault()?.Section == "Updates", 15000)) return "palette updates: " + palette.TestFooter + " " + string.Join(", ", palette.TestRows.Select(r => r.Section + ":" + r.Title));
                if (!palette.TestFooter.StartsWith("1 update available", StringComparison.Ordinal)) return "footer " + palette.TestFooter;
                Notes["extensionsStore"] = $"{d.Files} files, tree {d.Tree[..7]}, caps {string.Join(",", d.Scan.Capabilities.Select(c => c.Key))}; would run: install-extension.ps1 {string.Join(" ", args.SkipWhile(a => !a.EndsWith(".ps1", StringComparison.Ordinal)).Skip(1))}";
                return null;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return $"{step}: {e.GetType().Name}: {e.Message}";
            }
            finally
            {
                window?.Close();
                StoreWindow.InstallOverride = null;
                palette.TestLeaveExtension();
                palette.TestForgetStore();
                foreach (var dl in downloads) ExtensionStore.Discard(dl.Work);
                ExtensionRegistry.Uninstall("bp-store-fixture");
                ExtensionRegistry.Reload();
                Environment.SetEnvironmentVariable("BP_STORE_MOCK", null);
                try { mock.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            }
        });
    }
}
