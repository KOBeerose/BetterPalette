// Snippets (port of macos/Sources/Snippets.swift): named text with an optional trigger keyword (";sig"), searchable in
// the palette, pasted on ↵, and optionally expanded as you type anywhere (off by default; Native/TypingHook.cs).
// Placeholders ({cursor}, {clipboard}, {date format=…}, {argument name=…}, {snippet name=…}…) are expanded by
// Placeholders.cs; this file supplies the live values and does the typing and pasting.
//
// snippets.json sits next to settings.json in the Mac's exact shape (an array of {id, keyword, name, pinned, tags,
// text}, ids as upper-case UUIDs), so one file serves both machines. The Mac resets a file it can't decode, so
// every entry is written with all six keys.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed record Snippet
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Typed anywhere, it expands (";sig"); empty for none.</summary>
    public string Keyword { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Listed first in Search Snippets.</summary>
    public bool Pinned { get; init; }
    public List<string> Tags { get; init; } = new();
    public string Text { get; init; } = "";

    /// <summary>Keys a newer Mac build may add, written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>The root-search action, "snippet:" + the upper-case UUID, as on the Mac.</summary>
    [JsonIgnore] public string Action => "snippet:" + Id.ToString().ToUpperInvariant();

    /// <summary>The tags as "work, email", for the edit dialog.</summary>
    public static List<string> ParseTags(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').ToLowerInvariant()).Where(t => t.Length > 0).Distinct().ToList();

    /// <summary>The text with its placeholders filled in (arguments take their defaults unless given).</summary>
    public Placeholders.Result Expanded(Placeholders.Context context) => Placeholders.Expand(Text, context, Name);

    /// <summary>The {argument}s to ask for before inserting it, nested snippets included.</summary>
    public List<Placeholders.Argument> Arguments() => Placeholders.Arguments(Text, SnippetStore.Lookup, Name);

    [JsonIgnore] public bool UsesSelection => Placeholders.Uses("selection", Text, SnippetStore.Lookup);
}

/// <summary>How typed keywords expand (Settings → Snippets), the Mac's snippetOptions object.</summary>
public sealed class SnippetOptions
{
    public const string Immediately = "immediately", DelimiterKeep = "delimiterKeep", DelimiterDiscard = "delimiterDiscard";

    public static readonly (string Mode, string Label)[] Modes =
    {
        (Immediately, "Immediately"),
        (DelimiterKeep, "After a space or punctuation (kept)"),
        (DelimiterDiscard, "After a space or punctuation (removed)"),
    };

    public static readonly (double Seconds, string Label)[] Delays = { (0, "None"), (0.05, "Short"), (0.15, "Medium"), (0.3, "Long"), (0.6, "Extra Long") };

    /// <summary>The Mac's defaults: its password managers' bundle ids. They don't apply here (no dot-free name), and
    /// Windows' own password managers (SettingsData.BuiltInIgnoredApps) are always left out.</summary>
    public static readonly string[] MacDisabledApps = { "com.1password.1password", "com.agilebits.onepassword7", "com.apple.keychainaccess", "com.bitwarden.desktop" };

    private string mode = Immediately;
    /// <summary>"immediately" | "delimiterKeep" | "delimiterDiscard". Anything else reads as immediately (the Mac
    /// resets a settings file with an unknown value, so none is ever written).</summary>
    public string Mode { get => mode; set => mode = value is Immediately or DelimiterKeep or DelimiterDiscard ? value : Immediately; }
    /// <summary>Off: a keyword expands only when the character before it isn't a letter or digit.</summary>
    public bool WithinWords { get; set; } = true;
    /// <summary>Apps where keywords never expand. Windows entries are process names (Notepad, KeePassXC); entries with
    /// a dot are the Mac's bundle ids, kept for it and ignored here.</summary>
    public List<string> DisabledApps { get => disabledApps; set => disabledApps = value ?? new(); }
    private List<string> disabledApps = MacDisabledApps.ToList();
    /// <summary>Seconds between deleting the keyword and pasting, for slow apps.</summary>
    public double Delay { get; set; }

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Process names (no .exe) where keywords never expand: the Windows entries plus the built-in password managers.</summary>
    public IEnumerable<string> WindowsDisabledApps() =>
        SettingsData.BuiltInIgnoredApps.Concat(DisabledApps.Where(IsWindowsApp).Select(a => a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase)));

    public static bool IsWindowsApp(string entry) => !entry.Contains('.') || entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The delay, clamped to something sane (a hand-edited file).</summary>
    [JsonIgnore] public double DelaySeconds => double.IsFinite(Delay) ? Math.Clamp(Delay, 0, 5) : 0;
}

