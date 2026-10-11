// Settings → AI → AI Commands, Windows first (AiCommandExtras.cs): under each command, Quick Fix in place and its
// creativity and reasoning; below the list, "Show what changed".

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    /// <summary>One command's Quick Fix switch and its creativity and reasoning boxes.</summary>
    private UIElement AiCommandOptionsRow(AiCommand c, SettingsData s)
    {
        var id = c.Id;
        var o = AiCommandSettings.For(c, s);
        void Edit(Action<AiCommandOptions> f) => Change(n => AiCommandSettings.Edit(n, id, f));
        ComboBox Choice(string[] values, Func<string, string> label, string current, string tip, Action<string> pick)
        {
            var box = new ComboBox { MinWidth = 150, Margin = new Thickness(16, 0, 0, 0), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            foreach (var v in values) box.Items.Add(new ComboBoxItem { Content = label(v), Tag = v });
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == current);
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: string v }) pick(v); };
            return box;
        }
        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        row.Children.Add(new TextBlock { Text = "Quick Fix in place", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Style = (Style)FindResource("Body"),
                                         ToolTip = "Replaces the selection in the app you're in without opening the palette (Ctrl+Z there undoes it)" });
        row.Children.Add(Switch(o.InPlace, on => Edit(x => x.InPlace = on)));
        row.Children.Add(Choice(AiTuning.Creativities, v => "Creativity: " + AiTuning.CreativityLabel(v), o.Creativity, "Creativity (temperature), sent only where the provider takes it", v => Edit(x => x.Creativity = v)));
        row.Children.Add(Choice(AiTuning.Efforts, v => "Reasoning: " + AiTuning.EffortLabel(v), o.Reasoning, "Reasoning effort: OpenAI-compatible reasoning_effort, Anthropic thinking; not Ollama", v => Edit(x => x.Reasoning = v)));
        return row;
    }

    private SettingsCard ShowChangesCard(SettingsData s) => Card("Show what changed", "\uE70F",
        "An AI command's answer marks the words it removed and added compared with your selection. Ctrl+Shift+H in the answer switches it.",
        "ai commands diff changes highlight what changed compare", Switch(s.WindowsAiShowChanges, on => Change(n => n.WindowsAiShowChanges = on)));
}
