// Settings → AI → Agents, Windows first (AgentExtras.cs): under each agent, its reasoning effort and which MCP tools it
// may call: every server's (the default), or chosen servers with all their tools or some of them. A server's single
// tools are listed once it has run (Connect on its card, or "List tools" here); until then it's all or nothing.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private UIElement AgentOptionsFields(AiAgent a, SettingsData s)
    {
        var id = a.Id;
        var o = AgentSettings.For(a, s);
        void Edit(Action<AgentOptions> f, bool rebuild = false)
        {
            if (rebuild) ChangeAndRebuild(n => AgentSettings.Edit(n, id, f)); else Change(n => AgentSettings.Edit(n, id, f));
        }
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        var effort = new ComboBox { MinWidth = 170, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Used when the chat hasn't picked one (Ctrl+K → Reasoning Effort…)" };
        foreach (var e in AiTuning.Efforts) effort.Items.Add(new ComboBoxItem { Content = "Reasoning: " + AiTuning.EffortLabel(e), Tag = e });
        effort.SelectedItem = effort.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == AiTuning.Normalize(o.Reasoning, AiTuning.Efforts));
        effort.SelectionChanged += (_, _) => { if (effort.SelectedItem is ComboBoxItem { Tag: string v }) Edit(x => x.Reasoning = v); };
        panel.Children.Add(effort);

        // Built-in tools offered in every chat with it, as if @-mentioned (AgentOptions.BuiltInTools; the built-in agents' copies have some).
        var builtIn = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        builtIn.Children.Add(new TextBlock { Text = "Always offered:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Style = (Style)FindResource("Caption") });
        foreach (var tool in new[] { AiLocalTools.Clipboard, AiLocalTools.Files, AiLocalTools.Snippets, AiLocalTools.Quicklinks })
        {
            var box = new CheckBox { Content = "@" + tool, IsChecked = o.BuiltInTools?.Contains(tool) == true, Margin = new Thickness(0, 2, 14, 2) };
            box.Click += (_, _) => Edit(x =>
            {
                var names = x.BuiltInTools ?? new List<string>();
                names.Remove(tool);
                if (box.IsChecked == true) names.Add(tool);
                x.BuiltInTools = names.Count == 0 ? null : names;
            });
            builtIn.Children.Add(box);
        }
        panel.Children.Add(builtIn);

        // MCP scope: all, or chosen servers and tools.
        var only = new CheckBox { Content = $"Only some MCP tools ({AgentSettings.Describe(o)})", IsChecked = o.McpScope != null, Margin = new Thickness(0, 8, 0, 2), IsEnabled = a.UseMcp };
        only.Click += (_, _) => Edit(x => x.McpScope = only.IsChecked == true ? new Dictionary<string, List<string>>() : null, rebuild: true);
        panel.Children.Add(only);
        if (o.McpScope is not { } scope || !a.UseMcp) return panel;
        if (s.McpServers.Count == 0) { panel.Children.Add(Caption("No MCP servers yet (below).")); return panel; }
        foreach (var server in s.McpServers)
        {
            var key = AgentSettings.Key(server.Id);
            var chosen = scope.GetValueOrDefault(key) ?? new List<string>();
            bool all = chosen.Contains(AgentSettings.AllTools);
            var whole = new CheckBox { Content = $"{server.Name}: all its tools", IsChecked = all, Margin = new Thickness(20, 4, 0, 0) };
            whole.Click += (_, _) => Edit(x =>
            {
                x.McpScope ??= new();
                if (whole.IsChecked == true) x.McpScope[key] = new() { AgentSettings.AllTools }; else x.McpScope.Remove(key);
            }, rebuild: true);
            panel.Children.Add(whole);
            var known = McpHub.Shared.Status(server).Tools;
            if (all) continue;
            if (known.Count == 0)
            {
                var list = Plain("List tools", async () => { await McpHub.Shared.ToolsAsync(server); BuildAiSections(); });
                list.HorizontalAlignment = HorizontalAlignment.Left;
                list.Margin = new Thickness(40, 2, 0, 0);
                panel.Children.Add(Horizontal(list, new TextBlock { Text = chosen.Count > 0 ? $"  {chosen.Count} chosen: " + string.Join(", ", chosen) : "  to pick single tools", VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Caption") }));
                continue;
            }
            var tools = new WrapPanel { Margin = new Thickness(40, 2, 0, 0) };
            foreach (var tool in known)
            {
                var name = tool.Name;
                var box = new CheckBox { Content = name, IsChecked = chosen.Contains(name), Margin = new Thickness(0, 2, 14, 2), ToolTip = tool.Description };
                box.Click += (_, _) => Edit(x =>
                {
                    x.McpScope ??= new();
                    var names = x.McpScope.GetValueOrDefault(key) ?? new List<string>();
                    names.Remove(name);
                    if (box.IsChecked == true) names.Add(name);
                    if (names.Count == 0) x.McpScope.Remove(key); else x.McpScope[key] = names;
                });
                tools.Children.Add(box);
            }
            panel.Children.Add(tools);
        }
        return panel;
    }
}
