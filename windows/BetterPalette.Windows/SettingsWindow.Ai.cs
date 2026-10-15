// Settings → AI, below the provider: AI Commands, Agents, Personalization (About you, memory), Skills and MCP
// servers, as on the Mac's AI page (macos/Sources/SettingsWindow.swift: AIPage, AgentRow, PersonalizationSection,
// SkillsSection, MCPServerRow). Built in code into the page's AiSections panel, with the same cards, rows and
// styles as the XAML pages. Text boxes commit when they lose the focus; adding or removing rebuilds the section.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BetterPalette;

public partial class SettingsWindow
{
    private bool aiWired;

    // ---- Small builders, in the XAML pages' styles ------------------------------------------------------

    private TextBlock GroupHeader(string text) => new() { Text = text, Style = (Style)FindResource("GroupHeader") };

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Caption") };

    private static SettingsCard Card(string header, string icon, string description, string keywords, object? content = null, object? body = null) =>
        new() { Header = header, Icon = icon, Description = description, Keywords = keywords, Content = content, Body = body };

    private Button Accent(string text, Action click)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("AccentButton"), MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    private static Button Plain(string text, Action click)
    {
        var b = new Button { Content = text, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    private Button Glyph(string glyph, string tip, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)FindResource("IconButton"), VerticalAlignment = VerticalAlignment.Top };
        b.Click += (_, _) => click();
        return b;
    }

    private CheckBox Switch(bool on, Action<bool> changed)
    {
        var box = new CheckBox { IsChecked = on, Style = (Style)FindResource("ToggleSwitch") };
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private static TextBox Box(string text, Action<string> commit, bool multiline = false, bool mono = false)
    {
        var box = new TextBox { Text = text, Margin = new Thickness(0, 2, 0, 6) };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MinHeight = 60;
            box.MaxHeight = 160;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        if (mono) { box.FontFamily = new FontFamily("Cascadia Mono, Consolas"); box.FontSize = 13; }
        box.LostFocus += (_, _) => commit(box.Text);
        return box;
    }

    private Border Row(UIElement content, UIElement? right = null)
    {
        var dock = new DockPanel();
        if (right != null) { DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right); }
        dock.Children.Add(content);
        return new Border { Style = (Style)FindResource("ListRow"), Child = dock, Padding = new Thickness(0, 8, 0, 8) };
    }