internal sealed class SnippetStore
{
    private static readonly Lazy<SnippetStore> shared = new(() => new SnippetStore(Path.Combine(Settings.Directory, "snippets.json")));
    public static SnippetStore Shared => shared.Value;

    private readonly string file;
    private volatile IReadOnlyList<Snippet> all = Array.Empty<Snippet>();

    /// <summary>Every snippet, in the file's order. A snapshot: replaced, never changed in place, so the index thread can read it.</summary>
    public IReadOnlyList<Snippet> All => all;

    /// <summary>Raised on the UI thread after every change (the palette's index, the expander, Settings).</summary>
    public event Action? Changed;

    public SnippetStore(string file)
    {
        this.file = file;
        List<Snippet>? list = null;
        if (File.Exists(file))
        {
            try { list = Decode(File.ReadAllText(file)); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { list = null; }
            // Keep a file that can't be read for the user, instead of overwriting their snippets.
            if (list == null) { try { File.Copy(file, file + ".broken", overwrite: true); } catch (IOException) { } }
        }
        if (list != null) { all = list; return; }
        all = new List<Snippet>
        {
            new() { Name = "Today's date", Keyword = ";date", Text = "{date}" },
            new() { Name = "Shrug", Keyword = ";shrug", Text = "¯\\_(ツ)_/¯" },
        };
        Save(quiet: true); // possibly on the index thread: no HUD from here
    }

    private static readonly JsonSerializerOptions Json = new(Settings.Json) { WriteIndented = true };

    /// <summary>The Mac's [Snippet] array; entries without a name or text get empty ones, tags null → [].</summary>
    public static List<Snippet> Decode(string json) =>
        (JsonSerializer.Deserialize<List<Snippet?>>(json, Json) ?? new())
            .Where(s => s != null)
            .Select(s => s! with { Name = s.Name ?? "", Keyword = s.Keyword ?? "", Text = s.Text ?? "", Tags = s.Tags ?? new() })
            .ToList();

    public static string Encode(IEnumerable<Snippet> snippets) => JsonSerializer.Serialize(snippets.ToList(), Json);

    private void Save(bool quiet = false)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, Encode(all));
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (!quiet) Hud.Show($"Couldn't save snippets.json: {e.Message}"); }
    }

    /// <summary>Replaces the whole list (UI thread).</summary>
    public void Set(IEnumerable<Snippet> snippets)
    {
        all = snippets.ToList();
        Save();
        Changed?.Invoke();
    }

    public Snippet Add(string name, string text, string keyword = "", List<string>? tags = null)
    {
        var s = new Snippet { Name = name, Keyword = keyword, Text = text, Tags = tags ?? new() };
        Set(all.Append(s));
        return s;
    }

    /// <summary>Updates the snippet with the same id, or adds it.</summary>
    public void Put(Snippet s) => Set(all.Any(x => x.Id == s.Id) ? all.Select(x => x.Id == s.Id ? s : x) : all.Append(s));

    public void Remove(Guid id) => Set(all.Where(s => s.Id != id));

    public Snippet? Find(Guid id) => all.FirstOrDefault(s => s.Id == id);

    /// <summary>"snippet:<UUID>" → the snippet.</summary>
    public Snippet? ForAction(string action) =>
        action.StartsWith("snippet:", StringComparison.Ordinal) && Guid.TryParse(action.AsSpan(8), out var id) ? Find(id) : null;

    /// <summary>{snippet name="…"}: by name, then by keyword, ignoring case.</summary>
    public static string? Lookup(string name)
    {
        var n = name.ToLowerInvariant();
        var list = Shared.All;
        return (list.FirstOrDefault(s => s.Name.ToLowerInvariant() == n) ?? list.FirstOrDefault(s => s.Keyword.Length > 0 && s.Keyword.ToLowerInvariant() == n))?.Text;
    }

    /// <summary>{clipboard offset=N}: the Nth copy before the newest one in Clipboard History (text only).</summary>
    public static string OlderCopy(int offset)
    {
        if (!Settings.Data.ClipboardHistory) return "";
        return ClipboardHistory.Shared.Items(limit: 1000).Where(c => c.Kind is not (ClipKind.Image or ClipKind.File))
            .OrderByDescending(c => c.Created).ElementAtOrDefault(offset)?.Text ?? "";
    }
}

