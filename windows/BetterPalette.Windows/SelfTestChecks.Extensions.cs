// --selftest checks for the second milestone of Raycast extensions on Windows (PARITY item 28), run after
// Extensions/ExtensionChecks.cs's with the same fixture (windows/fixtures/extensions/bp-fixture), in the test run's own
// temp folder. Nothing is opened, pasted or copied for real, no key is sent, and the only HTTP goes to the local mock
// (scripts/fixtures/ai_tools_mock.py on 127.0.0.1: the AI provider and the OAuth provider).
//   - Grid tiles: layout from columns / aspectRatio / inset, arrows in two dimensions, images decoded lazily off the UI
//     thread into a bounded cache that empties when the palette hides
//   - AI.ask through AiChat (streamed, no tools), environment.canAccess(AI), the capability gate, the managed policy
//   - a PKCE sign-in through the betterpalette://oauth redirect, tokens in the DPAPI SecretStore only
//   - a menu-bar command as a tray submenu: one-shot runs, clicks, the refresh timer
//   - getSelectedFinderItems and getFrontmostApplication
//   - uninstall from Settings (folder, lock entry, secrets, tokens, switches)

using System.Diagnostics;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal static void ExtensionsSecondMilestone(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var effects = new List<(string Method, JsonObject Params)>();
        string Effects() => string.Join(" | ", effects.Select(e => $"{e.Method} {e.Params.ToJsonString()}"));
        string? Hud() => effects.FirstOrDefault(e => e.Method == "UI/showHud").Params?["text"]?.ToString();

        // Runs a no-view command of the fixture headless and returns its HUD (or what went wrong).
        string RunHeadless(string command, ExtLaunchOptions? launch = null, Action<ExtensionHost>? prepare = null, Func<bool>? step = null)
        {
            effects.Clear();
            if (ExtensionRegistry.Find("ext:bp-fixture/" + command) is not { } found) return "not installed";
            string? failure = null;
            var host = new ExtensionHost(found.Ext, found.Command, palette.Dispatcher)
            {
                SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f, LaunchOptions = launch ?? new ExtLaunchOptions(),
            };
            prepare?.Invoke(host);
            host.Start();
            ExtensionTesting.Pump(() => Hud() != null || failure != null || step?.Invoke() == true, 25000);
            var hud = Hud();
            host.Stop();
            ExtensionTesting.Pump(() => !host.IsRunning, 3000);
            host.Dispose();
            return failure ?? hud ?? "no HUD: " + Effects();
        }

        // ---- Grid tiles ------------------------------------------------------------------------------------------------
        Check("extensions: view model (grid style: columns, aspect ratio, fit, inset per section)", () =>
        {
            var root = new ExtNode((JsonObject)JsonNode.Parse("""
                {"$t":"grid","columns":6,"fit":"contain","aspectRatio":1,"children":[
                  {"$t":"grid-section","title":"A","columns":3,"aspectRatio":1.5,"inset":"small","fit":"fill","children":[{"$t":"grid-item","id":"a","title":"a","content":"a.png"}]},
                  {"$t":"grid-section","title":"B","children":[{"$t":"grid-item","id":"b","title":"b","content":{"color":"#ff0000"}}]},
                  {"$t":"grid-item","id":"c","title":"c","content":{"value":"https://example.com/c.svg","tooltip":"C"}}]}
                """)!);
            var s = root.Screen;
            if (s.GridStyle != new ExtGridStyle(6, 1, false, 0)) return $"grid {s.GridStyle}";
            if (s.Items[0].Grid != new ExtGridStyle(3, 1.5, true, 0.08)) return $"section A {s.Items[0].Grid}";
            if (s.Items[1].Grid != s.GridStyle || s.Items[2].Grid != s.GridStyle) return "section B / loose item";
            if (new ExtGridStyle().OverriddenBy(new ExtNode((JsonObject)JsonNode.Parse("""{"$t":"grid","columns":40,"aspectRatio":"16/9"}""")!)) is not { Columns: 8 } wide || Math.Abs(wide.Aspect - 16.0 / 9) > 1e-9) return "clamp / ratio string";
            var fake = new InstalledExtension { Name = "bp-fake", Title = "Fake", Dir = Path.Combine(Settings.LocalDirectory, "bp-fake"), Commands = Array.Empty<ExtensionCommand>() };
            var kinds = string.Join(",", s.Items.Select(i => ExtTileContent.From(i.Icon, fake)).Select(c => $"{c.Kind}:{c.Key.Split(':')[0]}"));
            if (kinds != "Image:file,Color:,Image:url") return kinds;
            var emoji = ExtTileContent.From(JsonValue.Create("🎨"), fake);
            var glyph = ExtTileContent.From(JsonNode.Parse("""{"source":{"raw":"star"}}"""), fake);
            return emoji.Kind == ExtTileContent.Kinds.Emoji && glyph.Kind == ExtTileContent.Kinds.Glyph && glyph.Text == ExtensionIcons.Glyph("star") ? null : $"{emoji.Kind} {glyph.Kind}";
        });

        Check("extensions: grid tiles (layout, arrows in two dimensions, lazy images, bounded cache, emptied on hide)", () =>
        {
            ExtensionTesting.InstallFixture();
            var session = palette.TestOpenExtension("ext:bp-fixture/tiles", (m, p) => effects.Add((m, p)));
            if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
            if (session.Failure != null) return session.Failure;
            var rows = palette.TestRows;
            var tiles = palette.TestTiles;
            if (rows.Count != 246 || tiles == null || tiles.Count != 246) return $"{rows.Count} rows, {tiles?.Count} tiles";
            if (tiles[0] is not { Columns: 3, Fill: false } local || Math.Abs(local.Aspect - 1.5) > 1e-9 || Math.Abs(local.Inset - 0.08) > 1e-9) return $"section style {tiles[0]}";
            if (tiles[6] is not { Columns: 6, Aspect: 1 } || tiles[5].Color == null || tiles[0].Color != null) return $"grid style {tiles[6]}, colour tile {tiles[5].Color}";
            if (rows[0].Section != "Local  ·  6" || rows[1].Section != null || rows[6].Section != "Generated" || rows[0].Subtitle != "PNG") return $"sections {rows[0].Section} / {rows[6].Section}";
            if (!rows[3].GlyphIsEmoji || rows[3].Glyph != "🎨" || rows[4].Glyph != ExtensionIcons.Glyph("star") || rows.Take(3).Any(r => r.Icon != null || r.Glyph.Length > 0)) return "emoji / icon tiles";
            // Lines of 3, then of 6. From the first generated tile: ↓ stays in its column, → moves along, ↑ comes back, and
            // ↑ again crosses into the 3-column section, onto the tile nearest above; ← at the very first tile stays.
            palette.TestSelect(6);
            var path = new List<int>();
            foreach (var key in new[] { Key.Down, Key.Right, Key.Up, Key.Up, Key.Up, Key.Left, Key.Down, Key.Right })
            {
                palette.TestKey(key);
                path.Add(palette.TestSelectedIndex);
            }
            if (string.Join(",", path) != "12,13,7,3,0,0,3,4") return "arrows: " + string.Join(",", path);
            if (!palette.TestFooter.Contains("246 items", StringComparison.Ordinal)) return "footer " + palette.TestFooter;
            // Nothing is decoded until a tile is drawn; then off the UI thread, at the size asked for.
            var cache = palette.TestTileCache;
            if (cache == null || cache.Loaded != 0 || cache.Count != 0) return $"{cache?.Loaded} images before any tile was drawn";
            if (palette.TestTileImage(1, 100) != null) return "the SVG tile's image was there before it was loaded";
            if (palette.TestTileImage(3, 100) != null || palette.TestTileImage(5, 100) != null) return "an emoji or colour tile asked for an image";
            palette.TestTileImage(0, 100);
            palette.TestTileImage(2, 100);
            if (!ExtensionTesting.Pump(() => cache.Loaded == 3 && cache.Idle, 10000)) return $"{cache.Loaded} of 3 local images loaded";
            if (palette.TestTileImage(1, 100) is not BitmapSource svg || !svg.IsFrozen || svg.PixelWidth != svg.PixelHeight || svg.PixelWidth < 96) return "logo.svg wasn't rasterized to a square bitmap";
            if (palette.TestTileImage(0, 100) is not BitmapSource png || png.PixelWidth > svg.PixelWidth) return "icon.png wasn't decoded at the tile's size";
            // Bounded: every generated tile at a large size is far more than the budget; the cache stays under it.
            int asked = 0;
            for (int round = 0; round < 12 && cache.Loaded < 120; round++)
            {
                for (int i = 6 + round * 20; i < 6 + round * 20 + 20; i++) { palette.TestTileImage(i, 440); asked++; }
                ExtensionTesting.Pump(() => cache.Idle, 10000);
                ExtensionTesting.Pump(() => false, 30);
            }
            Notes["extensionTiles"] = $"{cache.Loaded} decoded of {asked + 3} asked, {cache.Count} kept, {cache.Bytes / 1048576.0:0.0} MB of {ExtensionTileCache.Budget >> 20} MB";
            if (cache.Loaded < 120) return $"only {cache.Loaded} generated tiles decoded";
            if (cache.Bytes > ExtensionTileCache.Budget || cache.Count >= cache.Loaded) return $"not bounded: {cache.Count} images, {cache.Bytes >> 20} MB";
            // Hidden: nothing of the grid stays.
            palette.TestReleaseTiles();
            if (cache.Count != 0 || cache.Bytes != 0) return "images kept after the palette hid";
            // Filtering keeps tiles; the empty view is a row again.
            palette.TestType("tile 24");
            if (palette.TestRows.Count != 4 || palette.TestTiles?.Count != 4) return $"“tile 24” → {palette.TestRows.Count} rows, {palette.TestTiles?.Count} tiles";
            palette.TestType("zzzz");
            if (palette.TestTiles != null || palette.TestRows.Count != 1) return "the empty view is still tiles";
            palette.TestLeaveExtension();
            if (palette.TestTiles != null || palette.TestTileCache != null) return "tiles left behind after leaving";
            return ExtensionTesting.Pump(() => cache.Workers == 0, 8000) ? null : "the image workers didn't end";
        });

        // ---- getSelectedFinderItems, getFrontmostApplication ---------------------------------------------------------------
        Check("extensions: getSelectedFinderItems (Explorer's selection) and getFrontmostApplication, gated on the scan", () =>
        {
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", "C:\\Temp\\a.txt\nC:\\Temp\\b c.txt");
            try
            {
                ExtensionTesting.InstallFixture("bp-fixture", "selection");
                var front = new JsonObject { ["id"] = @"C:\Windows\notepad.exe", ["name"] = "Notepad", ["path"] = @"C:\Windows\notepad.exe" };
                var hud = RunHeadless("host", prepare: h => h.FrontmostApplication = () => (JsonObject)front.DeepClone());
                if (hud != @"Selected: C:\Temp\a.txt, C:\Temp\b c.txt · Front: Notepad at C:\Windows\notepad.exe") return hud;
                Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", null);
                hud = RunHeadless("host");
                if (!hud.StartsWith("Selected: error File Explorer isn't the frontmost application · Front: error", StringComparison.Ordinal)) return "not Explorer: " + hud;
                // Without the capability the host refuses, whatever is selected.
                Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", "C:\\Temp\\a.txt");
                ExtensionTesting.InstallFixture();
                hud = RunHeadless("host");
                return hud.Contains("getSelectedFinderItems isn't allowed for BP Fixture", StringComparison.Ordinal) ? null : "ungated: " + hud;
            }
            finally { Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", null); }
        });

        // ---- AI and OAuth against the local mock -------------------------------------------------------------------------
        Check("extensions: AI.ask without a provider, without the capability, and under a managed policy", () =>
        {
            var before = Settings.Data.Clone();
            var overlay = ManagedOverlay.Current;
            try
            {
                var next = Settings.Data.Clone();
                next.AiProvider = "none";
                Settings.Update(next);
                ExtensionTesting.InstallFixture("bp-fixture", "ai");
                var hud = RunHeadless("ai");
                if (hud != "AI failed (access false): " + ExtensionAI.NotConfigured) return "no provider: " + hud;
                next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = "http://127.0.0.1:9/v1"; // refuses at once; never reached below
                Settings.Update(next);
                ExtensionTesting.InstallFixture();
                hud = RunHeadless("ai");
                if (!hud.StartsWith("AI failed (access false): AI isn't allowed for BP Fixture: its install-time scan didn't find it", StringComparison.Ordinal)) return "no capability: " + hud;
                ExtensionTesting.InstallFixture("bp-fixture", "ai");
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AIEnabled"] = false }));
                hud = RunHeadless("ai");
                if (hud != "AI failed (access false): AI is turned off by your organization.") return "policy AI off: " + hud;
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["ExtensionAllowList"] = new[] { "svgl" } }));
                hud = RunHeadless("ai");
                if (!hud.Contains("doesn't allow the “bp-fixture” extension", StringComparison.Ordinal)) return "allow-list: " + hud;
                if (ExtensionAI.Unfenced("```json\n{\"a\":1}\n```", "Return JSON") != "{\"a\":1}" || ExtensionAI.Unfenced("```md\nx\n```", "Answer in Markdown") != "```md\nx\n```") return "unfenced";
                return ExtensionAI.Split("partial\n\n⚠ HTTP 500") == ("partial", "HTTP 500") && ExtensionAI.Split("⚠ off") == ("", "off") ? null : "split";
            }
            finally
            {
                ManagedOverlay.Current = overlay;
                Settings.Update(before);
                ExtensionTesting.InstallFixture();
            }
        });

        Check("extensions: AI.ask (streamed through AiChat) and an OAuth PKCE sign-in, against the local mock", () =>
        {
            var python = Python();
            var mockScript = Fixture("ai_tools_mock.py");
            if (python == null || mockScript == null)
            {
                Notes["extensionsMock"] = $"skipped: python {python ?? "not found"}, mock {mockScript ?? "not found"}";
                return null;
            }
            using var mock = Process.Start(new ProcessStartInfo(python, $"-u \"{mockScript}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            mock.ErrorDataReceived += (_, _) => { };
            mock.BeginErrorReadLine();
            var before = Settings.Data.Clone();
            try
            {
                var portLine = mock.StandardOutput.ReadLineAsync();
                if (!portLine.Wait(TimeSpan.FromSeconds(15)) || !int.TryParse(portLine.Result, out int port)) return "the mock didn't start";
                var baseUrl = $"http://127.0.0.1:{port}";
                var next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = baseUrl + "/v1";
                next.AiModel = "mock";
                next.AiProfile = "PROFILE-MARK"; // must not reach an extension's prompt
                next.AiMemory = true;
                Settings.Update(next);

                // AI: in the AppContainer (the provider is called by the host, not by the extension).
                ExtensionTesting.InstallFixture("bp-fixture", "ai");
                var hud = RunHeadless("ai");
                if (hud != "AI: Hello fixture, tools=0 profile=False (streamed true, access true)") return "AI: " + hud;

                // OAuth: the extension exchanges the code itself, and an AppContainer can't reach 127.0.0.1, so this one
                // run uses the sandbox of extensions that run programs (low integrity), as install-time scans decide.
                ExtensionTesting.InstallFixture("bp-fixture", "oauth", "network", "child_process");
                var fixture = ExtensionRegistry.Installed.First(e => e.Name == "bp-fixture");
                ExtensionOAuth.RemoveAll("bp-fixture");
                var launch = new ExtLaunchOptions { Arguments = new JsonObject { ["base"] = baseUrl } };
                string? redirect = null, authorizeProblem = null;
                bool Redirected()
                {
                    if (redirect != null || authorizeProblem != null) return false;
                    if (effects.FirstOrDefault(e => e.Method == "OAuth/authorize").Params?["target"]?.ToString() is not { } url) return false;
                    if (!url.Contains("redirect_uri=" + Uri.EscapeDataString(ExtensionOAuth.RedirectUri), StringComparison.Ordinal) || !url.Contains("code_challenge_method=S256", StringComparison.Ordinal))
                    {
                        authorizeProblem = "authorization URL: " + url;
                        return true;
                    }
                    // The "browser": the mock approves and redirects to betterpalette://oauth?…, which comes back as a deep link.
                    using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
                    using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, url));
                    redirect = response.Headers.Location?.OriginalString ?? "";
                    if (!ExtensionOAuth.Handle(redirect)) authorizeProblem = "not an OAuth redirect: " + redirect;
                    return authorizeProblem != null;
                }
                hud = RunHeadless("oauth", launch, step: Redirected);
                if (authorizeProblem != null) return authorizeProblem;
                if (hud != "Signed in: mock-access refresh mock-refresh expired false") return $"sign-in: {hud} (redirect {redirect})";
                if (!ExtensionOAuth.HasTokens("bp-fixture") || ExtensionOAuth.Tokens(fixture, "mock")?["accessToken"]?.ToString() != "mock-access") return "the tokens aren't in the SecretStore";
                foreach (var file in Directory.EnumerateFiles(fixture.Dir, "*", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(ExtensionRegistry.SupportDirectory("bp-fixture"), "*", SearchOption.AllDirectories)))
                {
                    try
                    {
                        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        if (stream.Length < 1 << 20 && reader.ReadToEnd().Contains("mock-access", StringComparison.Ordinal)) return "a token was written to " + file;
                    }
                    catch (IOException) { } // the runtime's own log, still held by a process that is ending
                    catch (UnauthorizedAccessException) { }
                }
                hud = RunHeadless("oauth", launch);
                if (hud != "Already signed in: mock-access") return "second run: " + hud;
                // A redirect nobody waits for, Raycast's own OAuth proxy, and an extension whose scan found no OAuth.
                if (ExtensionOAuth.Prepare("https://github.oauth.raycast.com/authorize?client_id=x").Error is not { } refused || !refused.Contains("personal access token", StringComparison.Ordinal)) return "Raycast's proxy wasn't refused";
                var rewritten = ExtensionOAuth.Prepare("https://example.com/auth?client_id=x&redirect_uri=https%3A%2F%2Fraycast.com%2Fredirect%3FpackageName%3DExtension&state=abc");
                if (rewritten.State != "abc" || rewritten.Url?.Contains("redirect_uri=" + Uri.EscapeDataString(ExtensionOAuth.RedirectUri), StringComparison.Ordinal) != true) return "redirect not rewritten: " + rewritten.Url;
                ExtensionOAuth.RemoveAll("bp-fixture");
                ExtensionTesting.InstallFixture("bp-fixture", "network", "child_process");
                hud = RunHeadless("oauth", launch);
                return hud.StartsWith("OAuth failed: OAuth sign-in isn't allowed for BP Fixture", StringComparison.Ordinal) ? null : "ungated: " + hud;
            }
            finally
            {
                Settings.Update(before);
                ExtensionOAuth.RemoveAll("bp-fixture");
                ExtensionTesting.InstallFixture();
                try { mock.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            }
        });

        // ---- Menu-bar commands -------------------------------------------------------------------------------------------
        Check("extensions: menu-bar command as a tray submenu (one-shot runs, clicks, refresh timer)", () =>
        {
            effects.Clear();
            ExtensionTesting.InstallFixture();
            const string action = "ext:bp-fixture/menubar";
            var hosts = new List<ExtensionHost>();
            ExtensionMenuBar.PrepareHost = h => { h.SideEffectOverride = (m, p) => effects.Add((m, p)); hosts.Add(h); };
            try
            {
                if (ExtensionRegistry.Find(action) is not { } found || found.Command.Interval != TimeSpan.FromMinutes(10)) return "manifest interval";
                if (ExtensionMenuBar.TrayItems().Count != 0) return "tray lines with nothing activated";
                var item = ExtensionMenuBar.Activate(action, palette.Dispatcher);
                if (item == null || !ExtensionMenuBar.IsActivated(found.Ext, found.Command)) return "not activated";
                if (!item.HasTimer || item.Interval != TimeSpan.FromMinutes(10)) return $"refresh timer {item.Interval}";
                if (!ExtensionTesting.Pump(() => item.Root != null && !item.IsLoading || item.Failure != null, 20000)) return "no menu rendered";
                if (item.Failure != null) return item.Failure;
                var tray = ExtensionMenuBar.TrayItems();
                var dump = MenuBarCommand.Dump(tray);
                const string want = "Fixture Menu  ·  Fixture 3 > [Say Hi | greets, ---, (Clipboard), Copy && Go, (Disabled), ---, More > [Deep], ---, Mode menu-bar, ---, Refresh, Configure BP Fixture…, Deactivate Fixture Menu], ---";
                if (dump != want) return dump;
                // One shot: the process ends by itself once the menu has rendered.
                if (!ExtensionTesting.Pump(() => !item.IsRunning && hosts.All(h => !h.IsRunning), 8000)) return "the Node process was left running";
                // Clicking an item of a command that has ended runs it again and fires the same item.
                tray[0].Children![0].Run!();
                if (!ExtensionTesting.Pump(() => Hud() == "Menu hi", 20000)) return "click → " + Effects();
                effects.Clear();
                tray[0].Children!.First(c => c.Title == "More").Children![0].Run!();
                if (!ExtensionTesting.Pump(() => Hud() == "Deep hi", 20000)) return "submenu click → " + Effects();
                if (item.Runs < 2 || item.Runs > 3) return $"{item.Runs} runs for one activation and two clicks";
                ExtensionMenuBar.Deactivate(action);
                if (ExtensionMenuBar.Active.Count != 0 || item.HasTimer || ExtensionMenuBar.IsActivated(found.Ext, found.Command)) return "still active after Deactivate";
                if (!ExtensionTesting.Pump(() => hosts.All(h => !h.IsRunning), 5000)) return "a process outlived Deactivate";
                Notes["extensionsMenuBar"] = $"{item.Runs} one-shot runs, {hosts.Count} processes, all ended";
                // Root search: the command is there, ↵ would activate it, Ctrl+K offers Activate.
                var actions = string.Join(", ", ExtensionMenuBar.PaletteActions(action, palette.Dispatcher).Select(a => a.Title));
                return actions == "Activate Menu Bar Command" ? null : actions;
            }
            finally
            {
                ExtensionMenuBar.StopAll();
                ExtensionMenuBar.PrepareHost = null;
            }
        });

        // ---- Uninstall -------------------------------------------------------------------------------------------------------
        Check("extensions: uninstall from Settings (folder, lock entry, preferences, secrets, tokens), after a confirmation", () =>
        {
            var fixture = ExtensionTesting.InstallFixture();
            if (fixture == null) return "no fixture";
            // A second extension must be left alone.
            var other = Path.Combine(ExtensionRegistry.InstallDirectory, "bp-other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "package.json"), """{"name":"bp-other","title":"Other","commands":[{"name":"x","title":"X","mode":"no-view"}]}""");
            File.WriteAllText(Path.Combine(other, "x.js"), "module.exports = { default: async () => {} };");
            var lockJson = (JsonObject)JsonNode.Parse(File.ReadAllText(ExtensionRegistry.LockFile))!;
            ((JsonObject)lockJson["extensions"]!)["bp-other"] = new JsonObject { ["capabilities"] = new JsonArray() };
            File.WriteAllText(ExtensionRegistry.LockFile, lockJson.ToJsonString());
            ExtensionRegistry.SavePreferences(fixture, new Dictionary<string, JsonNode?> { ["greeting"] = "Hey", ["token"] = "uninstall-me" });
            ExtensionOAuth.SetTokens(fixture, new JsonObject { ["accessToken"] = "t", ["providerId"] = "mock" });
            Directory.CreateDirectory(ExtensionRegistry.SupportDirectory("bp-fixture"));
            File.WriteAllText(Path.Combine(ExtensionRegistry.SupportDirectory("bp-fixture"), "cache.txt"), "x");
            var next = Settings.Data.Clone();
            next.DisabledCommands.Add("ext:bp-fixture/detail");
            next.DisabledCommands.Add("ext:bp-other/x");
            next.ExtensionPins["ext:bp-fixture/list"] = new() { "Apple" };
            Settings.Update(next);
            if (ExtensionRegistry.Uninstall("..") == null || ExtensionRegistry.Uninstall(@"bp-fixture\assets") == null || ExtensionRegistry.Uninstall("") == null) return "a path was accepted as a name";
            if (!Directory.Exists(fixture.Dir)) return "a refused name removed something";
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                if (w.ExtensionCardCount != 2) return $"{w.ExtensionCardCount} cards before";
                string asked = "";
                w.UninstallConfirmation = (_, what) => { asked = what; return false; };
                w.ConfirmUninstall(fixture);
                if (!Directory.Exists(fixture.Dir) || !asked.Contains(fixture.Dir, StringComparison.Ordinal) || !asked.Contains("2 saved secrets", StringComparison.Ordinal)) return "cancelled: " + asked;
                w.UninstallConfirmation = (_, _) => true;
                w.ConfirmUninstall(fixture);
                if (w.ExtensionCardCount != 1) return $"{w.ExtensionCardCount} cards after";
            }
            finally { w.Close(); }
            if (Directory.Exists(fixture.Dir) || Directory.Exists(ExtensionRegistry.SupportDirectory("bp-fixture"))) return "folders left";
            if (ExtensionRegistry.LockEntry("bp-fixture") != null || ExtensionRegistry.LockEntry("bp-other") == null) return "lock entries";
            if (SecretStore.Has(ExtensionRegistry.SecretName(fixture, "token")) || ExtensionOAuth.HasTokens("bp-fixture")) return "secrets left";
            if (Settings.Data.DisabledCommands.Any(a => a.StartsWith("ext:bp-fixture/", StringComparison.Ordinal)) || !Settings.Data.DisabledCommands.Contains("ext:bp-other/x") || Settings.Data.ExtensionPins.Count != 0) return "settings entries";
            if (ExtensionRegistry.Find("ext:bp-fixture/list") != null || ExtensionRegistry.Find("ext:bp-other/x") == null) return "registry";
            if (ExtensionRegistry.Uninstall("bp-other") is { } problem) return problem;
            next = Settings.Data.Clone();
            next.DisabledCommands.Clear();
            Settings.Update(next);
            return Directory.Exists(other) ? "bp-other left" : null;
        });
    }
}
