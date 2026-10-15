// Self-test checks for the built-in AI tools (AiLocalTools.cs): offered only when @-mentioned or switched on, the
// clipboard tool never returns password-manager or ignored-app items and isn't offered with clipboard history off
// (by the user or a managed policy), the approval prompt applies, and the tool loop against
// scripts/fixtures/ai_chat_mock.py (127.0.0.1). Windows Search is stubbed for @files.

using System.Text.Json.Nodes;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AiToolChecks(Action<string, Func<string?>> Check)
    {
        Check("ai tools: @clipboard and @files offered when mentioned or on, clipboard policy, password managers never returned", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), $"bp-ai-tools-{Environment.ProcessId}");
            var before = ManagedOverlay.Current;
            try
            {
                var history = new ClipboardHistory(dir);
                history.Insert(ClipKind.Text, "the wifi password is in the drawer", null, "Notepad");
                history.Insert(ClipKind.Text, "password: hunter2-secret", null, "KeePassXC");
                history.Insert(ClipKind.Text, "password from my own ignored app", null, "MyVault");
                history.Insert(ClipKind.Link, "https://example.com/tickets", null, "msedge");
                var s = new SettingsData { ClipboardHistory = true, ClipboardIgnoredApps = new() { "MyVault" } };
                var (found, err) = AiLocalTools.SearchClipboard("password", 10, history, s);
                if (err || !found.Contains("in the drawer", StringComparison.Ordinal) || found.Contains("hunter2", StringComparison.Ordinal) || found.Contains("ignored app", StringComparison.Ordinal)) return "search: " + found;
                var (latest, _) = AiLocalTools.SearchClipboard("", 10, history, s);
                if (!latest.Contains("- link, copied ", StringComparison.Ordinal) || latest.Contains("hunter2", StringComparison.Ordinal) || !latest.Contains("from msedge", StringComparison.Ordinal)) return "latest: " + latest;
                if (AiLocalTools.SearchClipboard("zebra", 10, history, s).Text != "Nothing in the clipboard history matches “zebra”.") return "no match";
                // Offered only when mentioned, or switched on; clipboard only with history on.
                var plain = new List<ChatMessage> { new("user", "what did I copy?") };
                var asked = new List<ChatMessage> { new("user", "use @Clipboard and @files please") };
                if (AiLocalTools.For(plain, s).Count != 0) return "offered without a mention";
                if (string.Join(",", AiLocalTools.For(asked, s).Select(t => t.Qualified)) != "clipboard__search,files__search") return "mentioned: " + string.Join(",", AiLocalTools.For(asked, s).Select(t => t.Qualified));
                if (AiLocalTools.For(plain, new SettingsData { ClipboardHistory = true, WindowsAiTools = new() { "files" } }).SingleOrDefault()?.Qualified != "files__search") return "switched on";
                var off = new SettingsData { ClipboardHistory = false };
                if (AiLocalTools.For(asked, off).Any(t => t.Name == "search" && t.Server == "clipboard") || !AiLocalTools.SearchClipboard("", 5, history, off).IsError) return "clipboard history off";
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["ClipboardHistoryEnabled"] = false }));
                if (AiLocalTools.For(asked, s).Any(t => t.Server == "clipboard")) return "a policy with clipboard history off";
                ManagedOverlay.Current = before;
                // The files tool's answer: paths with size and date, capped.
                var described = AiLocalTools.Describe("report", Enumerable.Range(0, 25).Select(i => $"C:\\nowhere\\report {i}.docx").ToList());
                if (!described.StartsWith("- C:\\nowhere\\report 0.docx", StringComparison.Ordinal) || !described.EndsWith("… and 5 more", StringComparison.Ordinal)) return "files: " + described;
                if (!AiLocalTools.Owns(AiLocalTools.ClipboardTool) || AiLocalTools.Owns(new McpTool(Guid.NewGuid(), "x", "y", "", new JsonObject()))) return "owns";
                return null;
            }
            finally
            {
                ManagedOverlay.Current = before;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        });

        Check("ai tools: @snippets and @quicklinks search names, keywords, tags and text, capped; offered when mentioned or on", () =>
        {
            var snippets = new List<Snippet>
            {
                new() { Name = "Email signature", Keyword = ";sig", Text = "Best,\nTaha\n{date}", Tags = new() { "work" } },
                new() { Name = "Address", Keyword = ";addr", Text = "12 Example Street" },
                new() { Name = "Pinned long one", Text = new string('x', 5_000), Pinned = true },
            };
            var (sig, err) = AiLocalTools.SearchSnippets("signature", 10, snippets);
            if (err || sig != "- “Email signature” (keyword ;sig) #work:\nBest,\nTaha\n{date}") return "snippets: " + sig;
            if (AiLocalTools.SearchSnippets("work taha", 10, snippets).Text != sig) return "every word, across fields";
            var all = AiLocalTools.SearchSnippets("", 10, snippets).Text;
            if (!all.StartsWith("- “Pinned long one”:\n", StringComparison.Ordinal) || !all.Contains(new string('x', 2_000) + "…", StringComparison.Ordinal) || all.Contains(new string('x', 2_001), StringComparison.Ordinal)) return "pinned first and capped";
            if (AiLocalTools.SearchSnippets("zebra", 10, snippets).Text != "No snippet matches “zebra”." || AiLocalTools.SearchSnippets("", 10, Array.Empty<Snippet>()).Text != "There are no snippets.") return "none";
            var many = Enumerable.Range(0, 30).Select(i => new Snippet { Name = $"Many {i}", Text = new string('y', 1_900) }).ToList();
            if (AiLocalTools.SearchSnippets("many", 20, many).Text.Length > 20_000) return "the result isn't capped";
            var links = new List<Quicklink>
            {
                new() { Name = "Jira ticket", Url = "https://jira.example.com/browse/{argument}", Keyword = "jira", Tags = new() { "work" } },
                new() { Name = "Downloads", Url = @"%USERPROFILE%\Downloads" },
            };
            var (jira, jerr) = AiLocalTools.SearchQuicklinks("ticket", 10, links);
            if (jerr || jira != "- “Jira ticket” (keyword jira) #work: https://jira.example.com/browse/{argument}") return "quicklinks: " + jira;
            if (AiLocalTools.SearchQuicklinks("", 1, links).Text != jira || !AiLocalTools.SearchQuicklinks("downloads", 10, links).Text.EndsWith(@"%USERPROFILE%\Downloads", StringComparison.Ordinal)) return "limit or link";
            if (AiLocalTools.SearchQuicklinks("zebra", 10, links).Text != "No quicklink matches “zebra”.") return "no quicklink";
            var s = new SettingsData();
            if (AiLocalTools.For(new List<ChatMessage> { new("user", "what's my signature?") }, s).Count != 0) return "offered without a mention";
            if (string.Join(",", AiLocalTools.For(new List<ChatMessage> { new("user", "@snippets and @QuickLinks") }, s).Select(t => t.Qualified)) != "snippets__search,quicklinks__search") return "mentioned";
            if (AiLocalTools.For(new List<ChatMessage> { new("user", "hi") }, new SettingsData { WindowsAiTools = new() { "quicklinks" } }).SingleOrDefault()?.Qualified != "quicklinks__search") return "switched on";
            if (!AiLocalTools.Owns(AiLocalTools.SnippetsTool) || !AiLocalTools.Owns(AiLocalTools.QuicklinksTool)) return "owns";
            return null;
        });

        Check("ai tools: the tool loop with @clipboard, @files, @snippets and @quicklinks, approval, nothing without a mention (against the mock)", () => AiToolsAgainstMock());
    }

    private static string? AiToolsAgainstMock()
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var timeout = TimeSpan.FromSeconds(40);
        var history = ClipboardHistory.Shared;
        Snippet? added = null;
        try
        {
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.ClipboardHistory = true;
            next.McpConfirm = false;
            next.WindowsAiTools = new();
            Settings.Update(next);
            history.Insert(ClipKind.Text, "BP-CLIP-MARK flight AB123 on Friday", null, "Notepad");
            history.Insert(ClipKind.Text, "BP-CLIP-SECRET vault code", null, "1Password");

            var chat = new AiChat();
            if (!Pump(chat.Send("@clipboard find BP-CLIP please", () => { }), timeout)) return "clipboard tool loop timed out";
            if (!chat.LastAnswer.Contains("🔧 clipboard · search ✓", StringComparison.Ordinal) || !chat.LastAnswer.Contains("BP-CLIP-MARK flight AB123", StringComparison.Ordinal) || chat.LastAnswer.Contains("BP-CLIP-SECRET", StringComparison.Ordinal)) return "clipboard tool: " + chat.LastAnswer;

            AiLocalTools.TestFileSearch = (q, contents) => q == "budget" && !contents ? new List<string> { @"C:\nowhere\Budget 2026.xlsx" } : new List<string>();
            var files = new AiChat();
            if (!Pump(files.Send("@files find budget", () => { }), timeout)) return "files tool loop timed out";
            if (!files.LastAnswer.Contains("🔧 files · search ✓", StringComparison.Ordinal) || !files.LastAnswer.Contains(@"tool said: - C:\nowhere\Budget 2026.xlsx", StringComparison.Ordinal)) return "files tool: " + files.LastAnswer;

            // @snippets and @quicklinks: the user's own, through the same loop.
            added = SnippetStore.Shared.Add("BP-SNIP-MARK greeting", "Hello from the snippet tool", ";bpsnip");
            var snip = new AiChat();
            if (!Pump(snip.Send("@snippets find BP-SNIP-MARK", () => { }), timeout)) return "snippets tool loop timed out";
            if (!snip.LastAnswer.Contains("🔧 snippets · search ✓", StringComparison.Ordinal) || !snip.LastAnswer.Contains("tool said: - “BP-SNIP-MARK greeting” (keyword ;bpsnip):\nHello from the snippet tool", StringComparison.Ordinal)) return "snippets tool: " + snip.LastAnswer;
            next = Settings.Data.Clone();
            next.Quicklinks.Add(new Quicklink { Name = "BP-LINK-MARK wiki", Url = "https://wiki.example.com/{argument}", Keyword = "bpwiki" });
            Settings.Update(next);
            var link = new AiChat();
            if (!Pump(link.Send("@quicklinks find BP-LINK-MARK", () => { }), timeout)) return "quicklinks tool loop timed out";
            if (!link.LastAnswer.Contains("🔧 quicklinks · search ✓", StringComparison.Ordinal) || !link.LastAnswer.Contains("tool said: - “BP-LINK-MARK wiki” (keyword bpwiki): https://wiki.example.com/{argument}", StringComparison.Ordinal)) return "quicklinks tool: " + link.LastAnswer;

            // No mention: no tools at all (a plain stream).
            var none = new AiChat();
            if (!Pump(none.Send("find BP-CLIP please", () => { }), timeout) || !none.LastAnswer.Contains("tools=-", StringComparison.Ordinal)) return "offered without a mention: " + none.LastAnswer;
            // An extension's AI.ask (Plain) never gets them, even when mentioned.
            var ext = new AiChat { Plain = true };
            if (!Pump(ext.Send("@clipboard find BP-CLIP", () => { }), timeout) || !ext.LastAnswer.Contains("tools=-", StringComparison.Ordinal)) return "plain chat got tools: " + ext.LastAnswer;

            // Ask before each tool call: the approval prompt names the tool; denied, nothing is read.
            next = Settings.Data.Clone();
            next.McpConfirm = true;
            Settings.Update(next);
            var ask = new AiChat();
            var run = ask.Send("@clipboard find BP-CLIP", () => { });
            if (!PumpUntil(() => ask.PendingApproval != null, timeout) || ask.PendingApproval!.Title != "clipboard · search") return "no approval: " + ask.PendingApproval?.Title;
            ask.AnswerApproval(false);
            if (!Pump(run, timeout) || !ask.LastAnswer.Contains("— declined", StringComparison.Ordinal) || ask.LastAnswer.Contains("BP-CLIP-MARK", StringComparison.Ordinal)) return "denied: " + ask.LastAnswer;
            Notes["aiTools"] = "@clipboard and @files through the tool loop; password manager item withheld";
            return null;
        }
        finally
        {
            AiLocalTools.TestFileSearch = null;
            if (added != null) SnippetStore.Shared.Remove(added.Id);
            foreach (var i in history.Items("BP-CLIP-")) history.Delete(i.Id);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