/// <summary>Placeholder contexts with the real clock, clipboard (older copies from Clipboard History) and snippets.</summary>
internal static class SnippetContext
{
    /// <summary>The caller reads the selection first (that may need Ctrl+C), and only when the text uses it.</summary>
    public static Placeholders.Context Live(string selection = "", IReadOnlyDictionary<string, string>? arguments = null) => new()
    {
        Clipboard = i => i == 0 ? ClipboardHistory.ReadText() : SnippetStore.OlderCopy(i),
        Selection = () => selection,
        Snippet = SnippetStore.Lookup,
        Arguments = arguments ?? new Dictionary<string, string>(),
    };

    /// <summary>Settings and the palette's detail pane: nothing is read; ‹clipboard› and ‹argument› show instead.</summary>
    public static Placeholders.Context Preview => new() { Preview = true, Snippet = SnippetStore.Lookup };
}

// ---- Keyword matching (pure: the self-test covers every mode) -------------------------------------------

internal sealed record SnippetMatch(Snippet Snippet, int Delete, string Suffix);

/// <summary>Keywords, longest first (";sig2" wins over "sig2"), and the characters they end with.</summary>
internal sealed class KeywordTable
{
    public IReadOnlyList<(string Keyword, Snippet Snippet)> Entries { get; }
    public HashSet<char> LastChars { get; }
    /// <summary>The longest keyword, in UTF-16 units: the buffer keeps that plus a delimiter and the character before.</summary>
    public int Longest { get; }

    public KeywordTable(IEnumerable<(string Keyword, Snippet Snippet)> entries)
    {
        Entries = entries.Where(e => e.Keyword.Length > 0).OrderByDescending(e => Placeholders.TextElements(e.Keyword)).ToList();
        LastChars = Entries.Select(e => e.Keyword[^1]).ToHashSet();
        Longest = Entries.Count == 0 ? 0 : Entries.Max(e => e.Keyword.Length);
    }

    public static KeywordTable For(IEnumerable<Snippet> snippets) => new(snippets.Select(s => (s.Keyword, s)));
}

internal static class SnippetMatcher
{
    public static bool IsDelimiter(char c) => c == ' ' || char.IsPunctuation(c) || char.IsSymbol(c);

    /// <summary>The snippet whose keyword `buffer` ends with (port of SnippetExpander.match).</summary>
    public static SnippetMatch? Match(string buffer, string typed, IReadOnlyList<(string Keyword, Snippet Snippet)> table, SnippetOptions options)
    {
        var text = buffer;
        char? delimiter = null;
        if (options.Mode != SnippetOptions.Immediately)
        {
            if (typed.Length != 1 || !IsDelimiter(typed[0]) || text.Length == 0) return null;
            delimiter = typed[0];
            text = text[..^1];
        }
        foreach (var (keyword, snippet) in table)
        {
            if (!text.EndsWith(keyword, StringComparison.Ordinal)) continue;
            if (!options.WithinWords)
            {
                int start = text.Length - keyword.Length;
                if (start > 0 && (char.IsLetter(text[start - 1]) || char.IsNumber(text[start - 1]))) continue;
            }
            int count = Placeholders.TextElements(keyword);
            if (delimiter is not { } d) return new SnippetMatch(snippet, count, "");
            return new SnippetMatch(snippet, count + 1, options.Mode == SnippetOptions.DelimiterKeep ? d.ToString() : "");
        }
        return null;
    }
}