    private static StackPanel Horizontal(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    private static StackPanel Vertical(params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    // ---- The sections ---------------------------------------------------------------------------------

    /// <summary>The AI sections, built the first time they're needed (the AI page, a search over every card).</summary>
    internal void EnsureAiSections()
    {
        if (!aiWired) BuildAiSections();
    }

    /// <summary>(Re)builds every AI section from the current settings, keeping the scroll position.</summary>
    internal void BuildAiSections()
    {
        if (!aiWired)
        {
            aiWired = true;
            Action reload = () => Dispatcher.BeginInvoke(BuildAiSections);
            AiMemory.Shared.Changed += reload;
            Closed += (_, _) => AiMemory.Shared.Changed -= reload;
        }
        var s = Settings.Data;
        AiSections.Children.Clear();
        AiSections.Children.Add(GroupHeader("Models and chats"));
        foreach (var card in ModelCards(s)) AiSections.Children.Add(card); // SettingsWindow.AiModels.cs
        foreach (var card in OllamaCards(s)) AiSections.Children.Add(card); // Ollama's models: pull, delete (SettingsWindow.Ops.cs)
        foreach (var card in FeatureModelCards(s)) AiSections.Children.Add(card); // SettingsWindow.AiChat.cs
        AiSections.Children.Add(GroupHeader("AI Commands on selected text"));
        AiSections.Children.Add(AiCommandsCard(s));
        AiSections.Children.Add(ShowChangesCard(s)); // SettingsWindow.AiCommands.cs
        AiSections.Children.Add(GroupHeader("Agents"));
        AiSections.Children.Add(AgentsCard(s));
        AiSections.Children.Add(BuiltInAgentsCard(s)); // Writer, Coder, Researcher (SettingsWindow.Features.cs)
        AiSections.Children.Add(GroupHeader("Scheduled prompts"));
        AiSections.Children.Add(ScheduledPromptsCard(s)); // SettingsWindow.Features.cs
        AiSections.Children.Add(GroupHeader("Projects"));
        AiSections.Children.Add(ProjectsCard(s)); // SettingsWindow.Projects.cs
        AiSections.Children.Add(GroupHeader("Personalization"));
        foreach (var card in PersonalizationCards(s)) AiSections.Children.Add(card);
        AiSections.Children.Add(GroupHeader("Skills"));
        foreach (var card in SkillCards(s)) AiSections.Children.Add(card);
        AiSections.Children.Add(GroupHeader("Built-in tools"));
        foreach (var card in BuiltInToolCards(s)) AiSections.Children.Add(card); // SettingsWindow.AiChat.cs
        AiSections.Children.Add(ExtensionToolsCard(s)); // extensions' AI tools (SettingsWindow.Features.cs)
        AiSections.Children.Add(GroupHeader("MCP servers (tools for Ask AI)"));
        foreach (var card in McpCards(s)) AiSections.Children.Add(card);
    }

    private void ChangeAndRebuild(Action<SettingsData> edit)
    {
        Change(edit);
        BuildAiSections();
    }

    private SettingsCard AiCommandsCard(SettingsData s)
    {
        var list = new StackPanel();
        foreach (var c in s.AiCommands)
        {
            var id = c.Id;
            void Edit(Action<AiCommand> f) => Change(n => { if (n.AiCommands.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var icon = new TextBlock { Text = AiCatalog.Glyph(c.Symbol), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16, Margin = new Thickness(0, 8, 14, 0),
                                       VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush"); // follows a light/dark switch (a fixed brush went white on white)
            DockPanel.SetDock(icon, Dock.Left);
            var model = Box(c.Model, t => Edit(x => x.Model = t.Trim()));
            model.Width = 260;
            model.HorizontalAlignment = HorizontalAlignment.Left;
            model.IsEnabled = !ManagedPolicy.Current.LocksAiModel;
            var fields = Vertical(Box(c.Name, t => Edit(x => x.Name = t.Trim())), Box(c.Prompt, t => Edit(x => x.Prompt = t.Trim()), multiline: true),
                                  Caption($"Model (empty: {AiModels.DefaultModel(s)}; model@Name for another provider)"), model,
                                  AiCommandOptionsRow(c, s)); // Quick Fix, creativity, reasoning (SettingsWindow.AiCommands.cs)
            var content = new DockPanel();
            content.Children.Add(icon);
            content.Children.Add(fields);
            list.Children.Add(Row(content, Glyph("\uE74D", "Delete", () => ChangeAndRebuild(n => n.AiCommands.RemoveAll(x => x.Id == id)))));
        }
        if (s.AiCommands.Count == 0) list.Children.Add(Caption("No AI commands. Add one, or restore the defaults."));
        return Card("AI Commands", "\uE8BD",
            "Select text in any app, open the palette and type the command's name. The answer streams in; Shift+↵ replaces your selection with it. With Quick Fix in place, the answer replaces the selection straight away, without the palette. The selection goes after the instruction, or where {selection} is. {argument name=tone} asks you first; {clipboard} and {date} work too. “Create AI Command” in the palette adds one.",
            "ai commands selection selected text rewrite fix grammar spelling summarize explain translate prompt instruction quick fix in place creativity reasoning",
            Horizontal(Plain("Restore defaults", () => ChangeAndRebuild(n => n.AiCommands = AiCommand.Defaults())),
                       Accent("Add command", () => ChangeAndRebuild(n => n.AiCommands.Add(new AiCommand { Name = "New AI Command", Prompt = "Rewrite the text below…" })))),
            list);
    }

    private SettingsCard AgentsCard(SettingsData s)
    {
        var list = new StackPanel();
        var defaultModel = s.AiModel.Trim().Length > 0 ? s.AiModel.Trim() : AiProviders.DefaultModel(s.AiProvider);
        foreach (var a in s.Agents)
        {
            var id = a.Id;
            void Edit(Action<AiAgent> f) => Change(n => { if (n.Agents.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var fields = Vertical(
                Caption("Name"), Box(a.Name, t => Edit(x => x.Name = t.Trim())),
                Caption($"Model (empty: {(defaultModel.Length > 0 ? defaultModel : "the provider's")})"), Box(a.Model, t => Edit(x => x.Model = t.Trim())),
                Caption("Instructions"), Box(a.Instructions, t => Edit(x => x.Instructions = t.Trim()), multiline: true),
                Horizontal(new TextBlock { Text = "Can load skills", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Style = (Style)FindResource("Body") },
                           Switch(a.UseSkills, on => Edit(x => x.UseSkills = on)),
                           new TextBlock { Text = "Can use MCP tools", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32, 0, 12, 0), Style = (Style)FindResource("Body") },
                           Switch(a.UseMcp, on => Edit(x => x.UseMcp = on))),
                AgentOptionsFields(a, s)); // reasoning and MCP scope (SettingsWindow.Agents.cs)
            list.Children.Add(Row(fields, Glyph("\uE74D", "Delete", () => ChangeAndRebuild(n => n.Agents.RemoveAll(x => x.Id == id)))));
        }
        if (s.Agents.Count == 0) list.Children.Add(Caption("No agents yet."));
        return Card("Agents", "\uE77B",
            "Each agent is a command: type its name, or give it an alias or hotkey in Commands & Hotkeys. It keeps its own instructions and can use a different model.",
            "agent agents assistant persona instructions model custom",
            Accent("Add agent", () => ChangeAndRebuild(n => n.Agents.Add(new AiAgent { Name = "New Agent", Instructions = "You help me with …. Keep answers short and practical." }))),
            list);
    }

    private IEnumerable<SettingsCard> PersonalizationCards(SettingsData s)
    {
        yield return Card("About you", "\uE77B",
            "Goes to your AI provider with each chat (\"I'm a data engineer in Toronto; answer briefly, metric units…\").",
            "profile about you personalization context",
            body: Box(s.AiProfile, t => Change(n => n.AiProfile = t), multiline: true));
        var facts = AiMemory.Shared.Facts;
        var list = new StackPanel();
        if (s.AiMemory)
        {
            foreach (var f in Enumerable.Reverse(facts))
            {
                var id = f.Id;
                list.Children.Add(Row(new TextBlock { Text = f.Text, Style = (Style)FindResource("Body"), VerticalAlignment = VerticalAlignment.Center },
                                      Glyph("\uE74D", "Forget", () => AiMemory.Shared.Remove(id))));
            }
            if (facts.Count == 0) list.Children.Add(Caption("Nothing remembered yet. Say “remember that …” in Ask AI."));
            else list.Children.Add(Horizontal(Plain("Forget everything", () =>
            {
                if (MessageBox.Show(this, "Forget everything the AI remembered?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK) AiMemory.Shared.Clear();
            })));
        }
        var memory = Switch(s.AiMemory, on => ChangeAndRebuild(n => n.AiMemory = on));
        memory.IsEnabled = !ManagedPolicy.Current.LocksAiMemory; // the managed AIMemory (Managed.cs)
        yield return Card("Let AI remember things you tell it", "\uE82D",
            "Facts stay in ai-memory.json on this PC (your account only, never in settings backups) and go to your provider with each chat. Needs Anthropic, an OpenAI-compatible provider or Ollama."
            + (ManagedPolicy.Current.AiMemory is { } forced ? $"\n{ManagedPolicy.Note}: memory is {(forced ? "always on" : "off")}." : ""),
            "memory remember facts forget",
            memory,
            s.AiMemory ? list : null);
    }

    private IEnumerable<SettingsCard> SkillCards(SettingsData s)
    {
        var folders = new StackPanel();
        foreach (var folder in s.SkillFolders)
        {
            var f = folder;
            var path = Skills.Expand(f);
            bool exists = Directory.Exists(path);
            var label = Vertical(new TextBlock { Text = f, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Style = (Style)FindResource("Body") },
                                 Caption(exists ? path : "not found: " + path));
            var buttons = Horizontal(Glyph("\uE838", "Show in Explorer", () => { if (Directory.Exists(path)) OpenFolder(path); }),
                                     Glyph("\uE74D", "Remove folder", () => ChangeAndRebuild(n => n.SkillFolders.Remove(f))));
            folders.Children.Add(Row(label, buttons));
        }
        yield return Card("Skill folders", "\uE8B7",
            "Folders holding a folder per skill, each with a SKILL.md (front matter: name, description). ~ is your user folder, so the Mac's folders work here too.",
            "skills folders skill.md claude agents raycast",
            Accent("Add folder", () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Add a skill folder" };
                if (dialog.ShowDialog(this) != true) return;
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var chosen = dialog.FolderName.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + dialog.FolderName[home.Length..].Replace('\\', '/') : dialog.FolderName;
                ChangeAndRebuild(n => { if (!n.SkillFolders.Contains(chosen)) n.SkillFolders.Add(chosen); });
            }),
            folders);

        var skills = Skills.Scan(s.SkillFolders);
        var list = new StackPanel();
        foreach (var skill in skills)
        {
            var name = skill.Name;
            var file = skill.Path;
            var text = Vertical(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Style = (Style)FindResource("Body") }, Caption(skill.Description));
            var right = Horizontal(Glyph("\uE8A5", "Open SKILL.md", () => OpenWith(file)),
                                   Switch(!s.DisabledSkills.Contains(name), on => Change(n => { n.DisabledSkills.Remove(name); if (!on) n.DisabledSkills.Add(name); })));
            right.VerticalAlignment = VerticalAlignment.Top;
            list.Children.Add(Row(text, right));
        }
        if (skills.Count == 0) list.Children.Add(Caption("No skills found yet. Put a folder with a SKILL.md in one of the folders above."));
        yield return Card("Skills", "\uE82D",
            "Ask AI sees each skill's name and description and loads the full SKILL.md only when a task needs it (Anthropic, OpenAI-compatible, Ollama). Switch one off to hide it.",
            "skills available load skill.md", body: list);
    }

    private IEnumerable<SettingsCard> McpCards(SettingsData s)
    {
        var list = new StackPanel();
        foreach (var server in s.McpServers)
        {
            var id = server.Id;
            void Edit(Action<McpServerConfig> f) => Change(n => { if (n.McpServers.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var status = Caption(McpStatus(server));
            var env = new PasswordBox { Width = 320, Password = string.Join(" ", server.Env().OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}")), Margin = new Thickness(0, 2, 0, 6) };
            var fields = Vertical(
                Horizontal(Switch(server.Enabled, on => Edit(x => x.Enabled = on)),
                           new TextBlock { Text = server.Name + (server.IsRemote ? "  ·  remote" : ""), FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Body") }),
                status,
                Caption("Name"), Box(server.Name, t => Edit(x => x.Name = t.Trim())));
            if (server.IsRemote)
            {
                foreach (var field in RemoteMcpFields(server, Edit, status)) fields.Children.Add(field); // SettingsWindow.AiModels.cs
            }
            else
            {
                foreach (var field in new UIElement[]
                {
                    Caption("Command (npx, uvx, node, python, C:\\path\\server.exe)"), Box(server.Command, t => Edit(x => x.Command = t.Trim()), mono: true),
                    Caption("Arguments (\"quotes\" around one with spaces)"), Box(JoinArgs(server.Args), t => Edit(x => x.Args = SplitArgs(t)), mono: true),
                    Caption("Environment (KEY=value KEY2=value), kept in secrets.dat"),
                    Horizontal(env, Plain("Save", () =>
                    {
                        server.SetEnv(ParseEnv(env.Password));
                        McpHub.Shared.Stop(id); // the next start gets the new environment
                        status.Text = McpStatus(server) + " · environment saved";
                    })),
                }) fields.Children.Add(field);
            }
            foreach (var field in McpInstructionsField(server)) fields.Children.Add(field); // SettingsWindow.AiChat.cs
            var buttons = Vertical(
                Glyph("\uE768", server.IsRemote ? "Connect: reach it and list its tools" : "Connect: start it and list its tools", async () =>
                {
                    var current = Settings.Data.McpServers.FirstOrDefault(x => x.Id == id) ?? server;
                    status.Text = current.IsRemote ? "Connecting…" : "Starting…";
                    await McpHub.Shared.ToolsAsync(current);
                    status.Text = McpStatus(current);
                }),
                Glyph("\uE71A", "Stop: end it now; Ask AI won't start it again until Restart or Connect", () =>
                {
                    McpHub.Shared.StopByHand(id);
                    status.Text = McpStatus(Settings.Data.McpServers.FirstOrDefault(x => x.Id == id) ?? server);
                }),
                Glyph("\uE72C", server.IsRemote ? "Restart: close the connection and connect again" : "Restart: end the process and start it again", async () =>
                {
                    var current = Settings.Data.McpServers.FirstOrDefault(x => x.Id == id) ?? server;
                    status.Text = "Restarting…";
                    await McpHub.Shared.RestartAsync(current);
                    status.Text = McpStatus(current);
                }),
                Glyph("\uE74D", "Delete", () =>
                {
                    McpHub.Shared.Stop(id);
                    McpOAuth.Forget(id); // its tokens and client
                    server.SetHeaders(new Dictionary<string, string>());
                    server.SetEnv(new Dictionary<string, string>());
                    ChangeAndRebuild(n => n.McpServers.RemoveAll(x => x.Id == id));
                }));
            list.Children.Add(Row(fields, buttons));
        }
        if (s.McpServers.Count == 0) list.Children.Add(Caption("No servers yet. Add one, or import the ones Claude Desktop uses."));
        var more = Horizontal(McpCatalogButton(), // SettingsWindow.AiChat.cs
                              Plain("Add remote server", () => ChangeAndRebuild(n => n.McpServers.Add(new McpServerConfig { Name = "remote", Url = "https://", Enabled = false }))),
                              Plain("Import from Claude Desktop", ImportClaudeDesktop));
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.Margin = new Thickness(0, 0, 0, 4);
        yield return Card("MCP servers", "\uE703",
            "Local (stdio) servers, started the first time Ask AI needs them; they run as you, like in Claude Desktop, with no window. Remote servers are a URL (streamable HTTP, or the older HTTP+SSE) with your own headers, or an OAuth sign-in when the server asks for one. Works with Anthropic, OpenAI-compatible providers and Ollama. Environment values and headers stay in secrets.dat (DPAPI), never in settings. Connect shows a server's status and its tools.",
            "mcp model context protocol tools servers claude desktop npx uvx import remote http sse url headers oauth sign in out login",
            Accent("Add server", () => ChangeAndRebuild(n => n.McpServers.Add(new McpServerConfig { Name = "server", Command = "npx", Args = new() { "-y", "@modelcontextprotocol/server-everything" }, Enabled = false }))),
            Vertical(more, list)); // three buttons beside the description would squeeze it into a column
        yield return Card("Ask before each tool call", "\uE8D7",
            "In the chat: ↵ allows, Ctrl+↵ always allows that tool, Esc denies.",
            "mcp confirm approve allow tool call",
            Switch(s.McpConfirm, on => Change(n => n.McpConfirm = on)));
        if (s.McpAlwaysAllow.Count > 0)
        {
            yield return Card($"Always allowed: {s.McpAlwaysAllow.Count} tool{(s.McpAlwaysAllow.Count == 1 ? "" : "s")}", "\uE73E",
                string.Join(", ", s.McpAlwaysAllow), "mcp always allow reset tools",
                Plain("Reset", () => ChangeAndRebuild(n => n.McpAlwaysAllow = new())));
        }
    }

    internal static string McpStatus(McpServerConfig server)
    {
        var (running, tools, error) = McpHub.Shared.Status(server);
        if (running)
        {
            // The status line, then a line per tool with what it says it does.
            var head = server.IsRemote ? $"Connected · {McpHub.Shared.Transport(server)}{McpOAuth.StatusSuffix(server)}" : "Running";
            return $"{head} · {tools.Count} tool{(tools.Count == 1 ? "" : "s")}"
                + string.Concat(tools.Take(40).Select(t => $"\n• {t.Name}{(t.Description.Trim().Length == 0 ? "" : ": " + OneLine(t.Description, 90))}"))
                + (tools.Count > 40 ? $"\n… and {tools.Count - 40} more" : "");
        }
        if (McpHub.Shared.IsStopped(server.Id)) return "Stopped · Ask AI won't start it until you press Restart or Connect";
        if (error != null) return "⚠ " + error;
        if (!server.Enabled) return "Off";
        return server.IsRemote ? "Connects when Ask AI needs it (Connect to try it now)" : "Starts when Ask AI needs it (Connect to try it now)";
    }

    private static string OneLine(string text, int max)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > max ? line[..(max - 1)] + "…" : line;
    }

    private void ImportClaudeDesktop()
    {
        var existing = Settings.Data.McpServers.Select(x => x.Name).ToHashSet();
        var found = McpHub.ImportFromClaudeDesktop().Where(f => !existing.Contains(f.Config.Name)).ToList();
        foreach (var (config, env) in found) config.SetEnv(env);
        if (found.Count > 0) ChangeAndRebuild(n => n.McpServers.AddRange(found.Select(f => f.Config)));
        MessageBox.Show(this, found.Count == 0 ? "Nothing new in Claude Desktop's config (%APPDATA%\\Claude\\claude_desktop_config.json)." : $"Imported {found.Count} server{(found.Count == 1 ? "" : "s")}.",
            "BetterPalette", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>"-y \"C:\\My Files\\x\"" → ["-y", "C:\My Files\x"]: whitespace separates, double quotes group.</summary>
    internal static List<string> SplitArgs(string text)
    {
        var output = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in text)
        {
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any) output.Add(current.ToString());
                current.Clear();
                any = false;
                continue;
            }
            current.Append(c);
            any = true;
        }
        if (any) output.Add(current.ToString());
        return output;
    }

    internal static string JoinArgs(IEnumerable<string> args) => string.Join(" ", args.Select(a => a.Length == 0 || a.Any(char.IsWhiteSpace) ? $"\"{a}\"" : a));

    /// <summary>The Mac's environment field: "KEY=value KEY2=value".</summary>
    internal static Dictionary<string, string> ParseEnv(string text)
    {
        var env = new Dictionary<string, string>();
        foreach (var pair in SplitArgs(text))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0) env[pair[..eq]] = pair[(eq + 1)..];
        }
        return env;
    }

    /// <summary>--snapshot-settings: the AI sections at full height (settings-ai-sections.png), below the page's first screen.</summary>
    private void SnapshotAiSections(string dir)
    {
        if (Settings.IsTestRun)
        {
            // Made-up rows in the test run's own settings, so the provider, remote-server and command layouts show.
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiModels = new() { "gpt-4o", "o3-mini" };
            next.ExtraProviders = new() { new AiProviderConfig { Name = "Local", Provider = "ollama", Models = new() { "llama3.2", "qwen2.5-coder" } } };
            next.AiCommands = next.AiCommands.Take(2).ToList();
            next.AiCommands[1].Model = "llama3.2@Local";
            next.McpServers = new()
            {
                new McpServerConfig { Name = "docs", Url = "https://mcp.example.com/mcp", Enabled = true },
                new McpServerConfig { Name = "files", Command = "npx", Args = new() { "-y", "@modelcontextprotocol/server-filesystem", "C:\\Notes" }, Enabled = false },
            };
            Settings.Update(next);
            BuildAiSections();
            UpdateLayout();
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        double w = AiSections.ActualWidth, h = AiSections.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(AiSections), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, "settings-ai-sections.png"));
        encoder.Save(file);
    }

    private static void OpenWith(string file)
    {
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true })?.Dispose(); }
    }
}
