// Settings cards for the features of 2026-10-14 (keys next to each feature), built in code with the existing card
// helpers so the XAML stays as it was:
//   Quicklinks: Prefer existing tab (ExistingTab.cs);
//   AI → Agents: the built-in agents (BuiltInAgents.cs);
//   AI → Scheduled prompts (ScheduledPrompts.cs).

using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? preferTabBox, cryptoBox, stocksBox;

    /// <summary>Once, from the constructor.</summary>
    private void BuildFeatureCards()
    {
        bool was = loading;
        loading = true;
        preferTabBox = Switch((d, on) => d.QuicklinkPreferExistingTab = on);
        PageQuicklinks.Children.Add(new TextBlock { Text = "Opening links" }.Styled("GroupHeader")); // its own group, not part of the list's card
        PageQuicklinks.Children.Add(new SettingsCard
        {
            Header = "Prefer an open tab", Icon = "\uE774", Keywords = "prefer existing tab switch browser window already open quicklink reuse",
            Description = "Opening a web quicklink first looks for a browser window already showing that page (Edge, Chrome, Brave, Vivaldi, Arc or Firefox) and brings it to the front instead of opening a new tab. Only the tab each window shows counts, private windows are never read, and if none matches within a moment the link opens as usual.",
            Content = preferTabBox,
        });
        cryptoBox = Switch((d, on) => d.CryptoPrices = on);
        var crypto = new SettingsCard
        {
            Header = "Crypto prices in the calculator", Icon = "\uE8C7", Keywords = "crypto bitcoin btc ethereum eth solana prices rates calculator currency convert coingecko",
            Description = $"\"0.5 btc to usd\", \"100 eur in eth\": {string.Join(", ", CryptoRates.Coins.Select(c => c.Ticker))}. Prices come from CoinGecko's free public API (api.coingecko.com, no account): BetterPalette asks for these coins' euro prices at most once an hour while this is on, and keeps the last ones for offline use. Off, nothing is asked.",
            Content = cryptoBox,
        };
        stocksBox = Switch((d, on) => d.StockQuotes = on);
        var stocks = new SettingsCard
        {
            Header = "Stock quotes", Icon = "", Keywords = "stocks stock shares ticker cashtag market price chart quote yahoo finance nasdaq nyse",
            Description = "\"$nvda\" or \"stock nvidia\" opens a stock's chart, and \"nvidia stock\" shows its price on top of the results. Prices come from Yahoo Finance's public pages (no account): only the name or ticker you type is sent, nothing else, and answers stay in memory for a few minutes. Off, nothing is asked.",
            Content = stocksBox,
        };
        int at = CardOf(CurrencyBox) is { } currency ? PageGeneral.Children.IndexOf(currency) + 1 : PageGeneral.Children.Count;
        PageGeneral.Children.Insert(at, crypto);
        PageGeneral.Children.Insert(at + 1, stocks);
        BuildThemeCards(); // Palette → Appearance: theme and accent (SettingsWindow.Themes.cs)
        BuildLayoutCard(); // Window commands → App layouts (SettingsWindow.Layouts.cs)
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

    /// <summary>Settings → AI → Scheduled prompts (ScheduledPrompts.cs): each with its name, prompt, repeat, first time and switch.</summary>
    private SettingsCard ScheduledPromptsCard(SettingsData s)
    {
        if (!scheduledWired)
        {
            scheduledWired = true;
            Action refresh = () => Dispatcher.BeginInvoke(BuildAiSections);
            ScheduledPrompts.Ran += refresh;
            Closed += (_, _) => ScheduledPrompts.Ran -= refresh;
        }
        const string Format = "yyyy-MM-dd HH:mm";
        var list = new StackPanel();
        var why = ScheduledPrompts.WhyNot(s);
        foreach (var p in s.ScheduledPrompts)
        {
            var id = p.Id;
            void Edit(Action<ScheduledPrompt> f) => Change(n => { if (n.ScheduledPrompts.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var repeat = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
            foreach (var (value, label) in new[] { (ScheduledPrompt.Once, "Once"), (ScheduledPrompt.Hourly, "Every hour"), (ScheduledPrompt.Daily, "Every day") })
                repeat.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            repeat.SelectedItem = repeat.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == p.Repeat);
            repeat.SelectionChanged += (_, _) => { if (repeat.SelectedItem is ComboBoxItem { Tag: string v }) ChangeAndRebuild(n => { if (n.ScheduledPrompts.FirstOrDefault(x => x.Id == id) is { } x) x.Repeat = v; }); };
            var start = Box(p.Start.ToString(Format, CultureInfo.InvariantCulture), t =>
            {
                if (DateTime.TryParseExact(t.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) ChangeAndRebuild(n => { if (n.ScheduledPrompts.FirstOrDefault(x => x.Id == id) is { } x) x.Start = at; });
                else BuildAiSections(); // not a date: back to the saved one
            });
            start.Width = 150;
            start.ToolTip = "The first time, as 2026-10-15 09:00 (your local time). Every day: that time each day; every hour: that minute past each hour.";
            var on = Switch(p.Enabled, v => ChangeAndRebuild(n => { if (n.ScheduledPrompts.FirstOrDefault(x => x.Id == id) is { } x) x.Enabled = v; }));
            on.Margin = new Thickness(12, 0, 0, 0);
            var copy = p.Clone();
            var run = Plain("Run Now", () => { _ = ScheduledPrompts.RunAsync(copy); });
            run.IsEnabled = why == null && p.Prompt.Trim().Length > 0;
            var fields = Vertical(
                Caption("Name (its chat in AI Chats)"), Box(p.Name, t => Edit(x => x.Name = t.Trim())),
                Caption("Prompt ({date} and {time} work)"), Box(p.Prompt, t => Edit(x => x.Prompt = t.Trim()), multiline: true),
                Horizontal(repeat, Caption("from "), start, on, run),
                Caption(ScheduledPrompts.Status(p, DateTime.Now)));
            list.Children.Add(Row(fields, Glyph("", "Delete", () => ChangeAndRebuild(n => n.ScheduledPrompts.RemoveAll(x => x.Id == id)))));
        }
        if (s.ScheduledPrompts.Count == 0) list.Children.Add(Caption("No scheduled prompts. Nothing runs, and no timer is kept, until you add one."));
        return Card("Scheduled prompts", "",
            (why != null ? $"Not running now: {why}. " : "")
            + "A prompt asked once, every hour or every day while BetterPalette runs; each answer is added to the prompt's own chat in AI Chats, with a short note on screen. A time missed while the PC was off or asleep runs once when BetterPalette starts, if it was within the last day. Answers are plain: no tools, skills or memory, since nobody is there to approve them.",
            "scheduled prompts schedule timer daily hourly once recurring ai chat brief automation",
            Accent("Add prompt", () => ChangeAndRebuild(n => n.ScheduledPrompts.Add(new ScheduledPrompt { Name = "Daily brief", Prompt = "Give me one useful tip for today ({date}).", Start = DateTime.Today.AddDays(1).AddHours(9) }))),
            list);
    }

    private bool scheduledWired;

    /// <summary>Settings → AI → Built-in tools: a switch per installed extension that declares AI tools (Extensions/ExtensionTools.cs).</summary>
    private SettingsCard ExtensionToolsCard(SettingsData s)
    {
        var list = new StackPanel();
        foreach (var ext in Extensions.ExtensionTools.WithTools())
        {
            var name = ext.Name;
            var tools = Extensions.ExtensionTools.Of(ext);
            var blocked = ManagedPolicy.Current.ExtensionBlockReason(name);
            var on = Switch(s.ExtensionAiTools.Contains(name, StringComparer.OrdinalIgnoreCase), v => Change(n =>
            {
                n.ExtensionAiTools.RemoveAll(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
                if (v) n.ExtensionAiTools.Add(name);
            }));
            on.IsEnabled = blocked == null;
            var title = new TextBlock { Text = $"{ext.Title}  ·  @{name}", Style = (Style)FindResource("Body") };
            var about = Caption(blocked ?? string.Join(" · ", tools.Select(t => t.Title + (t.Description.Length > 0 ? ": " + t.Description : ""))));
            list.Children.Add(Row(Vertical(title, about), on));
        }
        if (list.Children.Count == 0) list.Children.Add(Caption("None of your installed extensions has AI tools."));
        return Card("Extensions as AI tools", "",
            "Extensions that come with AI tools (the svgl and GitHub extensions, for example). Allow one, then type @ and its name in a question (\"@svgl get the Raycast logo\") to let the AI use its tools in that chat; they're never offered otherwise. Each call runs in the extension's own sandbox and asks first, like an MCP tool, while “Ask before each tool call” is on.",
            "extensions ai tools raycast ai extensions @mention allow tool",
            body: list);
    }

    private void OnSettingsChangedFeatures(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshFeatureCards);

    private void RefreshFeatureCards()
    {
        if (preferTabBox == null) return;
        bool was = loading;
        loading = true;
        preferTabBox.IsChecked = Settings.Data.QuicklinkPreferExistingTab;
        cryptoBox!.IsChecked = Settings.Data.CryptoPrices;
        stocksBox!.IsChecked = Settings.Data.StockQuotes;
        RefreshThemeCards();
        ShowAppLayouts();
        loading = was;
    }
}
