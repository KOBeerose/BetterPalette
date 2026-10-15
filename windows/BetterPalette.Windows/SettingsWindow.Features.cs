// Settings cards for the features of 2026-10-14 (keys next to each feature), built in code with the existing card
// helpers so the XAML stays as it was:
//   Quicklinks: Prefer existing tab (ExistingTab.cs);
//   AI → Agents: the built-in agents (BuiltInAgents.cs).

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? preferTabBox;

    /// <summary>Once, from the constructor.</summary>
    private void BuildFeatureCards()
    {
        bool was = loading;
        loading = true;
        preferTabBox = Switch((d, on) => d.QuicklinkPreferExistingTab = on);
        PageQuicklinks.Children.Add(new SettingsCard
        {
            Header = "Prefer an open tab", Icon = "", Keywords = "prefer existing tab switch browser window already open quicklink reuse",
            Description = "Opening a web quicklink first looks for a browser window already showing that page (Edge, Chrome, Brave, Vivaldi, Arc or Firefox) and brings it to the front instead of opening a new tab. Only the tab each window shows counts, private windows are never read, and if none matches within a moment the link opens as usual.",
            Content = preferTabBox,
        });
        RefreshFeatureCards();
        Settings.Changed += OnSettingsChangedFeatures;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedFeatures;
        loading = was;
    }

    /// <summary>Settings → AI → Agents: the built-in agents (BuiltInAgents.cs), shown or not, each with Edit a Copy.</summary>
    private SettingsCard BuiltInAgentsCard(SettingsData s)
    {
        var list = new StackPanel();
        foreach (var preset in BuiltInAgents.Presets)
        {
            var id = preset.Id;
            var o = AgentSettings.For(preset, s);
            var tools = (o.BuiltInTools ?? new()).Select(t => "@" + t).Concat(preset.UseMcp ? new[] { "MCP tools" } : Array.Empty<string>()).Concat(preset.UseSkills ? new[] { "skills" } : Array.Empty<string>());
            var mine = BuiltInAgents.CopyOf(preset, s);
            var about = $"Uses {string.Join(", ", tools)}" + (o.Reasoning.Length > 0 ? $" · reasoning {AiTuning.EffortLabel(o.Reasoning).ToLowerInvariant()}" : "")
                        + (mine != null ? $" · your agent “{mine.Name}” is used instead" : "");
            var name = new TextBlock { Text = preset.Name, Style = (Style)FindResource("Body"), FontWeight = System.Windows.FontWeights.SemiBold };
            var fields = Vertical(name, Caption(about), Caption(preset.Instructions));
            var copy = Plain("Edit a Copy", () => ChangeAndRebuild(n => BuiltInAgents.AddCopy(n, id)));
            copy.ToolTip = "Adds an agent of yours with these instructions and tools, listed instead of this one";
            copy.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            list.Children.Add(Row(fields, copy));
        }
        return Card("Built-in agents", "",
            "Writer, Coder and Researcher are listed with your agents while AI is set up: in root search, Ctrl+G in a chat and the chat window. They can't be changed; Edit a Copy makes one of your own, which is then listed instead. Your agents are never changed.",
            "built-in agents preset writer coder researcher copy",
            Switch(s.ShowBuiltInAgents, on => ChangeAndRebuild(n => n.ShowBuiltInAgents = on)),
            list);
    }

    private void OnSettingsChangedFeatures(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshFeatureCards);

    private void RefreshFeatureCards()
    {
        if (preferTabBox == null) return;
        bool was = loading;
        loading = true;
        preferTabBox.IsChecked = Settings.Data.QuicklinkPreferExistingTab;
        loading = was;
    }
}
