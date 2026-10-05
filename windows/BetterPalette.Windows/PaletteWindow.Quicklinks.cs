// Quicklinks 2.0 in the palette (ROADMAP 5.9). Same class as PaletteWindow.xaml.cs.
//   Several arguments: a link with more than one {argument}, or one with options or a default, asks for each in the
//     field (the snippets' prompt: options as rows, the default prefilled). Text typed after the keyword fills the first.
//   A custom icon: an emoji or an image file (Quicklink.Icon); otherwise the site's own favicon or the file's icon.
//   Create Quicklink from Browser Tab: the address of the tab in the browser the palette was opened over (BrowserTab.cs),
//     then a name and a keyword.
//   Save as Quicklink (Ctrl+S) on a typed URL, and on a link in clipboard history.

using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    internal const string QuicklinkFromTab = "cmd:quicklink-tab";

    /// <summary>For the self-test: gets the link and its filled-in target instead of anything being opened.</summary>
    internal Action<Quicklink, string>? TestLinkOpener { get; set; }
    /// <summary>For the self-test: the browser tab "read" (no window is touched).</summary>
    internal Func<(string Url, string Title)?>? TestBrowserTab { get; set; }

    /// <summary>The root commands this file adds (Providers.Commands).</summary>
    internal static void AddQuicklinkCommands(CoreIndex index) =>
        index.Add(Kind.Command, "Create Quicklink from Browser Tab", "BetterPalette · Edge, Chrome, Firefox", QuicklinkFromTab, "quicklink bookmark save tab url link browser page add new");

    /// <summary>A quicklink's own icon, when it has one: an emoji in colour, or an image file decoded off the UI thread.</summary>
    private Action<Row>? QuicklinkIconLoader(Quicklink link)
    {
        if (link.Icon.Length == 0) return null;
        if (link.IconEmoji is { } emoji) return EmojiIcon(emoji);
        if (link.IconFile is { } file) return r => LoadIconFile(file, r);
        return null;
    }

    /// <summary>Opens a quicklink that needs asking (several arguments, options, a default); false for the plain ones,
    /// which the caller opens as before.</summary>
    private bool OpenQuicklinkWithArguments(Quicklink link, string action)
    {
        var args = link.Arguments();
        bool typed = action.Contains('\u001f');
        if (args.Count == 0) return false;
        if (args.Count == 1 && (typed || (args[0].Options.Count == 0 && args[0].DefaultValue.Length == 0))) return false;
        RecordChoice(link.Action);
        var values = new Dictionary<string, string>();
        var ask = args;
        if (typed)
        {
            values[args[0].Key] = QuicklinkArgument(action);
            ask = args.Skip(1).ToList();
        }
        if (!shown && TestLinkOpener == null) ShowPalette(Mode.Root); // from the link's own hotkey
        CollectArguments(ask, 0, values, filled =>
        {
            void Go(string selection)
            {
                if (TestLinkOpener is { } test) { test(link, link.Target("", SnippetContext.Live(selection, filled))); return; }
                try { link.Open("", selection, filled); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Hud.Show($"Couldn't open {link.Name}: {e.Message}");
                }
            }
            HidePalette();
            if (link.UsesSelection && TestLinkOpener == null) SelectionReader.Read(previousForeground, Dispatcher, Go); else Go("");
        });
        return true;
    }

    /// <summary>Commands of this file, from Open(): true when handled.</summary>
    private bool OpenQuicklinkCommand(Hit hit)
    {
        if (hit.Action != QuicklinkFromTab) return false;
        RecordChoice(hit.Action);
        CreateQuicklinkFromTab();
        return true;
    }

    /// <summary>Reads the front tab of the browser the palette was opened over (off the UI thread, 1.5 s at most), then asks
    /// for a name and a keyword.</summary>
    private void CreateQuicklinkFromTab()
    {
        if (TestBrowserTab is { } fake)
        {
            if (fake() is { } tab) SaveQuicklinkFlow(tab.Url, tab.Title); else Hud.Show("No web page in that tab");
            return;
        }
        var target = shown ? previousForeground : Win32.GetForegroundWindow();
        if (!BrowserTab.IsBrowser(BrowserTab.ProcessOf(target)))
        {
            Hud.Show("Open this over Edge, Chrome or Firefox: the window in front isn't a browser");
            return;
        }
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        var read = Task.Run(() => BrowserTab.Read(target, deadline));
        Task.WhenAny(read, Task.Delay(1600)).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (read.IsCompletedSuccessfully && read.Result is { } tab) SaveQuicklinkFlow(tab.Url, tab.Title);
            else Hud.Show(read.IsCompleted ? "Couldn't find a web address in that tab" : "The browser didn't answer in time");
        }), TaskScheduler.Default);
    }

    /// <summary>Asks for a name (prefilled) and a keyword, then adds the quicklink. A link that's already one isn't added twice.</summary>
    internal void SaveQuicklinkFlow(string url, string suggestedName)
    {
        if (Settings.Data.Quicklinks.FirstOrDefault(q => Importers.SameSearch(q.Url, url)) is { } had)
        {
            Hud.Show($"Already a quicklink: {had.Name}");
            return;
        }
        var fallback = suggestedName.Trim().Length > 0 ? suggestedName.Trim() : BrowserTab.HostName(url);
        if (fallback.Length > 80) fallback = fallback[..80];
        if (!shown && TestLinkOpener == null && TestBrowserTab == null) ShowPalette(Mode.Root);
        Ask("Quicklink name", fallback, null, name => Ask("Keyword (optional, e.g. gh)", "", null, keyword =>
        {
            var link = NewQuicklink(name.Length == 0 ? fallback : name, url, keyword, Settings.Data);
            var next = Settings.Data.Clone();
            next.Quicklinks.Add(link);
            Settings.Update(next);
            HidePalette();
            Hud.Show($"Saved quicklink “{link.Name}”" + (link.Keyword.Length > 0 ? $" · {link.Keyword}" : ""));
        }));
    }

    /// <summary>A quicklink from the prompts' answers: the keyword lower-case without spaces, dropped when another link has it.</summary>
    internal static Quicklink NewQuicklink(string name, string url, string keyword, SettingsData settings)
    {
        var key = keyword.Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        if (key.Length > 0 && settings.Quicklinks.Any(q => string.Equals(q.Keyword, key, StringComparison.OrdinalIgnoreCase))) key = "";
        return new Quicklink { Name = name.Trim(), Url = url.Trim(), Keyword = key };
    }

    /// <summary>"Save as Quicklink" on a typed URL (Ctrl+S) and on a link in clipboard history.</summary>
    private void AddLinkActions(List<PaletteAction> list)
    {
        static bool Web(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
        if (SelectedClip is { Kind: ClipKind.Link } clip)
        {
            var url = clip.Text.Trim();
            if (Web(url)) list.Add(new("Save as Quicklink", "", () => SaveQuicklinkFlow(url, clip.Title.Length > 0 ? clip.Title : BrowserTab.HostName(url))));
        }
        else if (Mode == Mode.Root && SelectedHit is { Kind: Kind.Url } hit && Web(hit.Action))
        {
            list.Add(new("Save as Quicklink", "Ctrl+S", () => SaveQuicklinkFlow(hit.Action, BrowserTab.HostName(hit.Action))));
        }
    }

    // ---- Self-test ---------------------------------------------------------------------------------------------

    /// <summary>Quicklinks through the real code paths with nothing opened: the argument prompts, the browser-tab flow with
    /// a fake tab, Save as Quicklink, and the icon loaders. Adds to (and cleans up) the test run's settings.</summary>
    internal Dictionary<string, string> TestQuicklinks()
    {
        var output = new Dictionary<string, string>();
        var opened = new List<string>();
        TestLinkOpener = (_, target) => opened.Add(target);
        var before = Settings.Data.Clone();
        try
        {
            var multi = new Quicklink { Name = "BP Issues", Keyword = "bpi", Url = "https://example.com/{argument name=\"repo\" default=\"core\"}/issues?state={argument name=\"state\" options=\"open, closed\"}&q={argument name=\"text\"}" };
            var single = new Quicklink { Name = "BP Plain", Keyword = "bpp", Url = "https://example.com/s?q={argument}" };
            var next = Settings.Data.Clone();
            next.Quicklinks.Add(multi);
            next.Quicklinks.Add(single);
            Settings.Update(next);

            // ↵ on the link: repo (default prefilled), then state (options as rows), then text.
            Enter(Mode.Root);
            var steps = new List<string>();
            Open(new Hit(Kind.Quicklink, multi.Name, "Quicklink", multi.Action));
            steps.Add($"{Mode.Id()} {ModeChipText.Text}={Query}");
            RunAction(0);
            steps.Add($"{ModeChipText.Text}: {string.Join(",", hits.Select(h => h.Title))}");
            Select(hits.FindIndex(h => h.Title == "closed"));
            RunAction(0);
            steps.Add(ModeChipText.Text);
            SetQuery("a b&c");
            Refresh();
            RunAction(0);
            output["asked"] = string.Join(" | ", steps) + " → " + string.Join(" ", opened);

            // "bpi web": the typed text is the first argument; the rest is asked.
            opened.Clear();
            Enter(Mode.Root);
            Open(new Hit(Kind.Quicklink, "BP Issues: web", "Quicklink", $"{multi.Action}\u001fweb"));
            var first = ModeChipText.Text;
            RunAction(0); // state: open
            RunAction(0); // text: empty
            output["typed"] = $"{first} → {string.Join(" ", opened)}";

            // One plain argument: as before, the keyword and a space in the field; typed text opens straight away.
            opened.Clear();
            Enter(Mode.Root);
            output["plain"] = $"{OpenQuicklinkWithArguments(single, single.Action)} {OpenQuicklinkWithArguments(single, single.Action + "\u001fx")} {opened.Count}";

            // Create Quicklink from Browser Tab, with a fake tab.
            TestBrowserTab = () => ("https://docs.example.org/guide", "The Guide");
            Enter(Mode.Root);
            Open(new Hit(Kind.Command, "Create Quicklink from Browser Tab", "", QuicklinkFromTab));
            var namePrompt = $"{ModeChipText.Text}={Query}";
            RunAction(0);
            SetQuery("BPI"); // taken by the link above (keywords compare without case): saved without one
            Refresh();
            RunAction(0);
            var saved = Settings.Data.Quicklinks.FirstOrDefault(q => q.Url == "https://docs.example.org/guide");
            Open(new Hit(Kind.Command, "Create Quicklink from Browser Tab", "", QuicklinkFromTab)); // the same tab again: nothing asked
            output["tab"] = $"{namePrompt} → {saved?.Name} [{saved?.Keyword}] again:{Mode.Id()} {Settings.Data.Quicklinks.Count(q => q.Url == "https://docs.example.org/guide")}";

            // Save as Quicklink on a URL row.
            var urlActions = TestActions("https://bp-save.example.net/page");
            output["urlRow"] = string.Join(", ", urlActions.Where(a => a.Contains("Quicklink", StringComparison.Ordinal)));
            Actions().FirstOrDefault(a => a.Title == "Save as Quicklink")?.Run();
            var hostPrompt = Query;
            RunAction(0);
            SetQuery("bps");
            Refresh();
            RunAction(0);
            var fromRow = Settings.Data.Quicklinks.FirstOrDefault(q => q.Keyword == "bps");
            output["saved"] = $"{hostPrompt} → {fromRow?.Name} {fromRow?.Url}";

            // Icons: an emoji and an image file get their own loader; none falls back to the favicon or file icon.
            output["icons"] = string.Join(" ", new[] { "🚀", @"C:\icons\x.png", "", "rocket", "https://x.test/i.png" }
                .Select(i => new Quicklink { Name = "i", Url = "https://x.test", Icon = i })
                .Select(q => $"{(q.IconEmoji != null ? "emoji" : q.IconFile != null ? "file" : "auto")}:{QuicklinkIconLoader(q) != null}"));
        }
        finally
        {
            TestLinkOpener = null;
            TestBrowserTab = null;
            Settings.Update(before);
            Enter(Mode.Root);
        }
        return output;
    }
}
