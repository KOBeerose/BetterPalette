// Snippets in the palette, ported from macos/Sources/Palette.swift: Search Snippets (sn, snip), its #tag filter and
// preview, the snippet actions, inserting a snippet (its {argument}s asked first, {selection} read, the caret left at
// {cursor}), Create Snippet, and the inline prompt (.prompt mode) those use. Same class as PaletteWindow.xaml.cs.
//
// Shortcuts: the Mac's ⌘ is Ctrl (SCOPE), with three changes so no key means two things on Windows:
//   ⌘↵ Copy → Ctrl+↵ · ⌘P Pin → Ctrl+P · ⌘E Edit → Ctrl+E · ⌘N Create → Ctrl+N
//   ⌃X Delete → Ctrl+D (Ctrl+X is Cut in the field; Ctrl+D already deletes in clipboard history)
//   ⌘D Duplicate → Ctrl+Shift+D (Ctrl+D is Delete here)
// Pin (Ctrl+P) and Create (Ctrl+N) claim their keys only in Search Snippets, as Pin does in clipboard history and
// New Chat in Ask AI; on a snippet in root search Ctrl+P / Ctrl+N still move the selection.

using System.Windows;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string GlyphSnippet = "", GlyphPin = "", GlyphAdd = "", GlyphInput = "", GlyphChoice = "";

    /// <summary>Search Snippets' tag filter (Tab cycles All → each tag); null is All.</summary>
    private string? snippetTag;
    /// <summary>The inline prompt (Mode.Prompt): its title and what ↵ does with the text.</summary>
    private (string Title, Action<string> Submit)? pendingPrompt;
    /// <summary>Choices for the prompt (a snippet's {argument options=…}), listed as rows to pick from.</summary>
    private List<string> promptOptions = new();

    /// <summary>"Edit Snippet…": Settings → Snippets opens that snippet.</summary>
    public event Action<Guid>? EditSnippetRequested;

    private static SnippetStore Store => SnippetStore.Shared;

    // ---- Search Snippets ----------------------------------------------------------------------------

    private void RefreshSnippets()
    {
        var q = Query.Trim();
        var list = Store.All
            .Where(s => snippetTag == null || s.Tags.Contains(snippetTag))
            .Where(s => q.Length == 0 || s.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Keyword.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                        || s.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Tags.Any(t => string.Equals("#" + t, q, StringComparison.OrdinalIgnoreCase) || string.Equals(t, q, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var shown = list.Where(s => s.Pinned).Concat(list.Where(s => !s.Pinned)).ToList(); // pinned first, as in Raycast
        hits = shown.Select(s => new Hit(Kind.Snippet, s.Name, s.Keyword, s.Action)).ToList();
        rows = shown.Select(s => new Row { Title = s.Name, Subtitle = s.Keyword, Accessory = s.Pinned ? "Pinned" : "", Glyph = s.Pinned ? GlyphPin : GlyphSnippet }).ToList();
        if (shown.Count > 0 && shown[0].Pinned && shown.FindIndex(s => !s.Pinned) is var i and > 0) { rows[0].Section = "Pinned"; rows[i].Section = "Snippets"; }
        if (hits.Count == 0 && q.Length > 0)
        {
            hits = new() { new Hit(Kind.Command, $"Create Snippet “{q}”", "↵ to name it", "cmd:snippet-create") };
            rows = new() { new Row { Title = hits[0].Title, Subtitle = hits[0].Subtitle, Glyph = GlyphAdd } };
        }
        if (rows.Count == 0) rows.Add(new Row { Title = Store.All.Count == 0 ? "No snippets yet: type one and ↵, or Ctrl+N" : "No matches", Glyph = GlyphSnippet });
    }

    /// <summary>The text with its placeholders filled in (nothing is read: ‹clipboard›, ‹selection›), then Information.</summary>
    private void ShowSnippetDetail()
    {
        DetailImage.Source = null;
        PreviewFrame.Visibility = Visibility.Visible;
        DetailText.Visibility = Visibility.Visible;
        if (SelectedHit is { Kind: Kind.Snippet } hit && Store.ForAction(hit.Action) is { } s)
        {
            DetailText.Text = Truncate(s.Expanded(SnippetContext.Preview).Text, 20_000);
            DetailText.ScrollToHome();
            var meta = new List<InfoRow> { new("Name", s.Name), new("Keyword", s.Keyword.Length == 0 ? "none" : s.Keyword) };
            var args = string.Join(", ", s.Arguments().Select(a => a.Name));
            if (args.Length > 0) meta.Add(new("Asks for", args));
            if (s.Tags.Count > 0) meta.Add(new("Tags", string.Join(", ", s.Tags)));
            InfoRows.ItemsSource = meta;
            InfoPanel.Visibility = Visibility.Visible;
            return;
        }
        DetailText.Text = Store.All.Count == 0 || Query.Trim().Length > 0 && hits.Count > 0
            ? "Snippets are text you type often.\n\nType the text and ↵ to save it, or Ctrl+N to save the clipboard.\nPlaceholders such as {date}, {clipboard}, {cursor} and {argument name=\"who\"} fill in when it's pasted.\n\nSettings → Snippets: edit them, and expand keywords as you type."
            : "";
        InfoRows.ItemsSource = null;
        InfoPanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>Tab cycles the tag filter (All → each tag), like the clipboard's type filter; Shift+Tab goes back.</summary>
    private void CycleSnippetTag(int step)
    {
        var order = new List<string?> { null };
        order.AddRange(Store.All.SelectMany(s => s.Tags).Distinct().Order(StringComparer.CurrentCultureIgnoreCase));
        int i = Math.Max(0, order.IndexOf(snippetTag));
        snippetTag = order[(i + step + order.Count) % order.Count];
        Refresh();
    }

    private string SnippetFooter() =>
        "Snippets · " + (snippetTag is { } t ? "#" + t : "All") + (Store.All.Any(s => s.Tags.Count > 0) ? "  (Tab to filter)" : "");

    /// <summary>Typing "snip" alone in root: the first few snippets, pinned first, one ↓ away.</summary>
    private static IEnumerable<Hit> SnippetPreviewHits(string section) =>
        Store.All.Where(s => s.Pinned).Concat(Store.All.Where(s => !s.Pinned)).Take(5)
            .Select(s => new Hit(Kind.Snippet, s.Name, s.Keyword.Length == 0 ? "Snippet" : $"Snippet · {s.Keyword}", s.Action) { Detail = section });

    private List<PaletteAction> SnippetActions(Snippet s)
    {
        bool here = Mode == Mode.Snippets;
        // ↵ pastes, or copies with windowsSnippetPrimaryAction = "copy"; Ctrl+↵ does the other (Snippets.Rich.cs).
        bool copyFirst = Settings.Data.WindowsSnippetPrimaryAction == SettingsData.SnippetPrimaryCopy;
        PaletteAction paste = new("Paste Snippet", copyFirst ? "Ctrl+↵" : "↵", () => InsertSnippet(s)), copy = new("Copy Snippet", copyFirst ? "↵" : "Ctrl+↵", () => InsertSnippet(s, copyOnly: true));
        var first = copyFirst ? new List<PaletteAction> { copy, paste } : new List<PaletteAction> { paste, copy };
        if (s.Rich != null) first.Add(new("Paste as Plain Text", "Shift+↵", () => InsertSnippet(s, plain: true)));
        return first.Concat(new List<PaletteAction>
        {
            new(s.Pinned ? "Unpin Snippet" : "Pin Snippet", here ? "Ctrl+P" : "", () =>
            {
                if (Store.Find(s.Id) is { } current) Store.Put(current with { Pinned = !current.Pinned });
                Refresh();
            }),
            new("Edit Snippet…", "Ctrl+E", () =>
            {
                HidePalette();
                EditSnippetRequested?.Invoke(s.Id);
            }),
            new("Duplicate Snippet", "Ctrl+Shift+D", () =>
            {
                Store.Add(s.Name + " copy", s.Text, "", s.Tags.ToList(), s.Rich);
                Refresh(keepSelection: true);
            }),
            new("Create Snippet…", here ? "Ctrl+N" : "", CreateSnippet),
            new("Delete Snippet…", "Ctrl+D", () => Ask($"Delete “{s.Name}”?", "", new() { "Delete Snippet", "Cancel" }, choice =>
            {
                bool delete = choice == "Delete Snippet";
                if (delete) Store.Remove(s.Id);
                Enter(Mode.Snippets);
                if (delete) Hud.Show($"Deleted “{s.Name}”");
            })),
        }).ToList();
    }

    // ---- Inserting --------------------------------------------------------------------------------

    /// <summary>A typed keyword whose snippet has {argument}s: the palette asks for them, then pastes into the app
    /// that was being typed in, followed by `suffix` (a kept delimiter), and puts the clipboard back.</summary>
    internal void InsertSnippetFromKeyword(Snippet s, string suffix) => InsertSnippet(s, suffix: suffix, restoreClipboard: true);

    /// <summary>Pastes (or copies) a snippet: first asks for its {argument}s in the field, one at a time, reads
    /// {selection} only if it's used, and leaves the caret at {cursor}. `deliver`: tests (nothing is pasted).</summary>
    private void InsertSnippet(Snippet s, bool copyOnly = false, string suffix = "", bool restoreClipboard = false, Action<Placeholders.Result>? deliver = null,
        bool plain = false, Action<Placeholders.Result, RichClip?>? deliverRich = null)
    {
        var args = s.Arguments();
        if (args.Count > 0 && !shown && deliver == null && deliverRich == null) ShowPalette(Mode.Root);
        CollectArguments(args, 0, new Dictionary<string, string>(), values =>
        {
            void Finish(string selection)
            {
                // The text, and for a rich snippet its formatting with the same values (Snippets.Rich.cs); Shift+↵ leaves it out.
                var (r, rich) = plain ? (s.Expanded(SnippetContext.Live(selection, values)), (RichClip?)null) : SnippetRich.Expand(s, SnippetContext.Live(selection, values));
                if (deliver != null) { deliver(r); return; }
                if (deliverRich != null) { deliverRich(r, SnippetRich.WithSuffix(rich, suffix)); return; }
                if (copyOnly)
                {
                    if (rich != null) { SnippetPaste.Copy(r.Text, rich, transient: false); Hud.Show("Copied with formatting"); }
                    else Copy(r.Text.ReplaceLineEndings("\r\n"));
                    return;
                }
                HidePalette();
                int back = r.Cursor == null ? 0 : r.AfterCursor + Placeholders.TextElements(suffix);
                // The app it was opened over; with none, whatever Windows put in front when the palette hid.
                var target = previousForeground != IntPtr.Zero ? previousForeground : Win32.GetForegroundWindow();
                var sound = restoreClipboard ? Settings.Data.WindowsSnippetSound : ""; // a typed keyword: its sound
                SnippetPaste.Paste(r.Text + suffix, back, restoreClipboard, 0, target, Dispatcher, () => SnippetSound.Play(sound), SnippetRich.WithSuffix(rich, suffix));
            }
            if (s.UsesSelection && deliver == null && deliverRich == null)
            {
                HidePalette(); // the app it was opened over takes the focus back for Ctrl+C
                SelectionReader.Read(previousForeground, Dispatcher, Finish);
            }
            else
            {
                Finish("");
            }
        });
    }

    private void CollectArguments(List<Placeholders.Argument> args, int index, Dictionary<string, string> values, Action<Dictionary<string, string>> done)
    {
        if (index >= args.Count) { done(values); return; }
        var a = args[index];
        Ask(Capitalized(a.Name), a.DefaultValue, a.Options.ToList(), value =>
        {
            values[a.Key] = value;
            CollectArguments(args, index + 1, values, done);
        });
    }

    /// <summary>Create Snippet: the text is what's typed in Search Snippets, or else the clipboard; then a name and a keyword.</summary>
    private void CreateSnippet()
    {
        var typed = Mode == Mode.Snippets ? Query.Trim() : "";
        var text = (typed.Length == 0 ? ClipboardHistory.ReadText() : typed).ReplaceLineEndings("\n");
        if (text.Trim().Length == 0) { Hud.Show("Type the snippet's text in Search Snippets, or copy it first"); return; }
        var firstLine = text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "New Snippet";
        if (firstLine.Length > 40) firstLine = firstLine[..40];
        Ask("Snippet name", firstLine, null, name => Ask("Keyword (optional, e.g. ;sig)", "", null, keyword =>
        {
            var finalName = name.Length == 0 ? firstLine : name;
            Store.Add(finalName, text, keyword);
            Enter(Mode.Snippets);
            Hud.Show($"Saved “{finalName}”");
        }));
    }

    // ---- The inline prompt ----------------------------------------------------------------------------

    /// <summary>Asks for text in the search field: ↵ submits it, Esc cancels. `initial` is prefilled and selected (typing
    /// replaces it); with `options` the rows are the choices, `initial` preselected.</summary>
    private void Ask(string title, string initial, List<string>? options, Action<string> submit)
    {
        pendingPrompt = (title, submit);
        promptOptions = options ?? new();
        Enter(Mode.Prompt);
        ModeChipText.Text = title;
        Placeholder.Text = promptOptions.Count > 0 ? "Pick one, or type to filter…" : title + "…";
        if (promptOptions.Count > 0)
        {
            Select(Math.Max(0, promptOptions.IndexOf(initial)));
            SelectionChanged();
        }
        else if (initial.Length > 0)
        {
            SetQuery(initial);
            Refresh();
            SearchBox.SelectAll();
        }
    }

    private void RefreshPrompt()
    {
        if (RecordingRow() is { } recordingRow) // Record Hotkey… (PaletteWindow.HotkeyRecord.cs)
        {
            hits = new() { recordingRow };
            rows = hits.Select(h => new Row { Title = h.Title, Subtitle = h.Subtitle, Glyph = GlyphInput }).ToList();
            return;
        }
        var title = pendingPrompt?.Title ?? "";
        var q = Query;
        var options = promptOptions.Where(o => q.Length == 0 || o.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (options.Count > 0)
        {
            hits = options.Select(o => new Hit(Kind.Command, o, "", "prompt:option:" + o)).ToList();
            rows = hits.Select(h => new Row { Title = h.Title, Glyph = GlyphChoice }).ToList();
            return;
        }
        hits = new() { new Hit(Kind.Command, q.Length == 0 ? title : $"{title}: “{q}”", q.Length == 0 ? "Type, then ↵ · Esc to cancel" : "↵ to save", "prompt:submit") };
        rows = hits.Select(h => new Row { Title = h.Title, Subtitle = h.Subtitle, Glyph = GlyphInput }).ToList();
    }

    private List<PaletteAction> PromptActions() =>
        SelectedHit is { } hit ? new() { new(hit.Action.StartsWith("prompt:option:", StringComparison.Ordinal) ? "Choose" : "Continue", "↵", () => SubmitPrompt(hit)) } : new();

    private void SubmitPrompt(Hit hit)
    {
        var text = hit.Action.StartsWith("prompt:option:", StringComparison.Ordinal) ? hit.Action[14..] : maskedInput?.ToString() ?? Query.Trim();
        var prompt = pendingPrompt;
        pendingPrompt = null;
        Enter(Mode.Root);
        prompt?.Submit(text);
    }

    // ---- Self-test --------------------------------------------------------------------------------------

    /// <summary>A snippet's actions as "Title [keys]" (SelfTestChecks.Snippets.cs).</summary>
    internal List<string> TestSnippetActions(Snippet s) => SnippetActions(s).Select(a => $"{a.Title} [{a.Shortcut}]").ToList();

    /// <summary>What pasting `s` would put on the clipboard: its text and formatting, nothing pasted (SelfTestChecks.Snippets.cs).</summary>
    internal (Placeholders.Result Text, RichClip? Rich) TestInsertRich(Snippet s, bool plain = false, string suffix = "")
    {
        (Placeholders.Result, RichClip?) got = default;
        InsertSnippet(s, suffix: suffix, plain: plain, deliverRich: (r, rich) => got = (r, rich));
        return got;
    }

    /// <summary>Snippets through the real code paths, in the test run's own snippets.json; nothing is pasted (the
    /// insert is delivered to the test). The same interactions as the Mac's snippet_form and snippet_pin_delete.</summary>
    public Dictionary<string, string> TestSnippets()
    {
        var output = new Dictionary<string, string>();
        // Keyword jump and the preview row: "sn sig" searches snippets for "sig"; "snip" alone previews them.
        var jump = KeywordJump("sn sig");
        output["jump"] = jump is { } j ? $"{j.Mode} {j.Remainder}" : "-";
        output["preview"] = string.Join(", ", KeywordPreview("snip").Select(h => $"{h.Title} [{h.Detail}]"));

        // Arguments asked in the field: options as rows, the default prefilled, the caret at {cursor}.
        var form = new Snippet { Name = "BP Form", Text = "{argument name=\"tone\" options=\"happy, sad\"} {argument name=\"who\" default=\"Bob\"}{cursor}!" };
        string formResult = "-";
        InsertSnippet(form, deliver: r => formResult = $"{r.Text}|{r.AfterCursor}");
        var firstPrompt = $"{Mode.Id()} {string.Join(",", hits.Select(h => h.Title))}";
        Select(hits.FindIndex(h => h.Title == "sad"));
        RunAction(0);
        var secondPrompt = $"{ModeChipText.Text} {Query}";
        RunAction(0);
        output["form"] = $"{firstPrompt} | {secondPrompt} | {formResult}";

        // Pin puts it first under "Pinned"; Delete asks first.
        var pinMe = Store.Add("BP Pin Me", "pinned text");
        Enter(Mode.Snippets);
        SetQuery("bp pin me");
        Refresh();
        Actions().FirstOrDefault(a => a.Title == "Pin Snippet")?.Run();
        Enter(Mode.Snippets);
        var pinned = $"{rows.FirstOrDefault()?.Title} {rows.FirstOrDefault()?.Section}";
        output["actions"] = string.Join(", ", Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]"));
        Actions().FirstOrDefault(a => a.Title == "Delete Snippet…")?.Run();
        var confirm = $"{Mode.Id()} {string.Join(",", hits.Select(h => h.Title))}";
        Select(hits.FindIndex(h => h.Title == "Delete Snippet"));
        RunAction(0);
        output["pinDelete"] = $"{pinned} | {confirm} | deleted:{Store.Find(pinMe.Id) == null} {Mode.Id()}";

        // Create Snippet from typed text: a name, then a keyword.
        Enter(Mode.Snippets);
        SetQuery("bp typed {cursor}text");
        Refresh();
        var createRow = hits.FirstOrDefault()?.Title;
        HandleKey(System.Windows.Input.Key.N, System.Windows.Input.ModifierKeys.Control, false);
        var namePrompt = $"{ModeChipText.Text}={Query}";
        SetQuery("BP Created");
        Refresh();
        RunAction(0);
        SetQuery(";bpc");
        Refresh();
        RunAction(0);
        var created = Store.All.FirstOrDefault(s => s.Name == "BP Created");
        output["create"] = $"{createRow} | {namePrompt} | {created?.Keyword} {created?.Text} {Mode.Id()}";

        // Tags: Tab cycles All → #bptag; "#bptag" finds it too.
        var tagged = Store.Add("BP Tagged", "tagged text", "", new() { "bptag" });
        Enter(Mode.Snippets);
        int all = hits.Count;
        HandleKey(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.None, false);
        var filtered = $"{snippetTag} {hits.Count}/{all} {string.Join(",", hits.Select(h => h.Title))}";
        Enter(Mode.Snippets);
        SetQuery("#bptag");
        Refresh();
        output["tags"] = $"{filtered} | {string.Join(",", hits.Select(h => h.Title))} | footer {SnippetFooter()}";
        ShowSnippetDetail();
        output["detail"] = $"{DetailText.Text} | {string.Join(", ", (InfoRows.ItemsSource as List<InfoRow> ?? new()).Select(r => $"{r.Label}={r.Value}"))}";

        foreach (var id in new[] { tagged.Id, created?.Id ?? Guid.Empty }) Store.Remove(id);
        Enter(Mode.Root);
        return output;
    }
}
