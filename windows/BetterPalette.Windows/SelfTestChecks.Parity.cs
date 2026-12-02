// Self-test checks for PARITY.md items 23, 25, 26, 27 and 29: script commands, managed settings, the welcome tour,
// import and favicons. Same rules as SelfTestChecks.cs: no network, nothing written outside the test run's own folder,
// the registry never written (policies come from fake sources), no window shown.

using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterPalette;

internal static class ParityChecks
{
    public static void Run(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Scripts(Check, palette);
        Managed(Check, palette);
        Import(Check);
        Favicon(Check);
        Onboarding(Check, palette);
    }

    private static string TestFolder(string name)
    {
        var dir = Path.Combine(Settings.Directory, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---- 23 Script commands -------------------------------------------------------------------------------------

    private static void Scripts(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var dir = TestFolder("bp-scripts");
        File.WriteAllText(Path.Combine(dir, "a-inline.ps1"), """
            # @raycast.schemaVersion 1
            # @raycast.title Disk Free
            # @raycast.mode inline
            # @raycast.refreshTime 5m
            # @raycast.packageName Dev
            # @raycast.icon 🚀
            # @raycast.argument1 { "type": "text", "placeholder": "drive", "optional": true }
            "C: 42 GB free"
            """);
        File.WriteAllText(Path.Combine(dir, "b-full.py"), """
            #!/usr/bin/env python3
            # @raycast.schemaVersion 1
            # @raycast.title Deploy
            # @raycast.mode fullOutput
            # @raycast.needsConfirmation true
            # @raycast.icon icon.png
            # @raycast.argument1 { "type": "dropdown", "placeholder": "env", "data": [{"title": "Staging", "value": "stg"}, {"title": "Production", "value": "prod"}] }
            # @raycast.argument2 { "type": "password", "placeholder": "token" }
            # @raycast.argument3 { "type": "text", "placeholder": "note", "optional": true, "percentEncoded": true }
            print("deployed")
            """);
        File.WriteAllBytes(Path.Combine(dir, "icon.png"), Png(16));
        File.WriteAllText(Path.Combine(dir, "c-echo.cmd"), "@echo off\r\nREM @raycast.schemaVersion 1\r\n:: @raycast.title Batch Echo\r\nREM @raycast.mode compact\r\nREM @raycast.refreshTime 1s\r\necho Hello, %1\r\necho env %BP_ARGUMENT1%\r\n");
        File.WriteAllText(Path.Combine(dir, "d-notes.txt"), "# @raycast.title Not A Script\n");
        File.WriteAllText(Path.Combine(dir, "e-untitled.ps1"), "# @raycast.mode silent\n'no title'\n");
        File.WriteAllText(Path.Combine(dir, "f-literal.ps1"), "# @raycast.title Literal\n# @raycast.mode silent\nparam([string]$a)\n\"got: $a\"\n");
        var scanned = ScriptCommands.Scan(dir);

        Check("scripts: metadata (titles, modes, refresh, icons, packages)", () =>
        {
            var titles = string.Join(",", scanned.Select(s => s.Title));
            if (titles != "Disk Free,Deploy,Batch Echo,Literal") return "titles " + titles;
            var a = scanned[0];
            if (a.Mode != "inline" || a.RefreshSeconds != 300 || a.Icon != "🚀" || a.Package != "Dev" || a.Arguments.Count != 1 || !a.Arguments[0].Optional) return $"inline script: {a}";
            var c = scanned[2];
            if (c.Mode != "compact" || c.RefreshSeconds != 10 || c.Package != "Script" || c.Icon != null) return $"batch script: {c.Mode} {c.RefreshSeconds} {c.Package}";
            if (scanned[3].Mode != "silent") return "default mode " + scanned[3].Mode;
            if (a.Action != "script:" + Path.Combine(dir, "a-inline.ps1")) return a.Action;
            return null;
        });

        Check("scripts: arguments (text, dropdown, password, percentEncoded), needsConfirmation, icon file", () =>
        {
            var b = scanned[1];
            if (!b.NeedsConfirmation || b.Mode != "fullOutput") return "confirmation/mode";
            if (b.IconFile != Path.Combine(dir, "icon.png") || b.Icon != null) return "icon file " + b.IconFile;
            var args = string.Join(" | ", b.Arguments.Select(x => $"{x.Type}:{x.Placeholder}:{(x.Optional ? "opt" : "req")}:{(x.PercentEncoded ? "enc" : "")}:{string.Join("/", x.Choices.Select(c => c.Title + "=" + c.Value))}"));
            const string want = "dropdown:env:req::Staging=stg/Production=prod | password:token:req:: | text:note:opt:enc:";
            if (args != want) return $"arguments “{args}”, want “{want}”";
            return b.Arguments[0].IsDropdown && b.Arguments[1].IsPassword ? null : "IsDropdown / IsPassword";
        });

        Check("scripts: batch arguments that cmd.exe could run are refused", () =>
        {
            foreach (var bad in new[] { "a\"b", "50%", "x\ny" }) if (ScriptCommands.BatchProblem(new[] { bad }) == null) return $"“{bad}” accepted";
            if (ScriptCommands.BatchProblem(new[] { "a & b | c > d ^ !e" }) != null) return "quoted metacharacters refused";
            var (start, problem) = ScriptCommands.StartInfo(scanned[2], new[] { "a & b" });
            if (start == null) return problem;
            if (!start.FileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase) || !start.Arguments.StartsWith("/d /v:off /s /c \"\"", StringComparison.Ordinal) || !start.Arguments.EndsWith("\"a & b\"\"", StringComparison.Ordinal)) return "command line " + start.Arguments;
            var (ps, _) = ScriptCommands.StartInfo(scanned[3], new[] { "$(1+1); x" });
            if (ps == null || ps.ArgumentList.LastOrDefault() != "$(1+1); x" || !ps.ArgumentList.Contains("-File")) return "powershell: " + string.Join(" ", ps?.ArgumentList ?? (IList<string>)Array.Empty<string>());
            return start.CreateNoWindow && !start.UseShellExecute && start.WorkingDirectory == dir ? null : "start info";
        });

        Check("scripts: run (echo through cmd and PowerShell, output and exit status)", () =>
        {
            string Run(ScriptCommand c, params string[] args)
            {
                using var done = new ManualResetEventSlim();
                string result = "timed out";
                ScriptCommands.Run(c, args, (ok, output) => { result = $"{ok}|{output.ReplaceLineEndings("/")}"; done.Set(); });
                done.Wait(TimeSpan.FromSeconds(60));
                return result;
            }
            var echo = Run(scanned[2], "world");
            if (echo != "True|Hello, \"world\"/env world") return "cmd: " + echo;
            var literal = Run(scanned[3], "$(1+1); echo pwned");
            if (literal != "True|got: $(1+1); echo pwned") return "powershell: " + literal;
            var failing = scanned[3] with { Path = Path.Combine(dir, "missing.ps1") };
            var missing = Run(failing);
            if (!missing.StartsWith("False|", StringComparison.Ordinal)) return "a missing script: " + missing;
            return ScriptCommands.LastLine("one\ntwo\n\n") == "two" ? null : "last line";
        });

        Check("scripts: a script that leaves a program running reports at once", () =>
        {
            // The program it starts inherits the output pipes and holds them open: the result must not wait for it
            // (found by --verify-live: the HUD came only when the program quit).
            var sub = Path.Combine(dir, "background");
            Directory.CreateDirectory(sub);
            var file = Path.Combine(sub, "launch.cmd");
            const string text = "@echo off\r\nREM @raycast.title Launch\r\nREM @raycast.mode compact\r\necho launched\r\nstart \"\" /b powershell -NoProfile -Command \"Start-Sleep 8\"\r\n";
            File.WriteAllText(file, text);
            if (ScriptCommands.Parse(file, text) is not { } command) return "not parsed";
            using var done = new ManualResetEventSlim();
            string result = "";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ScriptCommands.Run(command, Array.Empty<string>(), (ok, output) => { result = $"{ok}|{output}"; done.Set(); });
            if (!done.Wait(TimeSpan.FromSeconds(6))) return "no result while the program it started was still running";
            return result == "True|launched" ? null : result;
        });

        Check("scripts: palette (row, actions, arguments asked in order, confirmation, full output)", () =>
        {
            var before = ScriptCommands.Current;
            ScriptCommands.Current = scanned;
            try
            {
                var r = palette.TestScripts(scanned[1]);
                var want = new Dictionary<string, string>
                {
                    ["row"] = "Deploy [Script] Script emoji:False",
                    ["actions"] = "Run Script [↵], Edit Script [Ctrl+E], Show in Explorer [Ctrl+Shift+O], Copy Path [Ctrl+Shift+C]",
                    ["flow"] = "prompt Deploy · Env: Staging,Production | prompt Deploy · Token | field “••••••” | prompt Deploy · Note (optional) | prompt Run “Deploy”?: Run,Cancel",
                    ["ran"] = "Deploy(prod|s3cret)",
                    ["after"] = "script-output Running… Copy Output",
                };
                foreach (var (k, v) in want) if (r.GetValueOrDefault(k) != v) return $"{k}: “{r.GetValueOrDefault(k)}”, want “{v}”";
                var inline = palette.TestScripts(scanned[0]);
                return inline["row"].StartsWith("Disk Free [", StringComparison.Ordinal) && inline["row"].EndsWith("Script emoji:True", StringComparison.Ordinal) ? null : "inline row " + inline["row"];
            }
            finally { ScriptCommands.Current = before; }
        });

        Check("scripts: example and folder setting", () =>
        {
            if (!ScriptCommands.ExampleScript.Contains("@raycast.title Say Hello", StringComparison.Ordinal)) return "example";
            var parsed = ScriptCommands.Parse(@"C:\x\hello.ps1", ScriptCommands.ExampleScript);
            if (parsed is not { Title: "Say Hello", Mode: "compact", Icon: "👋" } || parsed.Arguments.Count != 1) return "example metadata";
            if (new SettingsData().ScriptsDirectory != "") return "default folder setting";
            return ScriptCommands.Directory == Path.Combine(Settings.Directory, "scripts") ? null : "folder " + ScriptCommands.Directory;
        });
    }

    // ---- 25 Managed settings ------------------------------------------------------------------------------------

    /// <summary>A computer policy and a user policy, as the registry reader returns values (lists as string[]).</summary>
    private static List<ManagedPolicy.ValueSource> FakeRegistry()
    {
        var machine = new Dictionary<string, object>
        {
            ["AIEnabled"] = 1, ["AIAllowedProviders"] = new[] { "ollama", "OpenAI", "bogus" }, ["AIProvider"] = "openai",
            ["AIBaseURL"] = "https://ai-gateway.example.com/v1", ["ClipboardMaxDays"] = 14, ["ClipboardIgnoredApps"] = new[] { "VpnClient", "com.example.vpn" },
            ["ExtensionAllowList"] = "svgl, github", ["MCPEnabled"] = 1, ["AllowedMCPServers"] = new[] { "npx -y @example-corp/*" },
        };
        var user = new Dictionary<string, object> { ["AIProvider"] = "anthropic", ["AIModel"] = "corp-model", ["ClipboardHistoryEnabled"] = 0, ["Foo"] = 1 };
        return new() { name => machine.GetValueOrDefault(name), name => user.GetValueOrDefault(name) };
    }

    private static void Managed(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var policy = ManagedPolicy.Load(_ => null, isTestRun: false, FakeRegistry());

        Check("managed: policy from a fake registry (computer wins, lists, types)", () =>
        {
            if (policy.Source != "registry" || !policy.IsActive) return "source " + policy.Source;
            if (policy.AiEnabled != true || policy.AiProvider != "openai" || policy.AiModel != "corp-model" || policy.ClipboardHistoryEnabled != false) return "values";
            if (string.Join(",", policy.AiAllowedProviders ?? Array.Empty<string>()) != "ollama,openai") return "allowed " + string.Join(",", policy.AiAllowedProviders ?? Array.Empty<string>());
            if (string.Join(",", policy.ExtensionAllowList ?? Array.Empty<string>()) != "svgl,github") return "comma list";
            if (policy.ClipboardMaxDays != 14) return "max days";
            const string summary = "AI on · AI providers: ollama, openai · AI provider: openai · AI base URL · AI model · clipboard off · clipboard ≤ 14 days · 2 ignored apps · 2 allowed extensions · MCP on · 1 allowed MCP server";
            if (policy.Summary != summary) return "summary " + policy.Summary;
            if (ManagedPolicy.Keys.Length != 13) return "keys";
            return ManagedPolicy.None.IsActive ? "None is active" : null;
        });

        Check("managed: overlay (locked values win, settings.json keeps the user's)", () =>
        {
            var overlay = new ManagedOverlay(policy);
            var mine = new SettingsData { AiProvider = "anthropic", AiModel = "my-model", ClipboardRetentionDays = 30, ClipboardHistory = true };
            var effective = overlay.Begin(mine.Clone());
            if (effective.AiProvider != "openai" || effective.AiModel != "corp-model" || effective.AiBaseUrl != "https://ai-gateway.example.com/v1" || effective.ClipboardRetentionDays != 14 || effective.ClipboardHistory) return "effective";
            var file = overlay.ForFile(effective);
            if (file.AiProvider != "anthropic" || file.AiModel != "my-model" || file.AiBaseUrl != "" || file.ClipboardRetentionDays != 30 || !file.ClipboardHistory) return "file " + file.AiProvider + " " + file.ClipboardRetentionDays;
            // The user lowers retention (allowed) and tries another provider (locked).
            var next = effective.Clone();
            next.ClipboardRetentionDays = 7;
            next.AiProvider = "ollama";
            next = overlay.Enforce(next);
            if (next.AiProvider != "openai" || next.ClipboardRetentionDays != 7) return $"enforce {next.AiProvider} {next.ClipboardRetentionDays}";
            file = overlay.ForFile(next);
            if (file.ClipboardRetentionDays != 7 || file.AiProvider != "anthropic") return $"after a change {file.ClipboardRetentionDays} {file.AiProvider}";
            var off = new ManagedPolicy(new Dictionary<string, object> { ["AIEnabled"] = false });
            var s = new SettingsData { AiProvider = "ollama" };
            off.Apply(s);
            return s.AiProvider == "none" && off.LocksAiProvider ? null : "AIEnabled=false";
        });

        Check("managed: checks where features run (AI, clipboard, extensions, MCP)", () =>
        {
            if (policy.AiBlockReason("openai") != null || policy.AiBlockReason("anthropic") is not { } why || !why.Contains("Allowed: Ollama (local), OpenAI-compatible", StringComparison.Ordinal)) return "AI block";
            if (policy.AiEndpoint("http://mine", "mine") != ("https://ai-gateway.example.com/v1", "corp-model")) return "endpoint";
            if (!policy.IgnoresClipboard("vpnclient") || !policy.IgnoresClipboard("VpnClient") || policy.IgnoresClipboard("notepad") || policy.IgnoresClipboard("com.example.vpn")) return "clipboard ignore";
            if (policy.ClipboardRetention(30) != 14 || policy.ClipboardRetention(7) != 7) return "retention";
            if (policy.ExtensionBlockReason("SVGL") != null || policy.ExtensionBlockReason("spotify") == null) return "extensions";
            if (policy.McpBlockReason("corp", "npx -y @example-corp/tools") != null || policy.McpBlockReason("gh", "npx -y @modelcontextprotocol/server-github") == null) return "mcp";
            var off = new ManagedPolicy(new Dictionary<string, object> { ["AIEnabled"] = 0, ["ExtensionsEnabled"] = "false", ["MCPEnabled"] = false });
            if (off.AiBlockReason("ollama") == null || off.ExtensionBlockReason("svgl") == null || off.McpBlockReason("x", "y") == null) return "all off";
            return ManagedPolicy.None.AiBlockReason("anthropic") == null ? null : "no policy blocks";
        });

        Check("managed: BP_MANAGED_JSON in test runs only", () =>
        {
            var path = Path.Combine(TestFolder("bp-managed"), "policy.json");
            File.WriteAllText(path, """{"AIEnabled": false, "ClipboardMaxDays": 3, "ClipboardIgnoredApps": ["Slack"], "PayloadUUID": "x"}""");
            var env = new Dictionary<string, string> { ["BP_MANAGED_JSON"] = path };
            var test = ManagedPolicy.Load(n => env.GetValueOrDefault(n), isTestRun: true, registry: null);
            if (test.Source != "BP_MANAGED_JSON" || test.AiEnabled != false || test.ClipboardMaxDays != 3 || test.ClipboardIgnoredApps.FirstOrDefault() != "Slack") return "json values " + test.Summary;
            var real = ManagedPolicy.Load(n => env.GetValueOrDefault(n), isTestRun: false, registry: null);
            if (real.IsActive) return "BP_MANAGED_JSON honoured outside a test run";
            env["BP_HOME"] = TestFolder("bp-home");
            var withHome = ManagedPolicy.Load(n => env.GetValueOrDefault(n), isTestRun: false, FakeRegistry());
            if (withHome.Source != "BP_MANAGED_JSON + registry" || withHome.ClipboardMaxDays != 14 || withHome.AiEnabled != true) return "registry should win with BP_HOME: " + withHome.Source;
            return ManagedPolicy.Current.IsActive ? "the test run picked up a real policy" : null;
        });

        Check("managed: settings window locks controls", () =>
        {
            var before = ManagedOverlay.Current;
            ManagedOverlay.Current = new ManagedOverlay(policy);
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var model = w.TestCard("AiModelBox");
                if (model.Enabled || !model.Description.EndsWith("Managed by your organization: the model is set.", StringComparison.Ordinal)) return $"model card “{model.Description}” {model.Enabled}";
                var provider = w.TestCard("AiProviderBox");
                if (provider.Enabled || !provider.Description.Contains("this provider is required", StringComparison.Ordinal)) return "provider card " + provider.Description;
                var clip = w.TestCard("ClipboardBox");
                if (clip.Enabled || !clip.Description.Contains("turned off", StringComparison.Ordinal) && !clip.Description.Contains("always on", StringComparison.Ordinal)) return "clipboard card " + clip.Description;
                if (!w.TestCard("IgnoredBox").Description.Contains("also never recorded: VpnClient", StringComparison.Ordinal)) return "ignored apps note";
                if (!w.AllCards().Any(c => c.Card.Header == "Managed settings")) return "no Managed settings card";
                return w.TestCard("CurrencyBox").Enabled ? null : "an unmanaged control was locked";
            }
            finally
            {
                w.Close();
                ManagedOverlay.Current = before;
            }
        });
    }

