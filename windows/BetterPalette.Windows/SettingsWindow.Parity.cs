// Settings pages and cards for the 2026-10-03 parity items, built in code so the XAML stays as it was:
//   Import  – the sources found on this PC and "Import a File…" (Import.cs), the Mac's Settings → Import;
//   Privacy – favicons and the private-domain list (Favicons.cs), what's stored where, managed settings;
//   Keywords & Aliases → "Script commands" (the folder: open, change, reset), the Mac's Script Commands menu;
//   About → "Welcome Tour" and, under a policy, what it sets;
//   controls a managed policy locks (Managed.cs): disabled, with "Managed by your organization" under them.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel PageImport = null!;
    private StackPanel PagePrivacy = null!;
    private TextBox privateDomainsBox = null!;
    private SettingsCard scriptsCard = null!;

    /// <summary>"Welcome Tour" on the About page.</summary>
    public event Action? WelcomeTourRequested;

    private void BuildParityPages()
    {
        var host = (Panel)PageAbout.Parent;

        // ---- Import ----
        PageImport = NewPage("Import", "Import");
        PageImport.Children.Add(new TextBlock { Text = "Bring quicklinks and snippets over from other apps on this PC. Read-only: nothing is changed in them.", Margin = new Thickness(1, 0, 0, 12) }.Styled("Caption"));
        PageImport.Children.Add(Importers.BuildList(this));
        host.Children.Add(PageImport);

        // ---- Privacy ----
        PagePrivacy = NewPage("Privacy", "Privacy");
        PagePrivacy.Children.Add(new TextBlock { Text = "Favicons", Margin = new Thickness(1, 0, 0, 8) }.Styled("GroupHeader"));
        privateDomainsBox = new TextBox { AcceptsReturn = true, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), FontSize = 13 };
        privateDomainsBox.LostFocus += (_, _) => Change(s => s.PrivateDomains = ParseDomains(privateDomainsBox.Text));
        PagePrivacy.Children.Add(new SettingsCard
        {
            Header = "Private domains", Icon = "", Keywords = "favicon icon site private domains privacy network lyft",
            Description = "Link rows show the site's own icon, fetched only from that site (never a third-party icon service), and never for these. One per line: \"lyft\" matches any host with a lyft label; \"corp.com\" that domain and its subdomains; \"!\u2060lyft.com\" allows lyft.com and www.lyft.com.", // the word joiner keeps "! and lyft.com on one line
            Body = privateDomainsBox,
        });
        PagePrivacy.Children.Add(new SettingsCard
        {
            Header = "Icon cache", Icon = "", Keywords = "favicon cache folder",
            Description = $"{Favicons.CacheDirectory}. A site that has no icon isn't asked again for a day.",
            Content = MakeButton("Open", () => OpenFolder(Favicons.CacheDirectory)),
        });
        PagePrivacy.Children.Add(new TextBlock { Text = "What's stored" }.Styled("GroupHeader"));
        PagePrivacy.Children.Add(new SettingsCard
        {
            Header = "Your data stays on this PC", Icon = "", Keywords = "data stored folder secrets telemetry network",
            Description = $"Settings, snippets and scripts: {Settings.Directory}. Clipboard, ranking and secrets (DPAPI): {Settings.LocalDirectory}. No telemetry, no updater; on its own, BetterPalette only fetches the ECB's daily exchange rates and the favicons above.",
        });
        if (ManagedPolicy.Current.IsActive)
        {
            PagePrivacy.Children.Add(new TextBlock { Text = "Your organization" }.Styled("GroupHeader"));
            PagePrivacy.Children.Add(ManagedCard());
        }
        host.Children.Add(PagePrivacy);

        // ---- Keywords & Aliases → Script commands ----
        scriptsCard = new SettingsCard
        {
            Header = "Script commands", Icon = "", Keywords = "script scripts raycast powershell python bash folder ps1 py cmd",
            Content = HStack(MakeButton("Open folder", () => OpenFolder(ScriptCommands.Directory)), MakeButton("Change…", ChangeScriptsFolder), MakeButton("Default", () => { Change(s => s.ScriptsDirectory = ""); UpdateScriptsCard(); })),
        };
        // Before "Aliases" (its list is long), as the Mac's Script Commands menu sits above the commands table.
        int aliases = PageKeywords.Children.OfType<TextBlock>().FirstOrDefault(t => t.Text == "Aliases") is { } header ? PageKeywords.Children.IndexOf(header) : PageKeywords.Children.Count;
        PageKeywords.Children.Insert(aliases, scriptsCard);
        PageKeywords.Children.Insert(aliases, new TextBlock { Text = "Script commands" }.Styled("GroupHeader"));

        // ---- About → Welcome Tour, managed settings ----
        var tour = new SettingsCard
        {
            Header = "Welcome Tour", Icon = "", Keywords = "onboarding welcome tour intro getting started",
            Description = "The first-run tour: your hotkey, AI, importing from other apps, launch at login.",
            Content = MakeButton("Show", () => WelcomeTourRequested?.Invoke()),
        };
        PageAbout.Children.Insert(Math.Min(PageAbout.Children.Count, 2), tour);
        if (ManagedPolicy.Current.IsActive) PageAbout.Children.Insert(Math.Min(PageAbout.Children.Count, 2), ManagedCard());
    }

    private static StackPanel NewPage(string tag, string title)
    {
        var page = new StackPanel { Tag = tag, Visibility = Visibility.Collapsed };
        page.Children.Add(new TextBlock { Text = title }.Styled("PageTitle"));
        return page;
    }

    private static SettingsCard ManagedCard() => new()
    {
        Header = "Managed settings", Icon = "", Keywords = "managed policy organization group policy intune admx it",
        Description = $"{ManagedPolicy.Note} ({ManagedPolicy.Current.Source}): {ManagedPolicy.Current.Summary}.",
    };

    private static Button MakeButton(string text, Action click)
    {
        var b = new Button { Content = text, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    private static StackPanel HStack(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) row.Children.Add(c);
        return row;
    }

    /// <summary>One rule per line (or comma-separated, as the Mac's field).</summary>
    internal static List<string> ParseDomains(string text) =>
        text.Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private void ChangeScriptsFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Folder with script commands", InitialDirectory = ScriptCommands.Directory };
        if (dialog.ShowDialog(this) != true) return;
        Change(s => s.ScriptsDirectory = dialog.FolderName);
        UpdateScriptsCard();
    }

    private void UpdateScriptsCard() =>
        scriptsCard.Description = $"Raycast-format scripts (.ps1, .py, .cmd, .bat, .js; .sh with Git Bash) with @raycast.title headers become commands. Folder: {ScriptCommands.Directory}. New and changed scripts are picked up as you save them.";

    // ---- Load and managed locks ---------------------------------------------------------------------------

    /// <summary>Called after Load: the parity pages' values, then whatever a policy locks.</summary>
    private void ApplyManagedLocks()
    {
        privateDomainsBox.Text = string.Join(Environment.NewLine, Settings.Data.PrivateDomains);
        UpdateScriptsCard();
        var p = ManagedPolicy.Current;
        if (!p.IsActive) return;
        if (p.AiEnabled == false) Lock(AiProviderBox, "AI is turned off");
        else if (p.LocksAiProvider) Lock(AiProviderBox, "this provider is required");
        else if (p.AiAllowedProviders is { } allowed) Note(AiProviderBox, "allowed providers: " + string.Join(", ", allowed.Select(AiProviders.Label)));
        foreach (ComboBoxItem item in AiProviderBox.Items) item.IsEnabled = p.AllowsProvider((string)item.Tag);
        if (p.LocksAiBaseUrl) Lock(AiBaseUrlBox, "the endpoint is set");
        if (p.LocksAiModel) Lock(AiModelBox, "the model is set");
        if (p.LocksClipboardHistory) Lock(ClipboardBox, Settings.Data.ClipboardHistory ? "always on" : "turned off");
        if (p.ClipboardMaxDays is { } cap)
        {
            Note(RetentionBox, $"unpinned items are kept {cap} days at most");
            if (!RetentionBox.Items.Cast<ComboBoxItem>().Any(i => TagNumber(i) == cap))
            {
                // The cap itself as a choice (14 days isn't one of the presets), so the box shows what applies.
                var at = RetentionBox.Items.Cast<ComboBoxItem>().Count(i => TagNumber(i) < cap);
                RetentionBox.Items.Insert(at, new ComboBoxItem { Content = $"{cap} days", Tag = cap.ToString(System.Globalization.CultureInfo.InvariantCulture) });
                loading = true;
                PickNearest(RetentionBox, Settings.Data.ClipboardRetentionDays);
                loading = false;
            }
            foreach (ComboBoxItem item in RetentionBox.Items) item.IsEnabled = TagNumber(item) <= cap || TagNumber(item) == Settings.Data.ClipboardRetentionDays;
        }
        if (p.ClipboardIgnoredApps.Count > 0) Note(IgnoredBox, "also never recorded: " + string.Join(", ", p.ClipboardIgnoredApps));
        // Picking another provider redraws the AI hints; the notes go back on after.
        AiProviderBox.SelectionChanged += (_, _) => { if (p.LocksAiBaseUrl) Lock(AiBaseUrlBox, "the endpoint is set"); };
    }

    private void Lock(Control control, string detail)
    {
        control.IsEnabled = false;
        Note(control, detail);
    }

    /// <summary>"Managed by your organization: …" under the card that holds `control`.</summary>
    private void Note(FrameworkElement control, string detail)
    {
        if ((CardOf(control) ?? AllCards().Select(c => c.Card).FirstOrDefault(c => c.Body == control)) is not { } card) return;
        var text = card.Description as string ?? "";
        int at = text.IndexOf(ManagedPolicy.Note, StringComparison.Ordinal);
        if (at >= 0) text = text[..at].TrimEnd('\n'); // already noted: replace it
        var note = $"{ManagedPolicy.Note}: {detail}.";
        card.Description = text.Length > 0 ? text + "\n" + note : note;
    }

    private static SettingsCard? CardOf(DependencyObject? d)
    {
        while (d != null && d is not SettingsCard) d = LogicalTreeHelper.GetParent(d) ?? System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as SettingsCard;
    }

    /// <summary>For the self-test: the description under the card holding a named control ("AiModelBox"), and whether it's enabled.</summary>
    internal (string Description, bool Enabled) TestCard(string controlName)
    {
        var control = (FrameworkElement)FindName(controlName);
        var card = CardOf(control) ?? AllCards().Select(c => c.Card).FirstOrDefault(c => c.Body == control); // a body isn't a logical child
        return ((card?.Description as string) ?? "", control.IsEnabled);
    }
}

internal static class SettingsStyleExtensions
{
    /// <summary>A text block with one of SettingsTheme.xaml's styles (PageTitle, GroupHeader, Caption, Body).</summary>
    public static TextBlock Styled(this TextBlock block, string style)
    {
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }
}
