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

    /// <summary>A server's custom instructions (McpExtras.cs), under its fields on the MCP card.</summary>
    private UIElement[] McpInstructionsField(McpServerConfig server)
    {
        var key = server.Id.ToString().ToUpperInvariant();
        return new UIElement[]
        {
            Caption("Instructions for the AI when this server's tools are offered (optional)"),
            Box(McpInstructions.For(server.Id, Settings.Data), t => Change(n => { if (t.Trim().Length == 0) n.WindowsMcpInstructions.Remove(key); else n.WindowsMcpInstructions[key] = t.Trim(); }), multiline: true),
        };
    }

    /// <summary>"Add from catalog…": a menu of the built-in catalog's servers; one click adds it, pre-filled and off.</summary>
    private Button McpCatalogButton()
    {
        Button? button = null;
        button = Plain("Add from catalog…", () =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var entry in McpCatalog.Entries)
            {
                var e = entry;
                var item = new MenuItem { Header = $"{e.Name}  ·  {(e.IsRemote ? "remote" : e.Command)}", ToolTip = e.Description };
                item.Click += (_, _) => AddFromCatalog(e);
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "The catalog is missing (data\\mcp-catalog.json)", IsEnabled = false });
            menu.IsOpen = true;
        });
        return button;
    }

    internal McpServerConfig AddFromCatalog(McpCatalogEntry e, bool tell = true)
    {
        var config = McpCatalog.ToConfig(e, Settings.Data.McpServers);
        ChangeAndRebuild(n => n.McpServers.Add(config));
        if (tell && !Settings.IsTestRun)
            MessageBox.Show(this, $"Added {config.Name}, switched off. {e.Setup}\nThen switch it on and press Connect.", "BetterPalette", MessageBoxButton.OK, MessageBoxImage.Information);
        return config;
    }

    /// <summary>Built-in AI tools (AiLocalTools.cs): @clipboard and @files, or always on.</summary>
    private IEnumerable<SettingsCard> BuiltInToolCards(SettingsData s)
    {
        bool clipOk = AiLocalTools.ClipboardAllowed(s);
        var clip = Switch(s.WindowsAiTools.Contains(AiLocalTools.Clipboard), on => Change(n => { n.WindowsAiTools.Remove(AiLocalTools.Clipboard); if (on) n.WindowsAiTools.Add(AiLocalTools.Clipboard); }));
        clip.IsEnabled = clipOk;
        yield return Card("Clipboard history tool (@clipboard)", "",
            clipOk ? "Lets the AI search what you copied. Type @clipboard in a question to offer it to that chat, or switch it on for every chat. Items from password managers and ignored apps are never given. Each call asks first when “Ask before each tool call” is on."
                   : "Clipboard history is off" + (ManagedPolicy.Current.ClipboardHistoryEnabled == false ? " (" + ManagedPolicy.Note + ")" : "") + ", so the AI can't search it.",
            "clipboard tool @clipboard ai extension built-in search copied", clip);
        yield return Card("File search tool (@files)", "",
            "Lets the AI find files through Windows Search (names, or contents). Type @files in a question to offer it to that chat, or switch it on for every chat. It sees paths, sizes and dates, not the files' contents.",
            "files tool @files ai extension built-in search windows search",
            Switch(s.WindowsAiTools.Contains(AiLocalTools.Files), on => Change(n => { n.WindowsAiTools.Remove(AiLocalTools.Files); if (on) n.WindowsAiTools.Add(AiLocalTools.Files); })));
        yield return Card("Search snippets tool (@snippets)", "",
            "Lets the AI search your snippets: names, keywords, tags and their text as saved (placeholders aren't filled in). Type @snippets in a question to offer it to that chat, or switch it on for every chat.",
            "snippets tool @snippets ai extension built-in search text",
            Switch(s.WindowsAiTools.Contains(AiLocalTools.Snippets), on => Change(n => { n.WindowsAiTools.Remove(AiLocalTools.Snippets); if (on) n.WindowsAiTools.Add(AiLocalTools.Snippets); })));
        yield return Card("Search quicklinks tool (@quicklinks)", "",
            "Lets the AI search your quicklinks: names, keywords, tags and links. Type @quicklinks in a question to offer it to that chat, or switch it on for every chat.",
            "quicklinks tool @quicklinks ai extension built-in search links bookmarks",
            Switch(s.WindowsAiTools.Contains(AiLocalTools.Quicklinks), on => Change(n => { n.WindowsAiTools.Remove(AiLocalTools.Quicklinks); if (on) n.WindowsAiTools.Add(AiLocalTools.Quicklinks); })));
    }
}