    // ---- 27 Import ----------------------------------------------------------------------------------------------

    private static void Import(Action<string, Func<string?>> Check)
    {
        const string raycast = """
            {"builtin_package_quicklinks": {}, "quicklinks": [
              {"name": "Search GitHub", "link": "https://github.com/search?q={Query}"},
              {"name": "Docs", "link": "https://docs.example.com"}],
             "snippets": [{"name": "Signature", "text": "Best,\nSam", "keyword": ";sig"}, {"name": "Broken"}]}
            """;
        Check("import: raycast export (json)", () =>
        {
            var items = Importers.ParseRaycast(raycast);
            var links = string.Join(" | ", items.Quicklinks.Select(q => $"{q.Name}={q.Url}#{q.Keyword}"));
            if (links != "Search GitHub=https://github.com/search?q={argument}#github | Docs=https://docs.example.com#docs") return links;
            var snippets = string.Join(" | ", items.Snippets.Select(s => $"{s.Name}/{s.Keyword}/{s.Text.Replace("\n", "\\n", StringComparison.Ordinal)}"));
            return snippets == "Signature/;sig/Best,\\nSam" ? null : snippets;
        });

        Check("import: csv of name,url,keyword", () =>
        {
            var csv = "name,url,keyword\r\n\"Jira\",\"https://jira.example.com/browse/{argument}\",JI\r\nHome,~\\Documents\r\nnot a link,hello\r\nProjects,C:\\Projects,proj\r\n";
            var q = string.Join(" | ", Importers.ParseCsv(csv).Select(l => $"{l.Name}={l.Url}#{l.Keyword}"));
            return q == "Jira=https://jira.example.com/browse/{argument}#ji | Home=~\\Documents# | Projects=C:\\Projects#proj" ? null : q;
        });

        Check("import: flow launcher web searches", () =>
        {
            const string flow = """
                {"SearchSources": [
                  {"Title": "Google", "ActionKeyword": "*", "Url": "https://www.google.com/search?q={q}", "Enabled": true},
                  {"Title": "Wikipedia", "ActionKeyword": "wiki", "Url": "https://en.wikipedia.org/wiki/{q}", "Enabled": true},
                  {"Title": "Off", "ActionKeyword": "off", "Url": "https://off.example/{q}", "Enabled": false}],
                 "EnableSuggestion": false}
                """;
            var q = string.Join(" | ", Importers.ParseFlowWebSearches(flow).Select(l => $"{l.Name}={l.Url}#{l.Keyword}"));
            return q == "Google=https://www.google.com/search?q={argument}# | Wikipedia=https://en.wikipedia.org/wiki/{argument}#wiki" ? null : q;
        });

        Check("import: powertoys command palette bookmarks", () =>
        {
            const string bookmarks = """
                {"Data": [
                  {"Id": "6f3d1c2a-0000-4000-8000-000000000001", "Name": "Bing", "Bookmark": "https://www.bing.com/search?q={query}"},
                  {"Name": "Repo file", "Bookmark": "https://github.com/{owner}/{repo}"},
                  {"Name": "Guid", "Bookmark": "https://x.example/{6f3d1c2a-0000-4000-8000-000000000001}"},
                  {"Name": "", "Bookmark": "https://empty.example"}]}
                """;
            var q = string.Join(" | ", Importers.ParseCmdPalBookmarks(bookmarks).Select(l => $"{l.Name}={l.Url}"));
            return q == "Bing=https://www.bing.com/search?q={argument} | Repo file=https://github.com/{argument name=\"owner\"}/{argument name=\"repo\"} | Guid=https://x.example/{6f3d1c2a-0000-4000-8000-000000000001}" ? null : q;
        });

        Check("import: autohotkey hotstrings", () =>
        {
            const string ahk = """
                #Requires AutoHotkey v2.0
                ::btw::by the way
                :*:;sig::Best regards,`nSam ; my signature
                :R:;raw::100% {raw} `n
                ::addr::
                (
                  1 Main Street
                  Springfield
                )
                ::date::
                {
                    Send FormatTime(, "yyyy-MM-dd")
                }
                :X:;run::Run "notepad"
                ::cmd::{
                ::enter::Hello{Enter}World{!}
                /*
                ::commented::out
                */
                ^j::Send "hotkey, not a hotstring"
                """;
            var got = string.Join(" | ", Importers.ParseAutoHotkey(ahk).Select(s => $"{s.Keyword}={s.Text.Replace("\n", "\\n", StringComparison.Ordinal)}"));
            const string want = "btw=by the way | ;sig=Best regards,\\nSam | ;raw=100% {raw} `n | addr=1 Main Street\\nSpringfield | enter=Hello\\nWorld!";
            return got == want ? null : $"“{got}”, want “{want}”";
        });

        Check("import: merge skips duplicates (same link, same text) and taken keywords", () =>
        {
            var store = new SnippetStore(Path.Combine(TestFolder("bp-import"), "snippets.json"));
            store.Add("Existing", "Best,\nSam", ";old");
            store.Add("Keyword owner", "other text", ";sig");
            var settings = new SettingsData();
            settings.Quicklinks.Add(new Quicklink { Name = "Mine", Url = "https://www.github.com/search?q={argument}", Keyword = "gh" });
            var items = Importers.ParseRaycast(raycast);
            items.Snippets.Add(("Fresh", ";sig", "brand new"));
            var outcome = Importers.Merge(items, settings, store);
            if (outcome != new ImportOutcome("2 added", "Imported 1 quicklink, 1 snippet · 1 quicklink, 1 snippet already here", true)) return $"{outcome.Status}: {outcome.Detail}";
            var fresh = store.All.FirstOrDefault(s => s.Name == "Fresh");
            if (fresh == null || fresh.Keyword != "") return "a taken keyword was reused: " + fresh?.Keyword;
            var again = Importers.Merge(items, settings, store);
            return again.Status == "Up to date" ? null : "second import " + again.Status;
        });

        Check("import: a file is recognised by its contents", () =>
        {
            var dir = TestFolder("bp-import-files");
            string Kind(string name, string text)
            {
                var path = Path.Combine(dir, name);
                File.WriteAllText(path, text);
                var items = Importers.ReadFile(path, out var problem);
                return items == null ? "problem:" + (problem?.Split(':')[0] ?? "?") : $"{items.Quicklinks.Count}q{items.Snippets.Count}s";
            }
            var got = string.Join(" ", Kind("export.json", raycast), Kind("links.csv", "A,https://a.example\nB,https://b.example,b"), Kind("hot.ahk", "::omw::on my way"),
                Kind("Settings.json", """{"SearchSources": [{"Title": "T", "ActionKeyword": "t", "Url": "https://t.example/{q}"}]}"""),
                Kind("raycast.rayconfig", "binary"), Kind("photo.txt", "nothing here"));
            return got == "2q1s 2q0s 0q1s 1q0s problem:A .rayconfig is encrypted problem:Not a known format. Supported" ? null : got;
        });
    }

