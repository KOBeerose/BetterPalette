// --selftest checks for Raycast extensions (PARITY item 28), called from SelfTestChecks.Run. Everything happens in the
// test run's own temp folder: the fixture (windows/fixtures/extensions/bp-fixture) is installed there, nothing is
// copied, pasted or opened for real (side effects are recorded), and no network is used.
//   - framing round trip, and the view model of render trees captured from the runtime (windows/fixtures/renders)
//   - the fixture through the real host and sandbox: list rows, filtering, the dropdown, an action, a toast shortcut,
//     a no-view command's HUD, clipboard and LocalStorage, the Detail, a Form submitted, the Grid, preferences
//   - the sandbox: an AppContainer token, and what the process can't read or write
//   - root search entries and their actions, preferences with secrets in DPAPI, and the Settings page

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette.Extensions;

internal static class ExtensionChecks
{
    public static void Run(Action<string, Func<string?>> Check, PaletteWindow palette, JsonObject notes)
    {
        Check("extensions: framing round trip", () =>
        {
            var messages = new JsonObject[]
            {
                new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "Manager/load", ["params"] = new JsonObject { ["opts"] = new JsonObject { ["mode"] = "View" } } },
                new() { ["jsonrpc"] = "2.0", ["method"] = "Manager/extensionMessage", ["params"] = new JsonObject { ["payload"] = "{\"text\":\"héllo 😀 \\u0000\"}" } },
                new() { ["jsonrpc"] = "2.0", ["id"] = 3, ["result"] = new string('x', 300_000) },
            };
            var stream = messages.SelectMany(RpcFraming.Encode).ToArray();
            if (stream.Length < 4 || stream[0] != 0 || stream[3] != Encoding.UTF8.GetByteCount(messages[0].ToJsonString())) return "length prefix isn't big-endian";
            var reader = new RpcFraming.Reader();
            var got = new List<string>();
            var random = new Random(7);
            for (int at = 0; at < stream.Length;)
            {
                int n = Math.Min(stream.Length - at, random.Next(1, 70_000));
                reader.Append(stream.AsSpan(at, n));
                at += n;
                while (reader.Next() is { } body) got.Add(Encoding.UTF8.GetString(body));
            }
            if (got.Count != 3) return $"{got.Count} messages back";
            for (int i = 0; i < 3; i++) if (got[i] != messages[i].ToJsonString()) return $"message {i} changed";
            return null;
        });