/// <summary>What was just typed, for the keyword hook: only as long as the longest keyword needs.</summary>
internal sealed class KeywordBuffer
{
    private string text = "";
    public string Text => text;

    public void Clear() => text = "";

    public void Backspace()
    {
        if (text.Length == 0) return;
        var starts = StringInfo.ParseCombiningCharacters(text);
        text = text[..starts[^1]];
    }

    /// <summary>Adds typed characters; a match empties the buffer.</summary>
    public SnippetMatch? Type(string typed, KeywordTable table, SnippetOptions options)
    {
        if (table.Entries.Count == 0) { text = ""; return null; }
        text += typed;
        int keep = table.Longest + 2; // the keyword, a delimiter, and the character before (for "inside words")
        if (text.Length > keep) text = text[^keep..];
        // Cheap reject: the keyword's last character must be the one just typed (or the one before a delimiter).
        bool immediately = options.Mode == SnippetOptions.Immediately;
        if (immediately ? !table.LastChars.Contains(text[^1]) : text.Length < 2 || !table.LastChars.Contains(text[^2])) return null;
        var match = SnippetMatcher.Match(text, typed, table.Entries, options);
        if (match != null) text = "";
        return match;
    }
}

// ---- Typing and pasting ---------------------------------------------------------------------------------

/// <summary>Puts text into an app through the clipboard (Ctrl+V), then moves the caret back to {cursor}.</summary>
internal static class SnippetPaste
{
    /// <summary>`target`: the window to paste into (given the foreground first), or zero for the one in front.
    /// `restoreClipboard`: keep the paste out of every clipboard history and put the previous clipboard back after.</summary>
    public static void Paste(string text, int caretBack, bool restoreClipboard, double delay, IntPtr target, Dispatcher ui, Action? done = null)
    {
        var previous = restoreClipboard ? ClipboardSnapshot.Take() : null;
        var windowsText = text.ReplaceLineEndings("\r\n"); // classic edit controls need CRLF; ← still counts one per line break
        void Run()
        {
            if (restoreClipboard) ClipboardHistory.CopyTransient(windowsText); else ClipboardHistory.CopyText(windowsText);
            void Pasted()
            {
                if (caretBack > 0) After(ui, 50, () => Native.Paste.SendKey(Win32.VK_LEFT, caretBack, extended: true));
                if (previous == null) { done?.Invoke(); return; }
                // Once the paste has been read.
                After(ui, 350 + delay * 1000 + caretBack / 10.0, () => { previous.Restore(); done?.Invoke(); });
            }
            if (target != IntPtr.Zero) Native.Paste.Into(target, ui, Pasted);
            else { Native.Paste.SendCtrlV(); Pasted(); }
        }
        if (delay > 0) After(ui, delay * 1000, Run); else Run();
    }

    /// <summary>Runs `action` once on the UI thread after `ms` milliseconds.</summary>
    public static void After(Dispatcher ui, double ms, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
    }
}

