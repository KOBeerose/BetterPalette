// Self-test for the features of 2026-10-14 (ROADMAP 6.24 rest, 6.16 rest, 6.14, 6.15, 6.30, 6.27): Prefer Existing Tab
// against the fake browsers (ExtensionBrowser.Fake.cs; nothing real is focused or opened), the inline hotkey recorder
// (Record Hotkey… in Ctrl+K), the built-in agents, scheduled prompts with the clock handed in, extensions as AI tools
// with the fixture's echo tool, crypto prices against scripts/fixtures/crypto_mock.py, and the window extras' geometry.
// The AI parts run against scripts/fixtures/ai_chat_mock.py (127.0.0.1).

using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Core;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void FeatureChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("quicklinks: Prefer Existing Tab finds the window showing the link (fake browsers), never a private one, else opens", () => PreferTabCheck());
        Check("keys: Record Hotkey… in Ctrl+K records in the field, refuses another command's keys, saves and removes", () => RecordHotkeyCheck(palette));
        Check("agents: built-in Writer, Coder, Researcher listed with yours, scoped tools, copies are yours, never overwrite (against the mock)", () => BuiltInAgentsCheck(palette));
        Check("ai: extensions as AI tools (the fixture's echo: declared, allowed and @-mentioned only, its sandboxed host, approval; against the mock)", () => ExtensionToolsCheck());
        Check("calculator: crypto prices (off by default and silent, one cached request when on, coin amounts; against the mock)", () => CryptoRatesCheck(palette));
        Check("calculator: currency symbols (₹ ₺, before or after), Indian digit groups and country names (\"208409 turkey to italy\")", () => CurrencyWordsCheck(palette));
        Check("windows: fourths, sixths, maximize height / width, move keeping the size (geometry)", () => WindowExtrasCheck());
        Check("ai: scheduled prompts (once, hourly, daily; a missed run within the day once; into their own chat; policy and chat history respected; no timer when none)", () => ScheduledPromptsCheck());
    }

    private static string? CurrencyWordsCheck(PaletteWindow palette)
    {
        var before = palette.TestRates;
        try
        {
            palette.SetRates("2026-09-30", new() { ["USD"] = 1.08, ["CAD"] = 1.47, ["INR"] = 90, ["TRY"] = 36 });
            string Title(string q) => palette.TestQuery(q).FirstOrDefault(h => h.Kind == Kind.Convert)?.Title ?? "-";
            var want = new (string Query, string Title)[]
            {
                ("21,374₹ to us", "256.49 USD"), ("₹21,374 to cad", "349.11 CAD"), ("208409 Turkey to Italy", "5,789.14 EUR"),
                ("Rs. 1,00,000 to usd", "1,200.00 USD"), ("208409 turkey", "-"), ("3 italy", "-"),
            };
            foreach (var (q, expected) in want) if (Title(q) != expected) return $"{q}: {Title(q)} (want {expected})";
            return null;
        }
        finally
        {
            palette.SetRates(before?.Date ?? "", before?.Rates ?? new());
        }
    }

    private static string? WindowExtrasCheck()
    {
        var area = new Frame(0, 0, 1920, 1040);
        var frame = new Frame(100, 200, 800, 600);
        string At(string id, Frame f, double gap = 0) => WindowCommands.Target(id, f, area, gap)?.ToString() ?? "-";
        var want = new (string Id, string Frame)[]
        {
            ("fourth1", "0,0 480x1040"), ("fourth2", "480,0 480x1040"), ("fourth4", "1440,0 480x1040"),
            ("sixth1", "0,0 640x520"), ("sixth3", "1280,0 640x520"), ("sixth5", "640,520 640x520"), ("sixth6", "1280,520 640x520"),
            ("maxheight", "100,0 800x1040"), ("maxwidth", "0,200 1920x600"),
            ("moveleft", "0,200 800x600"), ("moveright", "1120,200 800x600"), ("moveup", "100,0 800x600"), ("movedown", "100,440 800x600"),
        };
        foreach (var (id, expected) in want) if (At(id, frame) != expected) return $"{id}: {At(id, frame)} (want {expected})";
        if (At("moveleft", new Frame(50, 200, 2000, 600)) != "0,200 1920x600") return "a window wider than the screen";
        if (At("moveright", frame, 8) != "1112,200 800x600" || At("maxheight", frame, 8) != "100,8 800x1024") return "with a gap: " + At("moveright", frame, 8) + " " + At("maxheight", frame, 8);
        if (WindowCommands.All.Select(c => c.Id).Distinct().Count() != WindowCommands.All.Length) return "duplicate ids";
        return WindowCommands.All.Count(c => c.Id.StartsWith("fourth", StringComparison.Ordinal) || c.Id.StartsWith("sixth", StringComparison.Ordinal) || c.Id.StartsWith("move", StringComparison.Ordinal) || c.Id is "maxheight" or "maxwidth")
            == 16 ? null : "the new commands";
    }

    private static string? CryptoRatesCheck(PaletteWindow palette)
    {
        var parsed = CryptoRates.Parse(System.Text.Encoding.UTF8.GetBytes("{\"bitcoin\":{\"eur\":50000},\"ethereum\":{\"eur\":-1},\"solana\":{\"usd\":3}}"));
        if (parsed is not { Count: 1 } || Math.Abs(parsed["BTC"] - 0.00002) > 1e-12) return "parse";
        if (CryptoRates.Parse("[]"u8.ToArray()) != null || CryptoRates.Parse("nope"u8.ToArray()) != null) return "bad answers";
        if (PaletteWindow.CoinAmount(100 / 1.08 * 0.00002) != "0.001852" || PaletteWindow.CoinAmount(1.25) != "1.25" || PaletteWindow.CoinAmount(12345.678) != "12,345.68") return "amounts: " + PaletteWindow.CoinAmount(100 / 1.08 * 0.00002);
        if (CryptoRates.Coins.Any(c => c.Ticker.Length != 3)) return "a ticker the core can't read";
        if (StartMock("crypto_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var baseUrl = CryptoRates.BaseUrl;
        var cache = Path.Combine(Settings.LocalDirectory, "crypto-rates.json");
        var crypto = new CryptoRates();
        using var http = new System.Net.Http.HttpClient();
        string Count() => http.GetStringAsync($"http://127.0.0.1:{port}/count").GetAwaiter().GetResult();
        try
        {
            CryptoRates.BaseUrl = $"http://127.0.0.1:{port}";
            if (File.Exists(cache)) File.Delete(cache);
            Dictionary<string, double>? got = null;
            // Off (the default): nothing asked, no timer.
            if (new SettingsData().CryptoPrices) return "on by default";
            crypto.Configure(false, r => got = r);
            Pump(Task.Delay(300), TimeSpan.FromSeconds(2));
            if (crypto.IsOn || got != null || !Count().StartsWith("0 ", StringComparison.Ordinal)) return "something happened while off: " + Count();
            // On: one GET with the fixed coin list in euros, cached, handed to the calculator.
            crypto.Configure(true, r => got = r);
            if (!PumpUntil(() => got is { Count: > 0 }, TimeSpan.FromSeconds(10))) return "no rates";
            var count = Count();
            if (!count.StartsWith("1 ids=bitcoin,ethereum,solana", StringComparison.Ordinal) || !count.EndsWith("&vs_currencies=eur", StringComparison.Ordinal) || !File.Exists(cache) || got!.Count != 2) return "request: " + count;
            crypto.Configure(true, r => got = r);
            Pump(Task.Delay(300), TimeSpan.FromSeconds(2));
            if (!Count().StartsWith("1 ", StringComparison.Ordinal)) return "asked again within the hour";
            palette.SetCryptoRates(got);
            var toEur = palette.TestQuery("1 btc to eur").FirstOrDefault(h => h.Kind == Kind.Convert);
            if (toEur?.Title != "50,000.00 EUR" || !toEur.Subtitle.EndsWith("· CoinGecko", StringComparison.Ordinal)) return $"1 btc to eur: {toEur?.Title} | {toEur?.Subtitle}";
            var toBtc = palette.TestQuery("100 eur to btc").FirstOrDefault(h => h.Kind == Kind.Convert);
            if (toBtc?.Title != "0.002 BTC" || toBtc.Action != "copy:0.002 BTC") return $"100 eur to btc: {toBtc?.Title} {toBtc?.Action}";
            // Off again: the rates go.
            crypto.Configure(false, r => got = r);
            palette.SetCryptoRates(got!);
            if (crypto.IsOn || got!.Count != 0 || palette.TestQuery("1 btc to eur").Any(h => h.Kind == Kind.Convert && h.Title.Contains("EUR", StringComparison.Ordinal) && h.Subtitle.Contains("BTC", StringComparison.Ordinal))) return "still converting when off";
            Notes["cryptoRates"] = "against crypto_mock.py: one request, cached, 1 btc and 100 eur to btc";
            return null;
        }
        finally
        {
            crypto.Dispose();
            CryptoRates.BaseUrl = baseUrl;
            palette.SetCryptoRates(new());
            try { File.Delete(cache); } catch (IOException) { }
            StopMock(mock);
        }
    }

    private static string? ExtensionToolsCheck()
    {
        if (!ExtensionTools.Mentions("ask @bp-fixture now", "bp-fixture") || !ExtensionTools.Mentions("@BP-Fixture", "bp-fixture") || ExtensionTools.Mentions("@bp-fixture-extra", "bp-fixture")
            || ExtensionTools.Mentions("me@bp-fixture.dev", "bp-fixture")) return "mentions";
        if (ExtensionTesting.InstallFixture() is not { } fixture) return "the fixture isn't installed";
        var tools = ExtensionTools.Of(fixture);
        if (tools.Count != 1 || tools[0].Name != "echo" || tools[0].Input["required"]?[0]?.ToString() != "text" || tools[0].Input["properties"]?["text"]?["description"]?.ToString() != "The text to echo") return "declared tools: " + string.Join(",", tools.Select(t => t.Name));
        var asked = new List<ChatMessage> { new("user", "@bp-fixture find hi") };
        var plain = new List<ChatMessage> { new("user", "find hi") };
        var policy = ManagedOverlay.Current;
        var before = Settings.Data.Clone();
        var effects = new List<string>();
        try
        {
            if (ExtensionTools.For(asked, new SettingsData()).Count != 0) return "offered while not allowed (the default)";
            var allowed = new SettingsData { ExtensionAiTools = new() { "bp-fixture" } };
            if (ExtensionTools.For(plain, allowed).Count != 0) return "offered without a mention";
            var offered = ExtensionTools.For(asked, allowed);
            if (offered.SingleOrDefault() is not { } tool || tool.Qualified != "bp-fixture__echo" || !ExtensionTools.Owns(tool) || AiLocalTools.Owns(tool)) return "offered: " + string.Join(",", offered.Select(t => t.Qualified));
            ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["ExtensionsEnabled"] = false }));
            if (ExtensionTools.For(asked, allowed).Count != 0) return "offered with extensions off by policy";
            ManagedOverlay.Current = policy;

            // A call, in the fixture's own sandboxed host: its preference, its clipboard (recorded), a string, an object, an error.
            var next = Settings.Data.Clone();
            next.ExtensionAiTools = new() { "bp-fixture" };
            Settings.Update(next);
            ExtensionTools.TestSideEffects = (m, p) => effects.Add(m + " " + p.ToJsonString());
            (string Text, bool IsError) Call(JsonObject args)
            {
                var task = ExtensionTools.CallAsync(tool, args);
                return Pump(task, TimeSpan.FromSeconds(45)) ? task.Result : ("timed out", true);
            }
            var said = Call(new JsonObject { ["text"] = "hi" });
            if (said != ("echo Hello: hi", false)) return $"call: {said}";
            if (!effects.Any(e => e.Contains("Hello: hi", StringComparison.Ordinal))) return "no clipboard write recorded: " + string.Join(" | ", effects);
            var json = Call(new JsonObject { ["text"] = "x", ["asObject"] = true });
            if (json.IsError || !json.Text.Contains("\"echoed\":\"Hello: x\"", StringComparison.Ordinal)) return $"object: {json}";
            var failed = Call(new JsonObject { ["text"] = "x", ["fail"] = true });
            if (failed != ("asked to fail", true)) return $"error: {failed}";
            return ExtensionToolsAgainstMock();
        }
        finally
        {
            ManagedOverlay.Current = policy;
            ExtensionTools.TestSideEffects = null;
            Settings.Update(before);
        }
    }

    private static string? ExtensionToolsAgainstMock()
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        try
        {
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.McpConfirm = true;
            next.McpAlwaysAllow = new();
            next.ExtensionAiTools = new() { "bp-fixture" };
            Settings.Update(next);
            var timeout = TimeSpan.FromSeconds(60);
            // Asked first, like an MCP tool: allowed, it runs and the answer has its result.
            var chat = new AiChat();
            var run = chat.Send("@bp-fixture find BP-EXT-MARK", () => { });
            if (!PumpUntil(() => chat.PendingApproval != null, timeout) || chat.PendingApproval!.Title != "bp-fixture · echo") return "no approval: " + chat.PendingApproval?.Title;
            chat.AnswerApproval(true);
            if (!Pump(run, timeout)) return "timed out";
            if (!chat.LastAnswer.Contains("🔧 bp-fixture · echo ✓", StringComparison.Ordinal) || !chat.LastAnswer.Contains("tool said: echo Hello: BP-EXT-MARK", StringComparison.Ordinal)) return "answer: " + chat.LastAnswer;
            // Denied: nothing runs.
            var denied = new AiChat();
            run = denied.Send("@bp-fixture find BP-EXT-NO", () => { });
            if (!PumpUntil(() => denied.PendingApproval != null, timeout)) return "no second approval";
            denied.AnswerApproval(false);
            if (!Pump(run, timeout) || !denied.LastAnswer.Contains("— declined", StringComparison.Ordinal) || denied.LastAnswer.Contains("echo Hello", StringComparison.Ordinal)) return "denied: " + denied.LastAnswer;
            Notes["extensionTools"] = "bp-fixture's echo tool through the tool loop in its sandboxed host";
            return null;
        }
        finally
        {
            Settings.Update(before);
            StopMock(mock);
        }
    }

    private static string? ScheduledPromptsCheck()
    {
        // When: once, hourly, daily; a new or edited prompt never runs for a time already past; a missed run within a day once.
        var t0 = new DateTime(2026, 10, 15, 9, 0, 0);
        var daily = new ScheduledPrompt { Prompt = "x", Repeat = "daily", Start = t0 };
        var hourly = new ScheduledPrompt { Prompt = "x", Repeat = "hourly", Start = t0.AddMinutes(5) };
        var once = new ScheduledPrompt { Prompt = "x", Repeat = "once", Start = t0 };
        if (ScheduledPrompts.LastDue(daily, t0.AddMinutes(-1)) != null || ScheduledPrompts.LastDue(daily, t0.AddDays(2).AddHours(3)) != t0.AddDays(2)) return "daily LastDue";
        if (ScheduledPrompts.NextDue(daily, t0.AddDays(2).AddHours(3)) != t0.AddDays(3) || ScheduledPrompts.NextDue(daily, t0.AddDays(-1)) != t0) return "daily NextDue";
        if (ScheduledPrompts.LastDue(hourly, t0.AddHours(3)) != t0.AddHours(2).AddMinutes(5) || ScheduledPrompts.NextDue(hourly, t0.AddHours(3)) != t0.AddHours(3).AddMinutes(5)) return "hourly";
        if (ScheduledPrompts.LastDue(once, t0.AddDays(5)) != t0 || ScheduledPrompts.NextDue(once, t0.AddMinutes(1)) != null) return "once";
        if (new ScheduledPrompt { Repeat = "weekly" }.Repeat != "daily") return "an unknown repeat";
        var fresh = ScheduledPrompts.Decide(daily, null, t0.AddHours(5));
        if (fresh.Run || fresh.Mark != t0) return "a new prompt ran for a past time";
        var shape = "daily|" + t0.ToString("s", System.Globalization.CultureInfo.InvariantCulture);
        var seen = new ScheduledPrompts.Record { Shape = shape, Due = t0 };
        if (ScheduledPrompts.Decide(daily, seen, t0.AddHours(5)) != (false, null)) return "ran twice for one time";
        if (ScheduledPrompts.Decide(daily, seen, t0.AddDays(1).AddHours(5)) != (true, t0.AddDays(1))) return "a missed run within the day";
        if (ScheduledPrompts.Decide(daily, seen, t0.AddDays(3).AddHours(1)) != (true, t0.AddDays(3))) return "only the latest missed run";
        // Once, set for later: runs when due, or on start within a day; two days late, it's skipped.
        var waiting = new ScheduledPrompts.Record { Shape = "once|" + t0.ToString("s", System.Globalization.CultureInfo.InvariantCulture) };
        if (ScheduledPrompts.Decide(once, waiting, t0.AddMinutes(-5)) != (false, null) || ScheduledPrompts.Decide(once, waiting, t0.AddHours(20)) != (true, t0)) return "once when due";
        if (ScheduledPrompts.Decide(once, waiting, t0.AddDays(2)) != (false, t0)) return "a run missed more than a day ago";
        if (ScheduledPrompts.Decide(new ScheduledPrompt { Prompt = "x", Repeat = "daily", Start = t0.AddHours(1) }, seen, t0.AddHours(5)).Run) return "an edited prompt ran at once";
        return ScheduledPromptsAgainstMock();
    }

    private static string? ScheduledPromptsAgainstMock()
    {
        var before = Settings.Data.Clone();
        var policy = ManagedOverlay.Current;
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        // None set: no timer.
        ScheduledPrompts.Configure(new SettingsData(), dispatcher);
        if (ScheduledPrompts.IsArmed) return "a timer with no prompts";
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        Guid? chatId = null;
        try
        {
            var start = DateTime.Today.AddHours(6);
            var p = new ScheduledPrompt { Name = "BP-SCHED brief", Prompt = "BP-SCHED-MARK tip for {date format=\"yyyy\"}", Repeat = "daily", Start = start };
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.AiChatHistory = true;
            next.ScheduledPrompts = new() { p };
            Settings.Update(next);
            ScheduledPrompts.Configure(Settings.Data, dispatcher);
            if (!ScheduledPrompts.IsArmed) return "no timer with a prompt on";
            var key = p.Id.ToString().ToUpperInvariant();
            // First seen: counted from now, nothing asked.
            ScheduledPrompts.Tick(start.AddHours(1));
            if (ScheduledPrompts.Load().GetValueOrDefault(key) is not { Due: { } baseline } || baseline != start || ScheduledPrompts.Load()[key].Chat != null) return "first look";
            // A day later (as if the app had been off): it runs once, into its own chat.
            ScheduledPrompts.Tick(start.AddDays(1).AddHours(2));
            if (!PumpUntil(() => ScheduledPrompts.Load().GetValueOrDefault(key)?.Chat != null, TimeSpan.FromSeconds(30))) return "no run: " + ScheduledPrompts.Load().GetValueOrDefault(key)?.Result;
            chatId = ScheduledPrompts.Load()[key].Chat;
            var file = ChatStore.Shared.Load(chatId!.Value);
            if (file == null || file.Chat.Title != "BP-SCHED brief" || file.Messages.Count != 2 || file.Messages[0].Content != $"BP-SCHED-MARK tip for {DateTime.Now.Year}"
                || !file.Messages[1].Content.Contains("BP-SCHED-MARK", StringComparison.Ordinal) || file.Messages[1].Content.Contains("tools=clipboard", StringComparison.Ordinal)) return "the chat: " + string.Join(" | ", file?.Messages.Select(m => m.Content) ?? Array.Empty<string>());
            // The same due time again: nothing. The next day: added to the same chat.
            ScheduledPrompts.Tick(start.AddDays(1).AddHours(3));
            ScheduledPrompts.Tick(start.AddDays(2).AddMinutes(1));
            if (!PumpUntil(() => ChatStore.Shared.Load(chatId.Value)?.Messages.Count == 4, TimeSpan.FromSeconds(30))) return "the second run: " + ChatStore.Shared.Load(chatId.Value)?.Messages.Count;
            // A managed policy that turns AI off: skipped, said why, nothing asked.
            ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AIEnabled"] = false }));
            ScheduledPrompts.Tick(start.AddDays(3).AddMinutes(1));
            Pump(Task.Delay(500), TimeSpan.FromSeconds(2));
            if (ChatStore.Shared.Load(chatId.Value)?.Messages.Count != 4 || !ScheduledPrompts.Load()[key].Result.StartsWith("Skipped", StringComparison.Ordinal)) return "ran under a policy with AI off: " + ScheduledPrompts.Load()[key].Result;
            ManagedOverlay.Current = policy;
            // Saving chats off: skipped too.
            next = Settings.Data.Clone();
            next.AiChatHistory = false;
            Settings.Update(next);
            if (ScheduledPrompts.WhyNot(Settings.Data) is not { } why || !why.Contains("Keep chat history is off", StringComparison.Ordinal)) return "chat history off";
            // Switched off: the timer goes.
            next = Settings.Data.Clone();
            next.ScheduledPrompts[0].Enabled = false;
            Settings.Update(next);
            ScheduledPrompts.Configure(Settings.Data, dispatcher);
            return ScheduledPrompts.IsArmed ? "a timer with every prompt off" : null;
        }
        finally
        {
            ManagedOverlay.Current = policy;
            if (chatId is { } id) ChatStore.Shared.DeletePermanently(id);
            Settings.Update(before);
            ScheduledPrompts.Configure(Settings.Data, dispatcher);
            StopMock(mock);
        }
    }

    private static string? BuiltInAgentsCheck(PaletteWindow palette)
    {
        var mine = new AiAgent { Name = "writer", Instructions = "Mine." };
        var on = new SettingsData { AiProvider = "ollama", Agents = new() { new AiAgent { Name = "Helper" } } };
        if (string.Join(",", AiAgents.All(on).Select(a => a.Name)) != "Helper,Writer,Coder,Researcher") return "listed: " + string.Join(",", AiAgents.All(on).Select(a => a.Name));
        if (AiAgents.All(new SettingsData { AiProvider = "none" }).Any() || AiAgents.All(new SettingsData { AiProvider = "ollama", ShowBuiltInAgents = false }).Any()) return "shown with AI off or switched off";
        var withMine = new SettingsData { AiProvider = "ollama", Agents = new() { mine } };
        if (string.Join(",", AiAgents.All(withMine).Select(a => a.Name)) != "writer,Coder,Researcher") return "a same-named agent of yours wins";
        // Their scope: Writer no MCP and @snippets/@clipboard; Researcher @files/@quicklinks and high reasoning.
        var writer = BuiltInAgents.Presets.First(a => a.Name == "Writer");
        var researcher = BuiltInAgents.Presets.First(a => a.Name == "Researcher");
        if (AgentSettings.For(writer, on).McpScope is not { Count: 0 } || AgentSettings.Reasoning(researcher, on) != "high") return "options";
        var plain = new List<ChatMessage> { new("user", "hello") };
        var s = new SettingsData { ClipboardHistory = true };
        if (string.Join(",", AiLocalTools.For(plain, s, writer).Select(t => t.Qualified)) != "clipboard__search,snippets__search") return "writer tools: " + string.Join(",", AiLocalTools.For(plain, s, writer).Select(t => t.Qualified));
        if (AiLocalTools.For(plain, new SettingsData { ClipboardHistory = false }, writer).Any(t => t.Server == "clipboard")) return "the clipboard tool with clipboard history off";
        if (AiLocalTools.For(plain, s, new AiAgent { Name = "Plain" }).Count != 0) return "an agent of yours with no tools";
        // Edit a Copy: a new agent of yours with the options; the built-in untouched; a taken name numbered; nothing replaced.
        var edit = withMine.Clone();
        var copy = BuiltInAgents.AddCopy(edit, writer.Id);
        if (copy.Id == writer.Id || copy.Name != "Writer 2" || edit.Agents.Count != 2 || edit.Agents[0].Instructions != "Mine.") return $"copy: {copy.Name} {edit.Agents.Count}";
        var copied = AgentSettings.For(copy, edit);
        if (copied.McpScope is not { Count: 0 } || copied.BuiltInTools is not { Count: 2 } || copy.Instructions != writer.Instructions) return "the copy's options";
        copied.BuiltInTools.Clear(); // editing the copy's options never reaches the preset
        if (BuiltInAgents.OptionsFor(writer.Id)!.BuiltInTools is not { Count: 2 }) return "the preset changed";
        if (AiAgents.Find(edit, writer.Id.ToString().ToUpperInvariant()) != writer) return "a saved chat with a hidden built-in";
        if (JsonSerializer.Serialize(edit, Settings.Json).Contains("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0101", StringComparison.Ordinal)) return "a built-in written to settings";
        return BuiltInAgentsAgainstMock(palette);
    }

    private static string? BuiltInAgentsAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        try
        {
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.ClipboardHistory = true;
            next.McpConfirm = false;
            next.WindowsAiTools = new();
            next.ShowBuiltInAgents = true;
            Settings.Update(next);
            palette.ReloadIndexes();
            if (!PumpUntil(() => palette.TestQuery("researcher").Any(h => h.Title == "Researcher" && h.Subtitle == "AI Agent"), TimeSpan.FromSeconds(10))) return "no Researcher in root search";
            var chat = new AiChat { Agent = BuiltInAgents.Presets.First(a => a.Name == "Writer") };
            if (!Pump(chat.Send("hello", () => { }), TimeSpan.FromSeconds(40))) return "timed out";
            if (!chat.LastAnswer.Contains("tools=clipboard__search,snippets__search", StringComparison.Ordinal)) return "the Writer's tools on the wire: " + chat.LastAnswer;
            return null;
        }
        finally
        {
            Settings.Update(before);
            palette.ReloadIndexes();
            StopMock(mock);
        }
    }

    private static string? PreferTabCheck()
    {
        if (ExistingTab.Key("https://www.Example.com/bp-test/") != "example.com/bp-test" || ExistingTab.Key("http://example.com/bp-test#top") != "example.com/bp-test"
            || ExistingTab.Key("https://example.com/a?q=1") == ExistingTab.Key("https://example.com/a?q=2") || ExistingTab.Key("localhost:3000") != null
            || ExistingTab.Key("http://localhost:3000/x") != "localhost:3000/x" || ExistingTab.Key("mailto:a@b.c") != null) return "Key";
        ExtensionBrowser.ResetFake();
        var world = ExtensionBrowser.Fake!;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        IntPtr? Found(string url, string? openWith = null) => ExistingTab.Find(world, url, openWith, deadline)?.Handle;
        if (Found("https://example.com/bp-test/") != 201) return "the front Edge window: " + Found("https://example.com/bp-test/");
        if (Found("https://github.com/kobe") != 204) return "a window behind, by its address bar";
        if (Found("http://localhost:3000/x") != 301) return "Chrome on localhost";
        if (Found("https://secret.example.com/") != null || Found("https://other.example.com/") != null || Found("https://incognito.example.com/") != null) return "a private window was matched";
        if (Found("https://example.com/elsewhere") != null) return "a page no window shows";
        if (Found("https://example.com/bp-test", @"C:\Program Files\Google\Chrome\Application\chrome.exe") != null) return "Open with Chrome matched Edge";
        if (Found("https://github.com/kobe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe") != 204) return "Open with Edge";
        // Whether it applies: the setting, a web link, the default or a supported browser.
        var on = new SettingsData { QuicklinkPreferExistingTab = true };
        var web = new Quicklink { Name = "W", Url = "https://example.com/{argument}" };
        if (ExistingTab.Applies(web, "https://example.com/x", new SettingsData()) || !ExistingTab.Applies(web, "https://example.com/x", on)) return "the setting";
        if (ExistingTab.Applies(new Quicklink { Url = @"C:\Projects" }, @"C:\Projects", on) || ExistingTab.Applies(new Quicklink { Url = "notion://x" }, "notion://x", on)) return "a folder or an app link";
        if (ExistingTab.Applies(new Quicklink { Url = "https://a.example", OpenWith = @"C:\Tools\curl.exe" }, "https://a.example", on)) return "Open with a program that isn't a browser";
        // The whole path: found → that window (in a test run, only noted), not found → opened; slow browsers → opened.
        ExistingTab.LastFocused = IntPtr.Zero;
        bool opened = false;
        ExistingTab.FocusOrOpen("https://example.com/bp-test", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
        if (!PumpUntil(() => ExistingTab.LastFocused != IntPtr.Zero || opened, TimeSpan.FromSeconds(5)) || opened || ExistingTab.LastFocused != 201) return "focus: " + ExistingTab.LastFocused;
        ExistingTab.FocusOrOpen("https://example.com/nowhere", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
        if (!PumpUntil(() => opened, TimeSpan.FromSeconds(5))) return "not found: not opened";
        var limit = ExistingTab.Limit;
        try
        {
            world.Delay = 400;
            ExistingTab.Limit = TimeSpan.FromMilliseconds(300);
            opened = false;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ExistingTab.FocusOrOpen("https://github.com/kobe", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
            if (!PumpUntil(() => opened, TimeSpan.FromSeconds(5)) || watch.ElapsedMilliseconds > 2000) return $"a slow browser: opened {opened} after {watch.ElapsedMilliseconds} ms";
        }
        finally { ExistingTab.Limit = limit; ExtensionBrowser.ResetFake(); }
        return null;
    }

    private static string? RecordHotkeyCheck(PaletteWindow palette)
    {
        var before = Settings.Data.Clone();
        try
        {
            if (!palette.TestActions("notepad").Contains("Record Hotkey…")) return "no Record Hotkey… on Notepad";
            var hit = palette.TestQuery("notepad").First();
            var next = Settings.Data.Clone();
            next.Hotkey = "Ctrl+Space";
            next.CommandHotkeys = new() { ["cmd:caffeinate"] = "RightAlt+K" };
            Settings.Update(next);
            string? TitleOf(string a) => a == "cmd:caffeinate" ? "Caffeinate" : null;
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "Alt+K", TitleOf) != "Alt+K is Caffeinate's hotkey") return "an overlap: " + PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "Alt+K", TitleOf);
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, "cmd:caffeinate", "Alt+K", TitleOf) != null) return "its own keys";
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "", TitleOf) != null) return "removing";

            palette.TestStartRecording(hit.Action, hit.Title);
            if (palette.TestMode != "prompt" || palette.TestHits.FirstOrDefault()?.Title != $"Hotkey for {hit.Title}") return "not recording: " + palette.TestMode;
            var (row, still) = palette.TestRecordChord("Ctrl+Space");
            if (!still || !row.Contains("Ctrl+Space is Open BetterPalette's hotkey", StringComparison.Ordinal)) return "the palette's hotkey: " + row;
            if (Settings.Data.CommandHotkeys.ContainsKey(hit.Action)) return "saved despite the clash";
            (row, still) = palette.TestRecordChord("Ctrl+Alt+Shift+F11");
            if (still || Settings.Data.CommandHotkeys.GetValueOrDefault(hit.Action) != "Ctrl+Alt+Shift+F11" || palette.TestMode != "root") return $"saved: {Settings.Data.CommandHotkeys.GetValueOrDefault(hit.Action)} {palette.TestMode}";
            if (!palette.TestActions("notepad").Contains("Change Hotkey (Ctrl+Alt+Shift+F11)…")) return "Change Hotkey: " + string.Join(", ", palette.TestActions("notepad"));
            palette.TestStartRecording(hit.Action, hit.Title);
            palette.TestRecordChord("");
            if (Settings.Data.CommandHotkeys.ContainsKey(hit.Action)) return "not removed";
            palette.TestStartRecording(hit.Action, hit.Title);
            palette.TestStopRecording();
            return palette.TestMode == "root" ? null : "Esc: " + palette.TestMode;
        }
        finally
        {
            palette.TestStopRecording();
            Settings.Update(before);
        }
    }
}