        Check("extensions: view model (list)", () =>
        {
            var screen = Captured("list") is { } node ? node.Screen : null;
            if (screen == null) return "no captured list render";
            if (screen.Kind != "list" || screen.Items.Count != 5) return $"{screen.Kind} with {screen.Items.Count} items";
            var apple = screen.Items[0];
            if (apple.Section != "Fruit  ·  3" || screen.Items[3].Section != "Vegetables") return $"sections {apple.Section} / {screen.Items[3].Section}";
            if (apple.Accessory != "#1  tag" || apple.Detail != "# Apple\n\nA **apple**." || !apple.HasDetail) return $"accessory “{apple.Accessory}”, detail “{apple.Detail}”";
            var actions = string.Join(", ", apple.Actions.Select(a => $"{a.Title}[{a.Shortcut?.Label}]{(a.Handler != null ? "" : "!")}"));
            if (actions != "Choose[], Copy Name[], Show Toast[Ctrl+T]") return actions;
            if (screen.Dropdown is not { Items.Count: 3 } dd || dd.Tooltip != "Kind" || dd.OnChange == null) return "dropdown";
            if (ExtensionIcons.For(apple.Icon, Fake(), 22, palette.Dispatcher).Glyph != ExtensionIcons.Glyph("star")) return "icon {source: {raw: star}} isn't the star glyph";
            // Shortcuts: ⌘ → Ctrl, Raycast's common names, the Windows half of a cross-platform shortcut.
            string L(string json) => ExtShortcut.Parse(JsonNode.Parse(json))?.Label ?? "-";
            var labels = $"{L("""{"modifiers":["cmd","shift"],"key":"c"}""")} {L("\"copy\"")} {L("\"remove\"")} {L("""{"macOS":{"modifiers":["cmd"],"key":"e"},"Windows":{"modifiers":["ctrl","alt"],"key":"e"}}""")} {L("""{"modifiers":["opt"],"key":"arrowDown"}""")} {L("""{"modifiers":["cmd"],"key":"return"}""")}";
            if (labels != "Ctrl+Shift+C Ctrl+Shift+C Ctrl+D Ctrl+Alt+E Alt+↓ Ctrl+↵") return labels;
            var t = ExtShortcut.Parse(JsonNode.Parse("""{"modifiers":["cmd"],"key":"t"}"""))!;
            if (!t.Matches(Key.T, ModifierKeys.Control) || t.Matches(Key.T, ModifierKeys.None)) return "Ctrl+T matching";
            return null;
        });

        Check("extensions: view model (detail)", () =>
        {
            var screen = Captured("detail")?.Screen;
            if (screen?.Kind != "detail" || screen.Markdown?.StartsWith("# Fixture Detail", StringComparison.Ordinal) != true) return "detail markdown";
            var meta = string.Join(", ", screen.Metadata.Select(m => m switch
            {
                ExtMetaEntry.Label l => $"{l.Title}={l.Text}", ExtMetaEntry.Link k => $"{k.Title}->{k.Target}", ExtMetaEntry.Separator => "—", _ => "?",
            }));
            if (meta != "Status=Ready, —, Docs->https://example.com") return meta;
            if (screen.RootActions.FirstOrDefault()?.Title != "Say Hi") return "detail actions";
            var doc = ExtensionMarkdown.Render(screen.Markdown, screen.Metadata, Fake(), palette.Dispatcher, _ => { });
            var text = ExtensionMarkdown.PlainText(doc);
            foreach (var want in new[] { "Fixture Detail", "Some bold and italic text with code and a link.", "first", "const x = 1;", "Key", "Ready", "example.com" })
            {
                if (!text.Contains(want, StringComparison.Ordinal)) return $"rendered text lacks “{want}”: {text.Replace('\n', ' ')}";
            }
            return null;
        });

        Check("extensions: view model (form)", () =>
        {
            var screen = Captured("form")?.Screen;
            if (screen?.Kind != "form") return "no form";
            var kinds = string.Join(",", screen.Fields.Select(f => $"{f.Id}:{f.Kind}"));
            if (kinds != "form-description-About:Description,name:Text,secret:Password,notes:TextArea,agree:Checkbox,size:Dropdown,when:Date") return kinds;
            var size = screen.Fields.First(f => f.Id == "size");
            if (size.Display(JsonValue.Create("m")) != "Medium" || size.Options.Count != 3) return "dropdown options";
            var agree = screen.Fields.First(f => f.Id == "agree");
            if (agree.Display(JsonValue.Create(true)) != "☑ I agree") return agree.Display(JsonValue.Create(true));
            if (screen.Fields.First(f => f.Id == "secret").Display(JsonValue.Create("hunter2")) != "••••••••") return "password shown";
            if (screen.RootActions.FirstOrDefault() is not { OnSubmit: not null, Title: "Submit Fixture" }) return "SubmitForm action";
            return null;
        });

        Check("extensions: view model (grid)", () =>
        {
            var screen = Captured("grid")?.Screen;
            if (screen?.Kind != "grid" || screen.GridColumns != 4) return $"{screen?.Kind} {screen?.GridColumns}";
            if (screen.Items.Count != 5 || screen.Items[0].Section != "Colours" || screen.Items[4].Section != "Assets") return "grid items and sections";
            var red = ExtensionIcons.For(screen.Items[0].Icon, Fake(), 22, palette.Dispatcher);
            if (red.Image == null) return "colour tile {color: {raw: #E5484D}} has no swatch";
            if (SvgLite.ParseColor("#ff000080") is not { A: 0x80, R: 0xFF } || SvgLite.ParseColor("rgb(0, 128, 255)") is not { G: 128, B: 255 }) return "CSS colours";
            if (SvgLite.NormalizePath("M1.5.5a1 1 0 001 1z") != "M 1.5 .5 a 1 1 0 0 0 1 1 z") return SvgLite.NormalizePath("M1.5.5a1 1 0 001 1z");
            var svg = SvgLite.Render("""<svg viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg"><path fill="#ffff" d="M12 .3a12 12 0 00-3.8 23.4c.6.1.8-.3.8-.6z"/><circle cx="12" cy="12" r="4" style="fill:currentColor"/></svg>""");
            return svg == null ? "SvgLite couldn't draw an svgl-style icon" : null;
        });