/// <summary>{selection} on Windows: a Ctrl+C round trip into the app the palette was opened over, with the clipboard
/// put back afterwards and nothing recorded. Terminals are skipped (Ctrl+C there interrupts the running program),
/// and so is everything when nothing is selected (Ctrl+C then leaves the clipboard alone, and the wait times out).
/// UI Automation's TextPattern would avoid the round trip; that's PARITY item 12.</summary>
internal static class SelectionReader
{
    private static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "wt", "mintty", "alacritty", "wezterm-gui",
        "kitty", "Hyper", "Tabby", "putty", "MobaXterm", "ConEmu", "ConEmu64", "FluentTerminal.App", "WarpTerminal", "Warp",
    };

    public static bool IsTerminal(IntPtr hwnd)
    {
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        var path = Processes.ImagePath(pid);
        return path != null && Terminals.Contains(Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Calls `done` with the selected text in `target`, or "" (UI thread; the palette is hidden first).</summary>
    public static void Read(IntPtr target, Dispatcher ui, Action<string> done)
    {
        if (target == IntPtr.Zero || !Win32.IsWindow(target) || IsTerminal(target)) { done(""); return; }
        var previous = ClipboardSnapshot.Take();
        ClipboardHistory.Shared.Ignore(true);
        uint before = Win32.GetClipboardSequenceNumber();
        Native.Paste.Focus(target);
        SnippetPaste.After(ui, 60, () =>
        {
            Native.Paste.SendCtrlC();
            var started = DateTime.UtcNow;
            var poll = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(25) };
            poll.Tick += (_, _) =>
            {
                bool copied = Win32.GetClipboardSequenceNumber() != before;
                if (!copied && (DateTime.UtcNow - started).TotalMilliseconds < 400) return;
                poll.Stop();
                // A moment for the app to finish writing its formats.
                SnippetPaste.After(ui, copied ? 30 : 1, () =>
                {
                    string text = "";
                    try
                    {
                        if (copied)
                        {
                            text = ClipboardHistory.ReadText();
                            previous.Restore();
                        }
                    }
                    finally { ClipboardHistory.Shared.Ignore(false); }
                    done(text);
                });
            };
            poll.Start();
        });
    }
}

/// <summary>Watches typed characters (Native/TypingHook.cs) and replaces a snippet keyword with its text (UI thread).</summary>
internal sealed class SnippetExpander : IDisposable
{
    private readonly TypingHook hook = new();
    private Dispatcher? ui;
    private SnippetOptions options = new();
    private bool expanding;

    /// <summary>A snippet with {argument}s: the palette asks for the values, then pastes it followed by `suffix`.</summary>
    public Action<Snippet, string>? OnNeedsArguments { get; set; }

    public bool IsRunning => hook.IsRunning;

    /// <summary>Installs or removes the hook for `snippetExpansion`, and takes the current options and keywords.</summary>
    public void Configure(SettingsData s, Dispatcher dispatcher)
    {
        if (!s.SnippetExpansion) { hook.Dispose(); return; }
        ui = dispatcher;
        options = s.SnippetOptions;
        hook.Update(KeywordTable.For(SnippetStore.Shared.All), options, options.WindowsDisabledApps());
        if (!hook.IsRunning && !hook.Start(dispatcher, Expand)) Hud.Show("Couldn't watch for snippet keywords (SetWindowsHookEx failed)");
    }

    /// <summary>Snippets were added, changed or removed: new keywords.</summary>
    public void SnippetsChanged()
    {
        if (hook.IsRunning) hook.Update(KeywordTable.For(SnippetStore.Shared.All), options, options.WindowsDisabledApps());
    }

    private void Expand(SnippetMatch m)
    {
        if (expanding || ui is not { } dispatcher) return;
        expanding = true;
        hook.Paused = true;
        void Done()
        {
            expanding = false;
            hook.Paused = false;
            hook.Clear();
        }
        double delay = options.DelaySeconds;
        // Let the keystroke that completed the keyword land first, then replace it.
        SnippetPaste.After(dispatcher, 30, () =>
        {
            if (Win32.FocusIsPasswordBox()) { Done(); return; }
            Native.Paste.SendKey(Win32.VK_BACK, m.Delete);
            var s = m.Snippet;
            if (s.Arguments().Count > 0 && OnNeedsArguments is { } ask)
            {
                // The palette takes the keyboard to ask; let the deletions land in the app first.
                Done();
                SnippetPaste.After(dispatcher, 50 + delay * 1000, () => ask(s, m.Suffix));
                return;
            }
            // While typing there's rarely a selection, and Ctrl+C would copy a whole line in some editors: none is read.
            var r = s.Expanded(SnippetContext.Live()); // before the clipboard is replaced, for {clipboard}
            int back = r.Cursor == null ? 0 : r.AfterCursor + Placeholders.TextElements(m.Suffix);
            SnippetPaste.Paste(r.Text + m.Suffix, back, restoreClipboard: true, delay, IntPtr.Zero, dispatcher, Done);
        });
    }

    public void Dispose() => hook.Dispose();
}