    // ---- 29 Favicons --------------------------------------------------------------------------------------------

    private static void Favicon(Action<string, Func<string?>> Check)
    {
        Check("favicons: private domains (the Mac's cases)", () =>
        {
            var rules = new[] { "acme", "!acme.example.com" };
            var got = string.Join(" ", new[] { "rides.acme.example.net", "acme.example.com", "www.acme.example.com", "eng.acme.example.com", "github.com", "acmemedia.example.com" }.Select(h => $"{h}={Favicons.IsPrivate(h, rules)}"));
            const string want = "rides.acme.example.net=True acme.example.com=False www.acme.example.com=False eng.acme.example.com=True github.com=False acmemedia.example.com=False";
            if (got != want) return got;
            var corp = new[] { "corp.com", " Intranet " };
            if (!Favicons.IsPrivate("corp.com", corp) || !Favicons.IsPrivate("wiki.corp.com", corp) || Favicons.IsPrivate("notcorp.com", corp) || !Favicons.IsPrivate("intranet.example.org", corp)) return "domain rules";
            return new SettingsData().PrivateDomains.SequenceEqual(rules) ? null : "default privateDomains";
        });

        Check("favicons: which url (own origin only, never private, never local)", () =>
        {
            var rules = new[] { "acme", "!acme.example.com" };
            var hosts = string.Join(" ", new[] { "https://GitHub.com/search?q=x", "http://rides.acme.example.net/a", "https://www.acme.example.com/", "ftp://files.example.com", "https://localhost:5000/", "http://192.168.1.1/", "notion://page", "  https://docs.example.com  " }
                .Select(u => Favicons.HostFor(u, rules) ?? "-"));
            if (hosts != "github.com - www.acme.example.com - - - - docs.example.com") return hosts;
            if (Favicons.FaviconUrl("github.com").ToString() != "https://github.com/favicon.ico") return "favicon url";
            if (!Favicons.SameSite(new Uri("https://www.github.com/x.png"), "github.com") || Favicons.SameSite(new Uri("https://cdn.github.com/x.png"), "github.com")
                || Favicons.SameSite(new Uri("https://evil.example/github.com"), "github.com") || Favicons.SameSite(new Uri("file:///C:/x.png"), "github.com")) return "same site";
            const string html = """
                <html><head>
                <link rel="stylesheet" href="/s.css">
                <link rel="icon" type="image/svg+xml" href="/icon.svg">
                <link rel="icon" href="https://cdn.other.example/favicon.png" sizes="32x32">
                <link rel='apple-touch-icon' href='/apple-touch.png'>
                <LINK REL="shortcut icon" HREF="/img/fav-16.png" sizes="16x16">
                <link href="/img/fav-48.png?v=2&amp;x=1" rel="icon" sizes="48x48">
                </head></html>
                """;
            var links = string.Join(" ", Favicons.IconLinks(html, new Uri("https://www.example.com/")).Select(u => u.PathAndQuery));
            return links == "/img/fav-48.png?v=2&x=1 /apple-touch.png /img/fav-16.png" ? null : links;
        });

        Check("favicons: decode and cache naming (no network)", () =>
        {
            var image = Favicons.Decode(Png(64));
            if (image is not { PixelWidth: 32, PixelHeight: 32 } || !image.IsFrozen) return $"decoded {image?.PixelWidth}";
            if (Favicons.Decode(Encoding.UTF8.GetBytes("<html>not an image</html>")) != null) return "html decoded as an image";
            if (Favicons.CacheFile("github.com") != Path.Combine(Settings.LocalDirectory, "favicons", "github.com.png")) return Favicons.CacheFile("github.com");
            // Private, local and non-web links never start a fetch.
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            foreach (var link in new[] { "https://rides.acme.example.net/", "http://localhost/", "mailto:x@example.com", "C:\\Projects" })
            {
                if (Favicons.Request(link, ui, _ => { })) return "would fetch " + link;
            }
            return null;
        });
    }