        // ---- The sandbox --------------------------------------------------------------------------------------------
        var (node, pinned, why) = NodeRuntime.Resolve();
        notes["extensionsNode"] = node == null ? why : node + (pinned ? " (pinned)" : " (test stand-in: the pinned Node isn't installed)");
        if (node == null)
        {
            Check("extensions: node runtime", () => "no Node to run extensions with: " + why);
            return;
        }
        Check("extensions: sandbox (AppContainer, no Documents, no BetterPalette data)", () =>
        {
            var (appContainer, isolation) = ExtensionTesting.ContainerCheck();
            if (!appContainer) return $"the process token isn't an AppContainer token ({isolation})";
            var probe = ExtensionTesting.SandboxProbe();
            notes["sandboxProbe"] = probe.DeepClone();
            if (probe["isolation"]?.ToString() != "appcontainer") return $"isolation {probe["isolation"]} ({probe["isolationNote"]})";
            if (probe["results"] is not JsonObject r) return $"no results: {probe["stderr"] ?? probe["stdout"]}";
            string? Want(string key, string expected) => r[key]?.ToString() == expected ? null : $"{key}: {r[key]} (want {expected})";
            return Want("ownPackageJson", "ok") ?? Want("documents", "EPERM") ?? Want("userProfile", "EPERM") ?? Want("betterPaletteData", "EPERM")
                ?? Want("writeOwnFolder", "EPERM") ?? Want("writeSupport", "ok") ?? Want("writeProfile", "EPERM") ?? Want("tempDir", "ok") ?? Want("childProcess", "EPERM");
        });

        Check("extensions: sandbox for extensions that run programs (low integrity, own folders only)", () =>
        {
            var probe = ExtensionTesting.SandboxProbe(runsPrograms: true);
            notes["sandboxProbeRunsPrograms"] = probe.DeepClone();
            if (probe["isolation"]?.ToString() != "low integrity") return $"isolation {probe["isolation"]} ({probe["isolationNote"]})";
            if (probe["results"] is not JsonObject r) return $"no results: {probe["stderr"] ?? probe["stdout"]}";
            string? Want(string key, string expected) => r[key]?.ToString() == expected ? null : $"{key}: {r[key]} (want {expected})";
            return Want("ownPackageJson", "ok") ?? Want("writeOwnFolder", "EPERM") ?? Want("writeSupport", "ok") ?? Want("writeProfile", "EPERM")
                ?? Want("tempDir", "ok") ?? Want("childProcess", "ok");
        });

        // ---- The fixture, end to end ----------------------------------------------------------------------------------
        var fixture = ExtensionTesting.InstallFixture();
        if (fixture == null)
        {
            Check("extensions: fixture installed", () => "windows\\fixtures\\extensions\\bp-fixture not found next to the build");
            return;
        }
        var effects = new List<(string Method, JsonObject Params)>();
        string Effects() => string.Join(" | ", effects.Select(e => $"{e.Method} {e.Params.ToJsonString()}"));

