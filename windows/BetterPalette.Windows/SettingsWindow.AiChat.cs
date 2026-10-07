// Settings → AI, chat depth (Windows first): the default model of each AI feature (Quick AI, AI Chat, AI Commands,
// Translator). Each box takes a model reference (a model of the provider above, or "model@Provider name"); empty is
// the provider's model. A managed policy that pins the model greys them out.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private IEnumerable<SettingsCard> FeatureModelCards(SettingsData s)
    {
        var policy = ManagedPolicy.Current;
        var list = new StackPanel();
        var choices = AiModels.Choices(s).Where(c => !c.IsDefault).Select(c => c.Reference).ToList();
        foreach (var (id, label, help) in AiFeatures.All)
        {
            var feature = id;
            var box = new ComboBox { IsEditable = true, Width = 260, Margin = new Thickness(0, 2, 0, 6), IsEnabled = !policy.LocksAiModel, ToolTip = "Empty: " + AiModels.DefaultModel(s) };
            box.Items.Add("");
            foreach (var c in choices) box.Items.Add(c);
            box.Text = AiFeatures.ModelFor(feature, s);
            void Commit()
            {
                var value = (box.Text ?? "").Trim();
                if (value == AiFeatures.ModelFor(feature, Settings.Data)) return;
                Change(n => { if (value.Length == 0) n.WindowsAiFeatureModels.Remove(feature); else n.WindowsAiFeatureModels[feature] = value; });
            }
            box.LostFocus += (_, _) => Commit();
            box.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Commit);
            list.Children.Add(Row(Vertical(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Style = (Style)FindResource("Body") }, Caption(help)), box));
        }
        yield return Card("Default models", "",
            policy.LocksAiModel ? ManagedPolicy.Note : $"The model each feature starts with (empty: {AiModels.DefaultModel(s)}). A chat's own pick (Ctrl+M), an agent's or an AI command's model still wins.",
            "default model per feature quick ai chat window commands translator", body: list);
    }
}