    // ---- 26 Onboarding ------------------------------------------------------------------------------------------

    private static void Onboarding(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("onboarding: window builds (pages, keycaps, AI choices), never shown in tests", () =>
        {
            if (OnboardingWindow.ShouldShow(new SettingsData())) return "would show in a test run";
            var w = new OnboardingWindow();
            try
            {
                var pages = w.Describe();
                var hotkey = string.Join(" ", Settings.Data.Hotkey.Split('+'));
                var want = new[]
                {
                    "Welcome to BetterPalette next:Get started",
                    $"Your shortcut [{hotkey}] next:Next",
                    "Quick answers with AI [Off,Ollama (local),OpenAI-compatible,Anthropic] next:Next",
                    "Bring your stuff next:Next",
                    $"You're all set [{hotkey}] next:Start using BetterPalette",
                };
                for (int i = 0; i < want.Length; i++) if (pages.ElementAtOrDefault(i) != want[i]) return $"page {i}: “{pages.ElementAtOrDefault(i)}”, want “{want[i]}”";
                if (OnboardingWindow.Keycaps("Ctrl+Shift+Space", 40, lit: true).Children.Count != 3) return "keycaps";
                if (w.HotkeyPressed()) return "the hotkey finished a tour that isn't on screen";
                if (new SettingsData().OnboardingDone) return "onboardingDone default";
                return OnboardingWindow.HotkeyPresets.All(p => Native.Hotkey.Parse(p) != null) ? null : "a preset doesn't parse";
            }
            finally { w.Close(); }
        });

        Check("settings window: import, privacy, script commands, welcome tour", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var headers = w.AllCards().Select(c => $"{c.Page.Id}/{c.Card.Header}").ToList();
                foreach (var want in new[] { "Import/Import a File…", "Import/Not importable on Windows", "Privacy/Private domains", "Privacy/Icon cache", "Commands/Script commands", "About/Welcome Tour" })
                {
                    if (!headers.Contains(want)) return $"no {want}";
                }
                foreach (var (query, header) in new[] { ("favicon", "Private domains"), ("powershell", "Script commands"), ("csv", "Import a File…"), ("onboarding", "Welcome Tour") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                w.ShowPage("Privacy");
                w.ShowPage("Import");
                return null;
            }
            finally { w.Close(); }
        });

        Check("commands: welcome tour and scripts in root search", () =>
        {
            var index = new Core.CoreIndex();
            Providers.Commands(index, new SettingsData());
            index.FinishLoading();
            if (index.Find("cmd:welcome") == null) return "no Welcome Tour command";
            return palette.IndexSummary.ContainsKey("scripts") ? null : "scripts not counted";
        });
    }

    /// <summary>An opaque orange square as PNG bytes.</summary>
    private static byte[] Png(int size)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 0x00; pixels[i + 1] = 0x88; pixels[i + 2] = 0xFF; pixels[i + 3] = 0xFF; }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