        Check("extensions: list command renders rows (sections, accessories, icons)", () =>
        {
            var session = palette.TestOpenExtension("ext:bp-fixture/list", (m, p) => effects.Add((m, p)));
            if (session == null) return "not installed";
            if (!ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render in 20 s";
            if (session.Failure is { } failure) return failure;
            notes["extensionsFirstRenderMs"] = (int)((session.Host.FirstRenderAt ?? DateTime.UtcNow) - session.Host.StartedAt).TotalMilliseconds;
            notes["extensionsIsolation"] = session.Host.Isolation;
            if (session.Host.Isolation != "appcontainer") return $"ran as {session.Host.Isolation} ({session.Host.IsolationNote})";
            var rows = palette.TestRows;
            var shown = string.Join(", ", rows.Select(r => $"{(r.Section != null ? r.Section + ": " : "")}{r.Title}/{r.Accessory}"));
            if (shown != "Fruit  ·  3: Apple/#1  tag, Banana/#2  tag, Cherry/#3  tag, Vegetables: Carrot/#1  tag, Leek/#2  tag") return shown;
            if (rows[0].Glyph != ExtensionIcons.Glyph("star")) return "row icon";
            var actions = string.Join(", ", palette.TestExtensionActions().Select(a => $"{a.Title} [{a.Shortcut}]"));
            if (actions != "Choose [↵], Copy Name [Ctrl+↵], Show Toast [Ctrl+T], Pin to Top [Ctrl+Shift+P], Configure Extension [Ctrl+Shift+,]") return actions;
            return null;
        });

        Check("extensions: filtering, dropdown, actions and shortcuts", () =>
        {
            if (palette.RunningExtension is not { } session) return "the list isn't running";
            palette.TestType("ch");
            var filtered = string.Join(",", palette.TestRows.Select(r => r.Title));
            if (filtered != "Cherry") return $"“ch” → {filtered}";
            palette.TestType("");
            // Tab: the search bar's dropdown → Fruit; the extension re-renders with fruit only.
            palette.TestKey(Key.Tab);
            if (!ExtensionTesting.Pump(() => palette.TestRows.Count == 3, 5000)) return $"dropdown → {palette.TestRows.Count} rows, footer {palette.TestFooter}";
            if (session.DropdownLabel != "Fruit") return session.DropdownLabel;
            palette.TestSelect(1); // Banana
            palette.TestKey(Key.Enter); // Choose → showHUD("Chose Banana")
            if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showHud"), 5000)) return "↵ ran nothing: " + Effects();
            if (effects.First(e => e.Method == "UI/showHud").Params["text"]?.ToString() != "Chose Banana") return Effects();
            effects.Clear();
            palette.TestKey(Key.Enter, ModifierKeys.Control); // Copy Name → Clipboard/copy
            if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "Clipboard/copy"), 5000)) return "Ctrl+↵ copied nothing: " + Effects();
            if (effects.First(e => e.Method == "Clipboard/copy").Params["content"]?["text"]?.ToString() != "Banana") return Effects();
            effects.Clear();
            palette.TestKey(Key.T, ModifierKeys.Control); // Show Toast, by its own shortcut (⌘T → Ctrl+T)
            if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showToast"), 5000)) return "Ctrl+T ran nothing: " + Effects();
            if (effects.First(e => e.Method == "UI/showToast").Params["text"]?.ToString() != "Toast Banana") return Effects();
            if (session.Host.Unimplemented.Count > 0) return "unimplemented: " + string.Join(", ", session.Host.Unimplemented.Keys);
            palette.TestLeaveExtension();
            return ExtensionTesting.Pump(() => !session.Host.IsRunning, 2000) ? null : "still running after leaving";
        });

        Check("extensions: no-view command shows a HUD (preferences, LocalStorage, clipboard)", () =>
        {
            effects.Clear();
            var found = ExtensionRegistry.Find("ext:bp-fixture/hello");
            if (found == null) return "not installed";
            string? failure = null;
            var host = new ExtensionHost(found.Value.Ext, found.Value.Command, palette.Dispatcher) { SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f };
            host.Start();
            if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showHud") || failure != null, 20000)) return "no HUD: " + Effects();
            if (failure != null) return failure;
            var hud = effects.First(e => e.Method == "UI/showHud").Params["text"]?.ToString();
            var copy = effects.FirstOrDefault(e => e.Method == "Clipboard/copy").Params?["content"]?["text"]?.ToString();
            if (hud != "Hello from the fixture (1)" || copy != "Hello #1") return $"hud “{hud}”, copy “{copy}”";
            var storage = File.ReadAllText(Path.Combine(found.Value.Ext.Dir, "storage.json"));
            if (!storage.Contains("\"count\":\"1\"", StringComparison.Ordinal)) return "storage.json: " + storage;
            return ExtensionTesting.Pump(() => !host.IsRunning, 5000) ? null : "the no-view command's process didn't stop";
        });

        Check("extensions: a command of an extension that runs programs works at low integrity", () =>
        {
            effects.Clear();
            ExtensionTesting.InstallFixture("bp-fixture", "child_process");
            try
            {
                var found = ExtensionRegistry.Find("ext:bp-fixture/hello")!.Value;
                string? failure = null;
                var host = new ExtensionHost(found.Ext, found.Command, palette.Dispatcher) { SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f };
                host.Start();
                if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showHud") || failure != null, 20000)) return "no HUD: " + Effects();
                if (failure != null) return failure;
                return host.Isolation == "low integrity" ? null : $"ran as {host.Isolation} ({host.IsolationNote})";
            }
            finally { ExtensionTesting.InstallFixture(); }
        });

        Check("extensions: detail command (markdown and metadata)", () =>
        {
            var session = palette.TestOpenExtension("ext:bp-fixture/detail", (m, p) => effects.Add((m, p)));
            if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
            if (session.Failure != null) return session.Failure;
            var text = palette.TestDetailText;
            palette.TestLeaveExtension();
            return text.Contains("Fixture Detail", StringComparison.Ordinal) && text.Contains("Ready", StringComparison.Ordinal) ? null : $"detail pane: “{text}”";
        });

        Check("extensions: form command (edit fields, submit)", () =>
        {
            effects.Clear();
            var session = palette.TestOpenExtension("ext:bp-fixture/form", (m, p) => effects.Add((m, p)));
            if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
            if (session.Failure != null) return session.Failure;
            var rows = string.Join(", ", palette.TestRows.Select(r => $"{r.Title}={r.Accessory}"));
            if (!rows.StartsWith("Every common field=, Name=Ada, Secret=, Notes=, Agree=☐ I agree, Size=Medium", StringComparison.Ordinal)) return rows;
            // Name: ↵ edits it in the search field; typing replaces the draft; ↵ saves.
            palette.TestSelect(1);
            palette.TestKey(Key.Enter);
            if (session.Editing?.Field.Id != "name") return "↵ didn't edit Name";
            palette.TestType("Grace");
            palette.TestKey(Key.Enter);
            // Agree: Space toggles; Size: ↵ opens the options, pick Large.
            ExtensionTesting.Pump(() => session.Editing == null, 1000);
            palette.TestSelect(4);
            palette.TestType(" ");
            ExtensionTesting.Pump(() => false, 50);
            palette.TestSelect(5);
            palette.TestKey(Key.Enter);
            if (session.Picker == null) return "↵ on Size opened no options";
            palette.TestSelect(2);
            palette.TestKey(Key.Enter);
            ExtensionTesting.Pump(() => session.Picker == null, 1000);
            palette.TestKey(Key.Enter, ModifierKeys.Control); // Submit Fixture
            if (!ExtensionTesting.Pump(() => effects.Any(e => e.Method == "UI/showToast"), 5000)) return "submit showed nothing: " + Effects() + " rows " + string.Join(", ", palette.TestRows.Select(r => $"{r.Title}={r.Accessory}"));
            var toast = effects.First(e => e.Method == "UI/showToast").Params["text"]?.ToString();
            palette.TestLeaveExtension();
            return toast == "name=Grace secret=empty notes= agree=true size=l when=none files=" ? null : toast;
        });

        Check("extensions: grid command (colour tiles and an asset, in sections)", () =>
        {
            var session = palette.TestOpenExtension("ext:bp-fixture/grid", (m, p) => effects.Add((m, p)));
            if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
            if (session.Failure != null) return session.Failure;
            var rows = palette.TestRows;
            var shown = string.Join(", ", rows.Select(r => $"{(r.Section != null ? r.Section + ": " : "")}{r.Title}"));
            bool swatch = palette.TestTiles is { Count: 5 } tiles && tiles[0].Color != null && tiles[0].Columns == 4 && tiles[4].Color == null;
            palette.TestLeaveExtension();
            if (shown != "Colours: Red, Green, Blue, Amber, Assets: Icon") return shown;
            return swatch ? null : "no colour swatch on the Red tile";
        });

        Check("extensions: preferences form (a password typed in a PasswordBox, Backspace edits it)", () =>
        {
            var session = palette.TestOpenExtension("ext:bp-fixture/list", (m, p) => effects.Add((m, p)));
            if (session == null || !ExtensionTesting.Pump(() => session.HasRendered || session.Failure != null, 20000)) return "no render";
            palette.TestKey(Key.OemComma, ModifierKeys.Control | ModifierKeys.Shift); // Configure Extension
            var fields = string.Join(", ", session.Prefs?.Fields.Select(f => $"{f.Title}:{f.Kind}") ?? Array.Empty<string>());
            if (fields != "Greeting:Text, API Token:Password") return "Ctrl+Shift+, → " + fields;
            palette.TestSelect(1);
            palette.TestKey(Key.Enter); // edit API Token: a PasswordBox over the field
            if (!palette.TestSecretBox(out var typed)) return "no password box";
            typed("abc");
            if (palette.TestKey(Key.Back) != false || session.Editing == null) return "Backspace left the password edit";
            palette.TestKey(Key.Enter);
            var saved = session.Prefs == null ? "-" : session.FormValue(session.Prefs.Fields[1], -1)?.ToString();
            palette.TestLeaveExtension();
            return saved == "abc" ? null : $"saved “{saved}”";
        });

        // ---- Preferences: secrets in DPAPI ----------------------------------------------------------------------------
        Check("extensions: preferences (passwords in the DPAPI SecretStore, never in preferences.json)", () =>
        {
            if (!ExtensionRegistry.SavePreferences(fixture, new Dictionary<string, JsonNode?> { ["greeting"] = "Hey", ["token"] = "s3cret-token" })) return "save failed";
            var file = File.ReadAllText(ExtensionRegistry.PreferencesFile(fixture));
            if (file.Contains("s3cret", StringComparison.Ordinal) || !file.Contains("Hey", StringComparison.Ordinal)) return "preferences.json: " + file;
            if (SecretStore.Get(ExtensionRegistry.SecretName(fixture, "token")) != "s3cret-token") return "not in the SecretStore";
            var values = ExtensionRegistry.Preferences(fixture, fixture.Commands[0]).Values;
            if (values["token"]?.ToString() != "s3cret-token" || values["greeting"]?.ToString() != "Hey") return values.ToJsonString();
            ExtensionRegistry.SavePreferences(fixture, new Dictionary<string, JsonNode?> { ["greeting"] = "Hello", ["token"] = "" });
            return SecretStore.Has(ExtensionRegistry.SecretName(fixture, "token")) ? "clearing the secret left it in the store" : null;
        });

        // ---- Root search ------------------------------------------------------------------------------------------------
        Check("extensions: root search entries, icons and actions", () =>
        {
            bool reloaded = false;
            palette.ReloadIndexes(_ => reloaded = true);
            if (!ExtensionTesting.Pump(() => reloaded, 30000)) return "index reload timed out";
            var hit = palette.TestQuery("fixture list").FirstOrDefault(h => h.Action.StartsWith("ext:", StringComparison.Ordinal));
            if (hit?.Action != "ext:bp-fixture/list" || hit.Subtitle != "BP Fixture" || hit.Kind != Kind.Command) return $"“fixture list” → {hit?.Action} {hit?.Subtitle}";
            if (!palette.TestQuery("rows").Any(h => h.Action == "ext:bp-fixture/list")) return "manifest keywords aren't searchable";
            var actions = palette.TestActions("fixture list");
            if (!actions.Contains("Open Command [↵]") || !actions.Contains("Configure Extension [Ctrl Shift ,]")) return string.Join(", ", actions);
            // Switched off in Settings: out of search after the rebuild.
            var next = Settings.Data.Clone();
            next.DisabledCommands.Add("ext:bp-fixture/detail");
            Settings.Update(next);
            reloaded = false;
            palette.ReloadIndexes(_ => reloaded = true);
            ExtensionTesting.Pump(() => reloaded, 30000);
            bool hidden = !palette.TestQuery("fixture detail").Any(h => h.Action == "ext:bp-fixture/detail");
            next = Settings.Data.Clone();
            next.DisabledCommands.Clear();
            Settings.Update(next);
            return hidden ? null : "a disabled command is still in search";
        });

        Check("settings window: raycast extensions page", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var headers = w.AllCards().Where(c => c.Page.Id == "Extensions").Select(c => c.Card.Header).ToList();
                foreach (var want in new[] { "BP Fixture", "Run extensions in an AppContainer", "Node runtime", "Extensions folder" })
                {
                    if (!headers.Contains(want)) return $"no “{want}” card (has {string.Join(", ", headers)})";
                }
                if (w.ExtensionCardCount != 1) return $"{w.ExtensionCardCount} extension cards";
                if (w.Search("appcontainer").FirstOrDefault()?.Header != "Run extensions in an AppContainer") return "search “appcontainer”";
                if (w.Search("fixture").FirstOrDefault()?.Header != "BP Fixture") return "search “fixture”";
                w.ShowPage("Extensions");
                return null;
            }
            finally { w.Close(); }
        });
        SelfTestChecks.ExtensionSettingsPages(Check, palette); // its own page in Settings (SelfTestChecks.ExtensionPages.cs)

        // The second milestone: grid tiles, AI, OAuth, menu-bar commands, Explorer's selection, uninstall (it ends by
        // uninstalling the fixture, so it runs last). The third (WindowManagement, runInTerminal, the Store, the file
        // picker) runs before it.
        SelfTestChecks.ExtensionsBrowser(Check, palette); // SelfTestChecks.Browser.cs
        SelfTestChecks.ExtensionsThirdMilestone(Check, palette);
        SelfTestChecks.ExtensionsSecondMilestone(Check, palette);

        ExtensionSandbox.DeleteProfile(SandboxPolicy.ContainerFor("bp-fixture"));
        ExtensionSandbox.DeleteProfile(SandboxPolicy.ContainerFor("bp-probe"));
    }

    private static InstalledExtension Fake() => new()
    {
        Name = "bp-fake", Title = "Fake", Dir = Path.Combine(Settings.LocalDirectory, "bp-fake"), Commands = Array.Empty<ExtensionCommand>(),
    };

    /// <summary>A render tree captured from the runtime (windows/fixtures/renders/&lt;name&gt;.json): its root view.</summary>
    private static ExtNode? Captured(string name)
    {
        if (ExtensionTesting.FixturesDirectory() is not { } dir) return null;
        var file = Path.Combine(dir, "renders", name + ".json");
        if (!File.Exists(file)) return null;
        var root = JsonNode.Parse(File.ReadAllText(file))?["views"]?[0]?["root"] as JsonObject;
        return root == null ? null : new ExtNode(root);
    }
}
