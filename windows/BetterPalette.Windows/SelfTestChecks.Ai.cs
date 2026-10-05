// Self-test checks for the AI ports (PARITY items 12–15): settings in the Mac's JSON shapes, the wire formats with
// image parts and tools, the MCP client and the tool loop against scripts/fixtures (a stdio MCP server and an
// OpenAI-style endpoint on 127.0.0.1, both started here with Python and stopped after), skills, memory and its
// file ACL, the translation parser and card, the selection's fallback order on fakes, screenshot scaling, the
// palette's AI commands and agents, and the Settings → AI sections. Nothing leaves the PC: no real window is
// read or captured, and the only HTTP requests go to the local mock (or to 127.0.0.1:9, which refuses at once).

using System.Diagnostics;
using System.Security.AccessControl;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AiChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("ai settings: mac shapes round trip", () =>
        {
            var d = new SettingsData();
            if (d.AiCommands.Count != 8 || d.AiCommands[0].Name != "Fix Spelling and Grammar" || d.AiCommands[7].Name != "Translate to French") return "default AI commands";
            if (!d.SkillFolders.SequenceEqual(new[] { "~/.claude/skills", "~/.config/agents/skills", "~/.agents/skills", "~/.config/raycast/skills" })) return "default skill folders";
            if (!d.McpConfirm || d.AiMemory || d.AiProfile.Length != 0) return "defaults";
            const string mac = """
            {
              "aiCommands": [{"id": "6A1B5D1E-0000-4000-8000-0000000000AA", "name": "Tidy", "symbol": "wand.and.stars", "prompt": "Tidy {selection} please"}],
              "agents": [{"id": "6A1B5D1E-0000-4000-8000-0000000000BB", "name": "Writer", "symbol": "pencil", "instructions": "Be brief", "model": "", "useSkills": false, "useMCP": true}],
              "mcpServers": [{"id": "6A1B5D1E-0000-4000-8000-0000000000CC", "name": "fs", "command": "npx", "args": ["-y", "@modelcontextprotocol/server-filesystem"], "enabled": false}],
              "mcpConfirm": false, "mcpAlwaysAllow": ["fs__read_file"],
              "skillFolders": ["~/.claude/skills"], "disabledSkills": ["old"],
              "aiProfile": "Metric units", "aiMemory": true, "aiProvider": "apple"
            }
            """;
            var o = (JsonObject)JsonNode.Parse(mac)!;
            Settings.Migrate(o);
            var s = o.Deserialize<SettingsData>(Settings.Json)!;
            if (s.AiCommands.Single().Action != "aicmd:6A1B5D1E-0000-4000-8000-0000000000AA") return "aicmd id " + s.AiCommands[0].Action;
            var agent = s.Agents.Single();
            if (agent.Action != "agent:6A1B5D1E-0000-4000-8000-0000000000BB" || agent.UseSkills || !agent.UseMcp || agent.Instructions != "Be brief") return "agent";
            var server = s.McpServers.Single();
            if (server.Enabled || server.Args.Count != 2 || server.EnvKey != "mcp-env-6A1B5D1E-0000-4000-8000-0000000000CC") return "mcp server";
            if (s.McpConfirm || s.McpAlwaysAllow.Single() != "fs__read_file" || s.DisabledSkills.Single() != "old" || s.AiProfile != "Metric units" || !s.AiMemory) return "flags";
            if (AiProviders.IsOn(s)) return "the Mac's \"apple\" provider counts as on";
            var back = JsonSerializer.SerializeToNode(s, Settings.Json)!.AsObject();
            // Swift's synthesized decoders need every field: all of them are written, with the Mac's key names.
            var cmd = back["aiCommands"]![0]!.AsObject();
            if (string.Join(",", cmd.Select(p => p.Key)) != "id,name,symbol,prompt,model") return "aiCommands keys " + string.Join(",", cmd.Select(p => p.Key));
            var a = back["agents"]![0]!.AsObject();
            if (string.Join(",", a.Select(p => p.Key)) != "id,name,symbol,instructions,model,useSkills,useMCP") return "agents keys " + string.Join(",", a.Select(p => p.Key));
            var m = back["mcpServers"]![0]!.AsObject();
            if (string.Join(",", m.Select(p => p.Key)) != "id,name,command,args,enabled,url") return "mcpServers keys " + string.Join(",", m.Select(p => p.Key));
            if (m["id"]!.GetValue<string>() != "6A1B5D1E-0000-4000-8000-0000000000CC") return "id case";
            foreach (var key in new[] { "mcpConfirm", "mcpAlwaysAllow", "skillFolders", "disabledSkills", "aiProfile", "aiMemory" })
                if (!back.ContainsKey(key)) return "missing " + key;
            if (back["aiProvider"]!.GetValue<string>() != "apple") return "a Mac provider was rewritten";
            if (!SettingsData.AiIndexChanged(s, new SettingsData()) || SettingsData.AiIndexChanged(s, s.Clone())) return "index change detection";
            return null;
        });

        Check("ai: wire formats with image parts (mac shapes)", () =>
        {
            var png = ScreenCapture.Png(4, 2, new byte[4 * 2 * 4]);
            var b64 = Convert.ToBase64String(png);
            var msg = new ChatMessage("user", "what is this?", new[] { png });
            var anthropic = msg.Wire("anthropic");
            if (anthropic["content"]![0]!["type"]!.GetValue<string>() != "image" || anthropic["content"]![0]!["source"]!["media_type"]!.GetValue<string>() != "image/png"
                || anthropic["content"]![0]!["source"]!["data"]!.GetValue<string>() != b64 || anthropic["content"]![1]!["text"]!.GetValue<string>() != "what is this?") return "anthropic " + anthropic.ToJsonString();
            var openai = msg.Wire("openai");
            if (openai["content"]![0]!["type"]!.GetValue<string>() != "text" || openai["content"]![1]!["image_url"]!["url"]!.GetValue<string>() != "data:image/png;base64," + b64) return "openai " + openai.ToJsonString();
            var ollama = msg.Wire("ollama");
            if (ollama["content"]!.GetValue<string>() != "what is this?" || ollama["images"]![0]!.GetValue<string>() != b64) return "ollama " + ollama.ToJsonString();
            if (new ChatMessage("user", "hi").Wire("anthropic").ToJsonString() != "{\"role\":\"user\",\"content\":\"hi\"}") return "plain text turn";
            // The streamed request carries the image too, and keeps the Mac's other keys.
            var (url, _, body) = AiChat.Request("anthropic", "https://api.anthropic.com/", "m", "SYS", new[] { msg }, "k");
            if (url.ToString() != "https://api.anthropic.com/v1/messages" || body["messages"]![0]!["content"]![0]!["type"]!.GetValue<string>() != "image"
                || body["max_tokens"]!.GetValue<int>() != 2048 || !body["stream"]!.GetValue<bool>()) return "streamed anthropic " + body.ToJsonString()[..120];
            var (_, _, ob) = AiChat.Request("openai", "http://127.0.0.1/v1", "m", "SYS", new[] { msg }, "k");
            if (ob["messages"]![0]!["role"]!.GetValue<string>() != "system" || ob["messages"]![1]!["content"]![1]!["type"]!.GetValue<string>() != "image_url") return "streamed openai";
            return null;
        });

        Check("ai: tool requests and replies (mac shapes)", () =>
        {
            var tool = new McpTool(Guid.NewGuid(), "my server", "add.v2", new string('d', 1100), new JsonObject { ["type"] = "object" });
            if (tool.Qualified != "my_server__add_v2") return "qualified " + tool.Qualified;
            var wire = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = "2+3?" } };
            var (au, ah, ab) = AiChat.ToolRequest("anthropic", "https://api.anthropic.com", "m", "SYS", wire, new[] { tool }, "key");
            if (au.AbsolutePath != "/v1/messages" || ab["max_tokens"]!.GetValue<int>() != 4096 || ab["system"]!.GetValue<string>() != "SYS" || ab.ContainsKey("stream")
                || ab["tools"]![0]!["input_schema"]!["type"]!.GetValue<string>() != "object" || ab["tools"]![0]!["description"]!.GetValue<string>().Length != 1024
                || !ah.Contains(("x-api-key", "key")) || !ah.Contains(("anthropic-version", "2023-06-01"))) return "anthropic " + ab.ToJsonString()[..100];
            var (ou, oh, ob) = AiChat.ToolRequest("openai", "http://127.0.0.1:1/v1/", "m", "SYS", wire, new[] { tool }, "key");
            if (ou.ToString() != "http://127.0.0.1:1/v1/chat/completions" || ob.ContainsKey("stream") || ob["messages"]![0]!["role"]!.GetValue<string>() != "system"
                || ob["tools"]![0]!["function"]!["name"]!.GetValue<string>() != "my_server__add_v2" || !oh.Contains(("Authorization", "Bearer key"))) return "openai";
            var (lu, _, lb) = AiChat.ToolRequest("ollama", "http://localhost:11434", "m", "SYS", wire, Array.Empty<McpTool>(), "");
            if (lu.AbsolutePath != "/api/chat" || lb["stream"]!.GetValue<bool>() || lb.ContainsKey("tools")) return "ollama";
            // Replies: Anthropic content blocks, OpenAI tool_calls with JSON-string arguments, Ollama with an object.
            var at = AiChat.ParseToolTurn((JsonObject)JsonNode.Parse("""{"content":[{"type":"text","text":"Let me add."},{"type":"tool_use","id":"tu_1","name":"mock__add","input":{"a":2,"b":3}}]}""")!, "anthropic")!;
            if (at.Text != "Let me add." || at.Calls.Single().Id != "tu_1" || at.Calls[0].Arguments["b"]!.GetValue<int>() != 3 || at.AssistantMessage["content"]!.AsArray().Count != 2) return "anthropic reply";
            var ot = AiChat.ParseToolTurn((JsonObject)JsonNode.Parse("""{"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"mock__add","arguments":"{\"a\": 2, \"b\": 3}"}}]}}]}""")!, "openai")!;
            if (ot.Text != "" || ot.Calls.Single().Arguments["a"]!.GetValue<int>() != 2 || ot.AssistantMessage["tool_calls"] == null || ot.AssistantMessage["content"]!.GetValue<string>() != "") return "openai reply";
            var lt = AiChat.ParseToolTurn((JsonObject)JsonNode.Parse("""{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"mock__add","arguments":{"a":1}}}]}}""")!, "ollama")!;
            if (lt.Calls.Single().Arguments["a"]!.GetValue<int>() != 1 || lt.Calls[0].Id.Length == 0) return "ollama reply";
            if (AiChat.ParseToolTurn(new JsonObject { ["error"] = "x" }, "openai") != null) return "an error reply parsed";
            if (AiChat.SortedJson((JsonObject)JsonNode.Parse("""{"b":1,"a":{"d":2,"c":"é"}}""")!) != """{"a":{"c":"é","d":2},"b":1}""") return "sorted args";
            return null;
        });

        Check("mcp: command lookup, arguments, claude desktop import (read only)", () =>
        {
            var dir = Path.Combine(Settings.LocalDirectory, "mcp-test");
            Directory.CreateDirectory(Path.Combine(dir, "bin"));
            File.WriteAllText(Path.Combine(dir, "bin", "fakenpx.cmd"), "@echo off");
            File.WriteAllText(Path.Combine(dir, "bin", "fakenpx"), "#!/bin/sh"); // npm's Unix script beside the .cmd: never picked
            var (file, args) = McpClient.Resolve("fakenpx", new[] { "-y", "a b", "x&y" }, Path.Combine(dir, "bin"));
            if (!file.EndsWith(@"\cmd.exe", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(args, $"/d /s /c \"{Path.Combine(dir, "bin", "fakenpx.cmd")} -y \"a b\" \"x&y\"\"", StringComparison.OrdinalIgnoreCase)) return $"cmd: {file} {args}";
            var (exe, exeArgs) = McpClient.Resolve(@"C:\Tools\server.exe", new[] { "--root", @"C:\My Files\", "say \"hi\"" }, "");
            if (exe != @"C:\Tools\server.exe" || exeArgs != @"--root ""C:\My Files\\"" ""say \""hi\""""") return $"exe: {exe} {exeArgs}";
            if (string.Join("|", SettingsWindow.SplitArgs("-y \"C:\\My Files\\x\"  --flag \"\"")) != "-y|C:\\My Files\\x|--flag|") return "split " + string.Join("|", SettingsWindow.SplitArgs("-y \"C:\\My Files\\x\"  --flag \"\""));
            if (SettingsWindow.JoinArgs(new[] { "-y", "C:\\My Files\\x" }) != "-y \"C:\\My Files\\x\"") return "join";
            var env = SettingsWindow.ParseEnv("TOKEN=abc=def  EMPTY= bad");
            if (env.Count != 2 || env["TOKEN"] != "abc=def" || env["EMPTY"] != "") return "env " + string.Join(",", env);
            var config = Path.Combine(dir, "claude_desktop_config.json");
            File.WriteAllText(config, """{"mcpServers": {"zeta": {"command": "uvx", "args": ["mcp-server-git"], "env": {"TOKEN": "t0k"}}, "remote": {"url": "https://example.com/mcp"}, "alpha": {"command": "npx", "args": ["-y", "x"]}}}""");
            var before = File.ReadAllText(config);
            var found = McpHub.ImportFromClaudeDesktop(config);
            if (string.Join(",", found.Select(f => $"{f.Config.Name}:{f.Config.Command}:{f.Config.Args.Count}:{f.Env.Count}")) != "alpha:npx:2:0,zeta:uvx:1:1") return "import " + string.Join(",", found.Select(f => f.Config.Name));
            if (File.ReadAllText(config) != before) return "the config was changed";
            // Environment values go to secrets.dat, sealed; never to settings.json.
            var s = found[1].Config;
            s.SetEnv(found[1].Env);
            bool saved = s.Env().GetValueOrDefault("TOKEN") == "t0k";
            bool inSettings = JsonSerializer.Serialize(s, Settings.Json).Contains("t0k", StringComparison.Ordinal);
            s.SetEnv(new Dictionary<string, string>());
            return saved && !inSettings && !SecretStore.Has(s.EnvKey) ? null : $"env saved {saved}, in settings {inSettings}";
        });

        Check("skills: scan, front matter, load, disabled", () =>
        {
            var root = Path.Combine(Settings.LocalDirectory, "skills-scan");
            Directory.CreateDirectory(Path.Combine(root, "b-skill"));
            Directory.CreateDirectory(Path.Combine(root, "a-skill"));
            Directory.CreateDirectory(Path.Combine(root, "no-skill"));
            // With a BOM, as Notepad and PowerShell 5 write UTF-8.
            File.WriteAllText(Path.Combine(root, "a-skill", "SKILL.md"), "---\nname: \"Alpha\"\ndescription: Does alpha things\n---\n# Alpha\nSteps…\n", new System.Text.UTF8Encoding(true));
            File.WriteAllText(Path.Combine(root, "b-skill", "SKILL.md"), "# Title\r\n\r\nFirst paragraph is the description.\r\n");
            var other = Path.Combine(Settings.LocalDirectory, "skills-dup");
            Directory.CreateDirectory(Path.Combine(other, "x"));
            File.WriteAllText(Path.Combine(other, "x", "SKILL.md"), "---\nname: alpha\ndescription: duplicate\n---\n");
            var found = Skills.Scan(new[] { root, other.Replace('\\', '/') });
            if (string.Join("|", found.Select(k => $"{k.Name}:{k.Description}")) != "Alpha:Does alpha things|b-skill:First paragraph is the description.") return string.Join("|", found.Select(k => $"{k.Name}:{k.Description}"));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (Skills.Expand("~/.claude/skills") != home + @"\.claude\skills") return "expand " + Skills.Expand("~/.claude/skills");
            var tool = Skills.Tool(found);
            if (tool.Qualified != "skills__load_skill" || !tool.Description.Contains("Alpha: Does alpha things | b-skill:", StringComparison.Ordinal)) return "tool " + tool.Description;
            var before = Settings.Data.Clone();
            try
            {
                var next = Settings.Data.Clone();
                next.SkillFolders = new() { root };
                next.DisabledSkills = new() { "b-skill" };
                Settings.Update(next);
                if (!Skills.Load("alpha").Contains("Steps…", StringComparison.Ordinal)) return "load";
                if (Skills.Load("b-skill") != "No skill named b-skill.") return "a disabled skill loaded";
                return Skills.Enabled(Settings.Data).Count == 1 ? null : "enabled";
            }
            finally { Settings.Update(before); }
        });

        Check("ai memory: mac shape, owner-only file, system prompt", () =>
        {
            var memory = AiMemory.Shared;
            memory.Clear();
            memory.Add("  Prefers metric units ");
            memory.Add("prefers METRIC units"); // the same fact
            memory.Add("");
            var file = AiMemory.FilePath;
            if (!File.Exists(file)) return "no ai-memory.json";
            var json = JsonNode.Parse(File.ReadAllText(file))!.AsArray();
            var fact = json.Single()!.AsObject();
            if (string.Join(",", fact.Select(p => p.Key)) != "id,text,date" || fact["text"]!.GetValue<string>() != "Prefers metric units"
                || fact["date"]!.GetValue<double>() < 8e8 || fact["id"]!.GetValue<string>() != fact["id"]!.GetValue<string>().ToUpperInvariant()) return "shape " + fact.ToJsonString();
            var acl = new FileInfo(file).GetAccessControl();
            var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            if (!acl.AreAccessRulesProtected || rules.Count != 1 || !rules[0].IdentityReference.Equals(me)) return $"acl: protected {acl.AreAccessRulesProtected}, {rules.Count} rules";
            memory.Reload();
            var s = new SettingsData { AiProfile = "PROFILE-MARK", AiMemory = true };
            var add = AiMemory.SystemAddition(s);
            if (!add.Contains("About the user (from their settings): PROFILE-MARK", StringComparison.Ordinal) || !add.Contains("- Prefers metric units", StringComparison.Ordinal)) return "system " + add;
            if (AiMemory.SystemAddition(new SettingsData { AiMemory = false }).Length != 0) return "memory off still adds facts";
            if (AiMemory.Tool.Qualified != "memory__remember") return "tool";
            memory.Clear();
            return memory.Facts.Count == 0 ? null : "clear";
        });

        Check("translation: parser and card", () =>
        {
            var cases = new (string Query, string Want)[]
            {
                ("hello world in french", "hello world|fr"), ("translate good morning to french", "good morning|fr"), ("tr bonjour into english", "bonjour|en"),
                ("Hola amigo in Spanish", "Hola amigo|es"), ("merci in français", "merci|fr"), ("what is in the box in german", "what is in the box|de"),
                ("good night in mandarin", "good night|zh"), ("100 usd to cad", "-"), ("5 km to mi", "-"), ("files in documents", "-"), ("in french", "-"), ("translate  in french", "-"),
            };
            foreach (var (q, want) in cases)
            {
                var got = Translator.Parse(q) is { } r ? $"{r.Text}|{r.Target}" : "-";
                if (got != want) return $"“{q}” → {got}, want {want}";
            }
            if (Translator.LanguageName("fr") != "French" && Translator.LanguageName("fr") != "Français") return "language name " + Translator.LanguageName("fr");
            if (Translator.Prompt(new Translator.Request("good morning", "fr")) != $"Translate into {Translator.LanguageName("fr")}. Reply with the translation only, no quotes or notes.\n\ngood morning") return "prompt";
            var before = Settings.Data.Clone();
            try
            {
                // AI off: no card (nothing would be sent); on: the cached translation as a card, first.
                if (palette.TestQuery("good morning in french").Any(h => h.Subtitle.StartsWith("Translation", StringComparison.Ordinal))) return "a card with AI off";
                var next = Settings.Data.Clone();
                next.AiProvider = "ollama";
                Settings.Update(next);
                Translator.Seed(new Translator.Request("good morning", "fr"), "Bonjour");
                var (hit, _, card) = palette.TestAnswer("good morning in french");
                if (hit?.Title != "Bonjour" || hit.Action != "copy:Bonjour" || card == null || card.Left != "good morning" || card.LeftLabel != "Original" || card.Right != "Bonjour")
                    return $"card {hit?.Title} {hit?.Subtitle} {card}";
                return null;
            }
            finally { Settings.Update(before); }
        });

        Check("selection: fallback order on fakes", () =>
        {
            var log = new List<string>();
            void Run(SelectionReader.Seen seen, bool terminal, string copied)
            {
                SelectionReader.Choose(seen, terminal, back => { log.Add("copy"); back(copied, new()); }, (t, _) => log.Add($"[{t}]"));
            }
            Run(new("from uia", false), terminal: false, "x");    // UI Automation wins, no Ctrl+C
            Run(new("", false), terminal: false, "copied");       // an empty TextPattern selection: the round trip
            Run(new(null, false), terminal: false, "copied");     // no TextPattern: the round trip
            Run(new(null, false), terminal: true, "copied");      // terminal: never Ctrl+C
            Run(new("in terminal", false), terminal: true, "x");  // but UIA works there
            Run(new(null, true), terminal: false, "secret");      // password field: nothing
            var got = string.Join(" ", log);
            if (got != "[from uia] copy [copied] copy [copied] [] [in terminal] []") return got;
            // The stub stands in for the app in front (used by the AI command check below).
            SelectionReader.TestStub = () => ("stub text", new List<string> { @"C:\a.txt" });
            try
            {
                string text = "";
                int files = 0;
                SelectionReader.Capture(IntPtr.Zero, Dispatcher.CurrentDispatcher, (t, f) => { text = t; files = f.Count; });
                if (text != "stub text" || files != 1) return "stub";
            }
            finally { SelectionReader.TestStub = null; }
            var none = "";
            SelectionReader.Read(IntPtr.Zero, Dispatcher.CurrentDispatcher, t => none = t + "|");
            return none == "|" ? null : "no window";
        });

        Check("screen awareness: png size limit and crop", () =>
        {
            var wide = new byte[3000 * 1000 * 4];
            var png = ScreenCapture.Png(3000, 1000, wide);
            var (w, h) = ScreenCapture.PngSize(png);
            if (w != 1568 || Math.Abs(h - 522.7) > 1) return $"scaled {w}×{h}";
            if (ScreenCapture.PngSize(ScreenCapture.Png(800, 600, new byte[800 * 600 * 4])) != (800, 600)) return "small one resized";
            if (ScreenCapture.Fit(png, 1000) is not { } fit || ScreenCapture.PngSize(fit).Width != 1000 || Math.Abs(ScreenCapture.PngSize(fit).Height - 333.4) > 1) return "fit";
            if (!ReferenceEquals(ScreenCapture.Fit(png), png)) return "a small enough PNG was re-encoded";
            if (ScreenCapture.Fit(new byte[] { 1, 2, 3 }) != null) return "garbage read as an image";
            // A 4×3 image, each pixel's blue = its index; the 2×2 at (1, 1) is pixels 5, 6, 9, 10.
            var px = new byte[4 * 3 * 4];
            for (int i = 0; i < 12; i++) px[i * 4] = (byte)i;
            if (ScreenCapture.Crop(px, 4, 3, 1, 1, 2, 2) is not { } c || c.Item1 != 2 || c.Item2 != 2 || string.Join(",", Enumerable.Range(0, 4).Select(i => c.Item3[i * 4])) != "5,6,9,10") return "crop";
            if (ScreenCapture.Crop(px, 4, 3, 3, 2, 5, 5) is not { } edge || edge.Item1 != 1 || edge.Item2 != 1) return "crop at the edge";
            return null;
        });

        Check("palette: AI commands, agents and screen commands in root search", () =>
        {
            var s = new SettingsData { Agents = new() { new AiAgent { Name = "BP Test Agent", Instructions = "AGENT-MARK", Model = "tiny" } } };
            var index = new Core.CoreIndex();
            AiCatalog.Add(index, s);
            index.FinishLoading();
            string Top(string q) => index.Query(q, 3).FirstOrDefault()?.Action ?? "-";
            if (Top("fix spelling") != s.AiCommands[0].Action) return "fix spelling → " + Top("fix spelling");
            if (Top("bp test agent") != s.Agents[0].Action) return "agent → " + Top("bp test agent");
            foreach (var (q, want) in new[] { ("search selection", "cmd:selection"), ("ask ai about front window", "cmd:ai-window"), ("ask ai about screen area", "cmd:ai-area"), ("ask ai about screen", "cmd:ai-screen") })
                if (Top(q) != want) return $"{q} → {Top(q)}";
            var before = Settings.Data.Clone();
            try
            {
                var next = Settings.Data.Clone();
                next.Agents = s.Agents;
                Settings.Update(next);
                palette.TestOpenAgent(s.Agents[0].Action);
                var text = palette.TestChatText();
                if (palette.TestMode != "ai" || palette.TestModeChip != "BP Test Agent" || !text.Contains("BP Test Agent · tiny AGENT-MARK", StringComparison.Ordinal)) return $"agent chat: {palette.TestMode} {palette.TestModeChip} {text}";
                if (palette.TestChat.Agent?.Name != "BP Test Agent") return "agent not set";
                palette.TestLeaveAi();
                if (palette.TestChat.Agent != null) return "the agent stayed after leaving";
                // Selected files (Search Selection over Explorer) become file rows.
                palette.ShowSelectedFiles(new() { @"C:\Windows\notepad.exe", @"C:\Windows\explorer.exe" });
                if (palette.TestMode != "files" || palette.TestModeChip != "2 Files" || palette.TestRowCount != 2) return $"files: {palette.TestMode} {palette.TestModeChip} {palette.TestRowCount}";
                palette.TestLeaveAi();
                return null;
            }
            finally { Settings.Update(before); }
        });

        Check("palette: an AI command on the selection (prompt, Replace Selection)", () =>
        {
            var before = Settings.Data.Clone();
            try
            {
                // 127.0.0.1:9 refuses at once: the request fails locally, and the prompt is what's checked.
                var next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = "http://127.0.0.1:9/v1";
                next.SkillFolders = new();
                next.McpServers = new();
                next.AiMemory = false;
                Settings.Update(next);
                var fix = next.AiCommands[0];
                var task = palette.BeginAiCommand(fix, "teh text");
                var chat = palette.TestChat;
                if (chat.Messages.FirstOrDefault()?.Content != fix.Prompt + "\n\n---\nteh text") return "prompt " + chat.Messages.FirstOrDefault()?.Content;
                if (palette.TestModeChip != fix.Name || !palette.TestChatActions().Contains("Replace Selection [Shift+↵]")) return "chip or actions: " + string.Join(", ", palette.TestChatActions());
                Pump(task, TimeSpan.FromSeconds(10));
                if (!chat.LastAnswer.StartsWith("⚠", StringComparison.Ordinal)) return "answer " + chat.LastAnswer;
                var inline = new AiCommand { Name = "Inline", Prompt = "Fix “{selection}” now" };
                palette.BeginAiCommand(inline, "abc");
                if (chat.Messages.FirstOrDefault()?.Content != "Fix “abc” now") return "{selection} " + chat.Messages.FirstOrDefault()?.Content;
                palette.TestLeaveAi();
                if (palette.TestChatActions().Contains("Replace Selection [Shift+↵]")) return "Replace Selection stayed after leaving";
                return null;
            }
            finally
            {
                palette.TestLeaveAi();
                Settings.Update(before);
            }
        });

        Check("ai: tool loop against the mocks (mcp approval, always allow, deny, skills, agent, vision, memory, translation)", () => ToolLoopAgainstMocks(palette));

        AiChatChecks(Check, palette); // SelfTestChecks.Chats.cs: saved chats, models, remote MCP, the translator

        Check("settings window: AI sections", () =>
        {
            var before = Settings.Data.Clone();
            var next = Settings.Data.Clone();
            next.Agents = new() { new AiAgent { Name = "Writer", Instructions = "Be brief" } };
            next.McpServers = new() { new McpServerConfig { Name = "fs", Command = "npx", Args = new() { "-y", "server" }, Enabled = false } };
            next.McpAlwaysAllow = new() { "fs__read" };
            next.AiMemory = true;
            Settings.Update(next);
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var headers = w.AllCards().Where(c => c.Page.Id == "Ai").Select(c => c.Card.Header).ToList();
                foreach (var want in new[] { "AI Commands", "Agents", "About you", "Let AI remember things you tell it", "Skill folders", "Skills", "MCP servers", "Ask before each tool call", "Always allowed: 1 tool" })
                    if (!headers.Contains(want)) return $"no “{want}” card in {string.Join(", ", headers)}";
                foreach (var (query, header) in new[] { ("mcp", "MCP servers"), ("remember", "Let AI remember things you tell it"), ("agent", "Agents"), ("skill folder", "Skill folders"), ("grammar", "AI Commands") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                return null;
            }
            finally
            {
                w.Close();
                Settings.Update(before);
            }
        });
    }

    /// <summary>Runs the dispatcher (as the app's message loop would) until `task` ends or the time is up.</summary>
    private static bool Pump(Task task, TimeSpan timeout) => PumpUntil(() => task.IsCompleted, timeout);

    private static bool PumpUntil(Func<bool> done, TimeSpan timeout)
    {
        if (done()) return true;
        var frame = new DispatcherFrame();
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => { if (done() || DateTime.UtcNow - started > timeout) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        return done();
    }

    /// <summary>python.exe on PATH, not the Store's "python" alias (which would open the Store).</summary>
    private static string? Python()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var p = Path.Combine(dir.Trim(), "python.exe");
                if (File.Exists(p)) return p;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>scripts\fixtures\name, from the repo above windows\dist.</summary>
    private static string? Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var f = Path.Combine(dir.FullName, "scripts", "fixtures", name);
            if (File.Exists(f)) return f;
        }
        return null;
    }

    /// <summary>The Mac's MCP end-to-end test (macos/Sources/SelfTest.swift, scripts/test.sh): ai_tools_mock.py asks for
    /// mock__add from mcp_mock.py, loads a skill, sees a screenshot, remembers a fact and translates, through the real
    /// chat code and, for the approvals, the palette's own keys.</summary>
    private static string? ToolLoopAgainstMocks(PaletteWindow palette)
    {
        var python = Python();
        var aiMock = Fixture("ai_tools_mock.py");
        var mcpMock = Fixture("mcp_mock.py");
        if (python == null || aiMock == null || mcpMock == null)
        {
            Notes["toolLoop"] = $"skipped: python {python ?? "not found"}, fixtures {aiMock ?? "not found"}";
            return null;
        }
        var start = new ProcessStartInfo(python, $"-u \"{aiMock}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var mock = Process.Start(start)!;
        mock.ErrorDataReceived += (_, _) => { };
        mock.BeginErrorReadLine();
        var before = Settings.Data.Clone();
        var chat = palette.TestChat;
        try
        {
            var portLine = mock.StandardOutput.ReadLineAsync();
            if (!portLine.Wait(TimeSpan.FromSeconds(15)) || !int.TryParse(portLine.Result, out int port)) return "the AI mock didn't start";
            var skillDir = Path.Combine(Settings.LocalDirectory, "skills-test", "bp-test-skill");
            Directory.CreateDirectory(skillDir);
            File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), "---\nname: bp-test-skill\ndescription: Test skill for the self-test\n---\n# Test\nBP-SKILL-OK follow these steps\n");
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "mock";
            next.McpServers = new() { new McpServerConfig { Name = "mock", Command = python, Args = new() { "-u", mcpMock } } };
            next.McpConfirm = true;
            next.McpAlwaysAllow = new();
            next.SkillFolders = new() { Path.GetDirectoryName(skillDir)! };
            next.DisabledSkills = new();
            next.AiProfile = "";
            next.AiMemory = false;
            Settings.Update(next);
            AiMemory.Shared.Clear();
            var timeout = TimeSpan.FromSeconds(60);

            // 1. MCP through the palette's chat: the approval prompt shows, ↵ allows it.
            chat.Reset();
            chat.Agent = null;
            int approvals = 0;
            string prompt = "";
            AiChat.Approval? seen = null;
            Action key = () => palette.TestApprovalKey(Key.Enter, ModifierKeys.None);
            void OnUpdate()
            {
                palette.TestRenderChat();
                if (chat.PendingApproval is not { } p || ReferenceEquals(p, seen)) return;
                seen = p;
                approvals++;
                prompt = palette.TestChatText();
                Dispatcher.CurrentDispatcher.BeginInvoke(key);
            }
            if (!Pump(chat.Send("What is 2 + 3?", OnUpdate), timeout)) return "mcp chat timed out: " + chat.LastAnswer;
            if (approvals != 1 || !chat.LastAnswer.Contains("🔧 mock · add ✓", StringComparison.Ordinal) || !chat.LastAnswer.Contains("The sum is 5", StringComparison.Ordinal))
                return $"mcp: {approvals} approval(s): {chat.LastAnswer}";
            if (!prompt.Contains("Allow mock · add?", StringComparison.Ordinal) || !prompt.Contains("{\"a\":2,\"b\":3}", StringComparison.Ordinal) || !prompt.EndsWith("AI · waiting for your OK to run a tool", StringComparison.Ordinal))
                return "approval prompt: " + prompt;
            var status = McpHub.Shared.Status(Settings.Data.McpServers[0]);
            if (!status.Running || status.Tools.Single().Name != "add") return "status " + status.Error;

            // 2. Ctrl+↵: always allow; the next call doesn't ask.
            chat.Reset();
            key = () => palette.TestApprovalKey(Key.Enter, ModifierKeys.Control);
            if (!Pump(chat.Send("What is 2 + 3?", OnUpdate), timeout) || approvals != 2 || !Settings.Data.McpAlwaysAllow.Contains("mock__add")) return "always allow: " + string.Join(",", Settings.Data.McpAlwaysAllow);
            chat.Reset();
            if (!Pump(chat.Send("What is 2 + 3?", OnUpdate), timeout) || approvals != 2 || !chat.LastAnswer.Contains("The sum is 5", StringComparison.Ordinal)) return $"asked again ({approvals}): {chat.LastAnswer}";

            // 3. Esc: denied, and the model is told so.
            next = Settings.Data.Clone();
            next.McpAlwaysAllow = new();
            Settings.Update(next);
            chat.Reset();
            key = () => palette.TestApprovalKey(Key.Escape, ModifierKeys.None);
            if (!Pump(chat.Send("What is 2 + 3?", OnUpdate), timeout) || approvals != 3 || !chat.LastAnswer.Contains("— declined", StringComparison.Ordinal)
                || !chat.LastAnswer.Contains("The sum is The user declined this tool call.", StringComparison.Ordinal)) return "deny: " + chat.LastAnswer;

            // 4. Skills, as an agent without MCP: its instructions reach the model.
            var skillChat = new AiChat { Agent = new AiAgent { Name = "Tester", Instructions = "AGENT-MARK", UseMcp = false } };
            if (!Pump(skillChat.Send("use the skill please", () => { }), timeout)) return "skill chat timed out";
            if (!skillChat.LastAnswer.Contains("📘 Using skill bp-test-skill", StringComparison.Ordinal) || !skillChat.LastAnswer.Contains("Skill says BP-SKILL-OK follow these steps agent=yes", StringComparison.Ordinal))
                return "skills: " + skillChat.LastAnswer;

            // 5. Screen awareness: the attached PNG goes as an image_url part.
            var visionChat = new AiChat();
            visionChat.Attachments.Add(ScreenCapture.Png(64, 48, new byte[64 * 48 * 4]));
            if (!Pump(visionChat.Send("what is on my screen?", () => { }), timeout) || visionChat.LastAnswer != "Saw a PNG screenshot") return "vision: " + visionChat.LastAnswer;
            if (visionChat.Messages[0].Images.Count != 1 || visionChat.Attachments.Count != 0) return "vision attachments";

            // 6. Personalization: the profile and a remembered fact reach the next chat's system prompt.
            next = Settings.Data.Clone();
            next.AiProfile = "PROFILE-MARK";
            next.AiMemory = true;
            Settings.Update(next);
            var memoryChat = new AiChat();
            if (!Pump(memoryChat.Send("remember that I like tea", () => { }), timeout)) return "memory chat timed out";
            var memoryChat2 = new AiChat();
            if (!Pump(memoryChat2.Send("What do I like?", () => { }), timeout)) return "memory follow-up timed out";
            var facts = string.Join(",", AiMemory.Shared.Facts.Select(f => f.Text));
            if (!memoryChat.LastAnswer.Contains("🧠 Remembered: BP likes tea", StringComparison.Ordinal) || !memoryChat.LastAnswer.EndsWith("Noted", StringComparison.Ordinal)
                || memoryChat2.LastAnswer != "profile=True fact=True" || facts != "BP likes tea") return $"memory: {memoryChat.LastAnswer} | {memoryChat2.LastAnswer} | {facts}";

            // 7. Translation, through the provider (Quick: one question, no tools).
            var r = new Translator.Request("good evening", "fr");
            bool landed = false;
            if (Translator.Translation(r, () => landed = true) != null) return "translation cached before asking";
            if (!PumpUntil(() => landed, timeout)) return "translation timed out";
            var translated = Translator.Translation(r, () => { });
            if (translated != "Bonjour (mock)") return "translation: " + translated;

            // 8. Ask AI for emoji: the picks come back, keep only pictographs, and lead the grid.
            palette.FetchAiEmoji("celebrating a launch");
            if (!PumpUntil(() => palette.TestAiEmoji("celebrating a launch").Count > 0, timeout)) return "emoji picks timed out";
            if (string.Concat(palette.TestAiEmoji("celebrating a launch")) != "🚀🎉🥳") return "emoji picks: " + string.Concat(palette.TestAiEmoji("celebrating a launch"));
            Notes["toolLoop"] = $"{approvals} approvals; {chat.LastAnswer.Replace("\n", " ")}";
            return null;
        }
        finally
        {
            chat.Reset();
            McpHub.Shared.StopAll();
            AiMemory.Shared.Clear();
            Settings.Update(before);
            try { mock.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }
}
