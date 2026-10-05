// Import from what's on this PC (port of macos/Sources/ImportSources.swift, with Windows' sources): a Raycast export
// (the JSON the Mac imports; .rayconfig files are encrypted with a password, so they aren't read), Flow Launcher's web
// searches, PowerToys Command Palette's bookmarks (PowerToys Run has no user-defined searches), AutoHotkey hotstrings
// (::btw::by the way → snippets), and "Import a File…" for a Raycast export, a CSV of name,url[,keyword] quicklinks or an
// .ahk script. Each source detects itself and says what it would bring before anything is imported; other apps' files
// are only ever read. Duplicates are skipped (the same link, or a snippet with the same text), as on the Mac.
// Not importable, and said so on the page: Windows' clipboard history (Win+V) needs package identity to read, and
// Windows has no system-wide text replacements.
// Formats read from the reference clones: Flow's SearchSource {Title, ActionKeyword, Url with {q}, Enabled} in
// Settings\Plugins\<assembly>\Settings.json (.examples/flow/Plugins/Flow.Launcher.Plugin.WebSearch/SearchSource.cs:7-34,
// .examples/flow/Flow.Launcher.Infrastructure/Storage/PluginJsonStorage.cs:18-26); PowerToys' bookmarks.json {"Data": [{Name,
// Bookmark}]} under BaseSettingsPath("Microsoft.CmdPal") (.examples/powertoys/src/modules/cmdpal/ext/Microsoft.CmdPal.Ext.Bookmark/
// BookmarksCommandProvider.cs:39-41, Persistence/BookmarksData.cs, Persistence/BookmarkData.cs).

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

/// <summary>What an import did: a short status for the card and a line of detail under it (the Mac's ImportOutcome).</summary>
internal sealed record ImportOutcome(string Status, string Detail, bool Ok)
{
    public static ImportOutcome Counts(params (string Noun, int Added, int Existing)[] parts)
    {
        static string N(int c, string noun) => $"{c} {noun}{(c == 1 ? "" : "s")}";
        int added = parts.Sum(p => p.Added);
        var existing = parts.Where(p => p.Existing > 0).Select(p => N(p.Existing, p.Noun)).ToList();
        var addedText = parts.Where(p => p.Added > 0).Select(p => N(p.Added, p.Noun)).ToList();
        if (added == 0) return new("Up to date", existing.Count == 0 ? "Nothing to import" : string.Join(", ", existing) + " already in BetterPalette", true);
        var rest = existing.Count == 0 ? "" : " · " + string.Join(", ", existing) + " already here";
        return new($"{added} added", "Imported " + string.Join(", ", addedText) + rest, true);
    }

    public static ImportOutcome Failed(string why) => new("Couldn't import", why, false);
}

/// <summary>What a parser found: quicklinks and snippets (name, keyword, text).</summary>
internal sealed record ImportItems(List<Quicklink> Quicklinks, List<(string Name, string Keyword, string Text)> Snippets)
{
    public static ImportItems Empty => new(new(), new());
    public bool IsEmpty => Quicklinks.Count == 0 && Snippets.Count == 0;
}

internal sealed record ImportSource(string Id, string Name, string Glyph, Func<string?> Detect, Func<ImportItems> Read);

internal static partial class Importers
{
    // ---- Parsers (pure: text in, items out) -----------------------------------------------------------------

    /// <summary>A Raycast export (Settings → Advanced → Export, as JSON): "quicklinks" [{name, link}] and "snippets" [{name, text, keyword}].
    /// {Query} becomes {argument}; the keyword is the name's last word, as the Mac does.</summary>
    public static ImportItems ParseRaycast(string json)
    {
        var items = ImportItems.Empty;
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return items;
        if (doc.RootElement.TryGetProperty("quicklinks", out var links) && links.ValueKind == JsonValueKind.Array)
        {
            foreach (var q in links.EnumerateArray().Where(q => q.ValueKind == JsonValueKind.Object))
            {
                var name = Str(q, "name");
                var url = Str(q, "link") ?? Str(q, "url");
                if (name == null || url == null) continue;
                url = url.Replace("{Query}", "{argument}", StringComparison.Ordinal).Replace("{query}", "{argument}", StringComparison.Ordinal);
                items.Quicklinks.Add(new Quicklink { Name = name, Url = url, Keyword = name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "" });
            }
        }
        if (doc.RootElement.TryGetProperty("snippets", out var snippets) && snippets.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in snippets.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
            {
                if (Str(s, "name") is { } name && Str(s, "text") is { } text) items.Snippets.Add((name, Str(s, "keyword") ?? "", text));
            }
        }
        return items;
    }

    public static bool LooksLikeRaycast(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object && (doc.RootElement.TryGetProperty("quicklinks", out _) || doc.RootElement.TryGetProperty("snippets", out _));
        }
        catch (JsonException) { return false; }
    }

    /// <summary>name,url[,keyword] per line (quotes trimmed, a header row skipped): the Mac's CSV rule, links and paths only.</summary>
    public static List<Quicklink> ParseCsv(string text)
    {
        var output = new List<Quicklink>();
        foreach (var line in text.Split('\n'))
        {
            var f = line.TrimEnd('\r').Split(',').Select(x => x.Trim().Trim('"').Trim()).ToArray();
            if (f.Length < 2 || f[0].Length == 0) continue;
            var url = f[1];
            bool isLink = url.Contains("://", StringComparison.Ordinal) || url.StartsWith('/') || url.StartsWith('~') || url.StartsWith('%')
                          || (url.Length >= 3 && char.IsAsciiLetter(url[0]) && url[1] == ':' && url[2] is '\\' or '/');
            if (!isLink) continue;
            output.Add(new Quicklink { Name = f[0], Url = url, Keyword = f.Length > 2 ? f[2].ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal) : "" });
        }
        return output;
    }

    /// <summary>Flow Launcher's WebSearch plugin settings: "SearchSources" [{Title, ActionKeyword, Url, Enabled}]. {q} becomes
    /// {argument}; "*" (Flow's global keyword) means no keyword.</summary>
    public static List<Quicklink> ParseFlowWebSearches(string json)
    {
        var output = new List<Quicklink>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!TryGet(doc.RootElement, "SearchSources", out var sources) || sources.ValueKind != JsonValueKind.Array) return output;
        foreach (var s in sources.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
        {
            if (TryGet(s, "Enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) continue;
            var url = TryGet(s, "Url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            var title = TryGet(s, "Title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title)) continue;
            var keyword = TryGet(s, "ActionKeyword", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString()!.Trim() : "";
            if (keyword == "*") keyword = "";
            output.Add(new Quicklink { Name = title.Trim(), Url = url.Trim().Replace("{q}", "{argument}", StringComparison.Ordinal), Keyword = keyword.ToLowerInvariant() });
        }
        return output;
    }

    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_\- ]*)\}")]
    private static partial Regex CmdPalPlaceholder();

    /// <summary>PowerToys Command Palette's bookmarks.json: {"Data": [{Name, Bookmark}]}. Its {placeholders} become
    /// {argument} (one) or {argument name="…"} (several); a GUID in braces isn't one.</summary>
    public static List<Quicklink> ParseCmdPalBookmarks(string json)
    {
        var output = new List<Quicklink>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        if (!TryGet(doc.RootElement, "Data", out var data) || data.ValueKind != JsonValueKind.Array) return output;
        foreach (var b in data.EnumerateArray().Where(b => b.ValueKind == JsonValueKind.Object))
        {
            var name = TryGet(b, "Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!.Trim() : "";
            var target = TryGet(b, "Bookmark", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim() : "";
            if (name.Length == 0 || target.Length == 0) continue;
            var names = CmdPalPlaceholder().Matches(target).Select(m => m.Groups[1].Value).Where(v => !Guid.TryParse(v, out _)).Distinct().ToList();
            var url = names.Count == 1
                ? target.Replace("{" + names[0] + "}", "{argument}", StringComparison.Ordinal)
                : names.Aggregate(target, (u, p) => u.Replace("{" + p + "}", $"{{argument name=\"{p}\"}}", StringComparison.Ordinal));
            output.Add(new Quicklink { Name = name, Url = url });
        }
        return output;
    }

    [GeneratedRegex(@"^:(?<opts>[^:\r\n]*):(?<abbr>.+?)::(?<text>.*)$")]
    private static partial Regex Hotstring();

    /// <summary>AutoHotkey (v1 and v2) auto-replace hotstrings: `::btw::by the way`, `:*:]d::text`, and a ( … ) continuation
    /// section on the lines after `::sig::`. Hotstrings that run code (the X option, or a body that's a command) are skipped.
    /// Escapes (`n `t `; ``) and {Enter} / {Tab} / {!}-style keys become text; the abbreviation becomes the keyword.</summary>
    public static List<(string Name, string Keyword, string Text)> ParseAutoHotkey(string script)
    {
        var output = new List<(string, string, string)>();
        var lines = script.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        bool inComment = false;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("/*", StringComparison.Ordinal)) inComment = true;
            if (inComment) { if (line.Contains("*/", StringComparison.Ordinal)) inComment = false; continue; }
            var m = Hotstring().Match(line);
            if (!m.Success) continue;
            var opts = m.Groups["opts"].Value.ToUpperInvariant();
            if (opts.Contains('X')) continue; // runs code
            bool raw = opts.Contains('R') || opts.Contains('T');
            var abbr = m.Groups["abbr"].Value;
            var text = m.Groups["text"].Value;
            if (text.Trim().StartsWith('{') && text.Trim().TrimStart('{').Trim().Length == 0) continue; // v2: `::btw:: {` opens a function body
            if (text.Trim().Length == 0)
            {
                // A continuation section: "(" … ")" on the following lines; anything else is code (Send, a function).
                if (i + 1 >= lines.Length || !lines[i + 1].Trim().StartsWith('(')) continue;
                var body = new List<string>();
                int j = i + 2;
                for (; j < lines.Length && !lines[j].Trim().StartsWith(')'); j++) body.Add(lines[j]);
                if (j >= lines.Length) continue;
                var indent = body.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
                text = string.Join("\n", body.Select(l => l.Length >= indent ? l[indent..] : l.TrimStart()));
                i = j;
                output.Add((abbr, abbr, raw ? text : Unescape(text, stripComment: false)));
                continue;
            }
            if (!raw) text = Unescape(text, stripComment: true);
            else text = text.TrimEnd();
            if (text.Length == 0) continue;
            output.Add((abbr, abbr, text));
        }
        return output;
    }

    private static readonly (string Key, string Text)[] AhkKeys =
    {
        ("{Enter}", "\n"), ("{Tab}", "\t"), ("{Space}", " "), ("{!}", "!"), ("{#}", "#"), ("{+}", "+"), ("{^}", "^"), ("{{}", "{"), ("{}}", "}"),
    };

    private static string Unescape(string text, bool stripComment)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '`' && i + 1 < text.Length)
            {
                char e = text[++i];
                sb.Append(e switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 's' => ' ', _ => e });
                continue;
            }
            // " ;" starts a comment on a single-line hotstring.
            if (stripComment && c == ';' && i > 0 && text[i - 1] is ' ' or '\t') { while (sb.Length > 0 && sb[^1] is ' ' or '\t') sb.Length--; break; }
            sb.Append(c);
        }
        var output = sb.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (var (key, value) in AhkKeys) output = output.Replace(key, value, StringComparison.OrdinalIgnoreCase);
        return output.TrimEnd(' ', '\t');
    }

    private static string? Str(JsonElement o, string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A property, matched case-insensitively (Flow and PowerToys write PascalCase; hand edits may not).</summary>
    private static bool TryGet(JsonElement o, string key, out JsonElement value)
    {
        value = default;
        if (o.ValueKind != JsonValueKind.Object) return false;
        foreach (var p in o.EnumerateObject())
        {
            if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        }
        return false;
    }

    // ---- Merging --------------------------------------------------------------------------------------------

    /// <summary>"https://www.google.com/search?q=" and "google.com/search?q=" are the same search (the Mac's sameSearch).</summary>
    public static bool SameSearch(string a, string b) => Normalize(a) == Normalize(b);

    private static string Normalize(string url)
    {
        var u = url.Trim().ToLowerInvariant();
        foreach (var p in new[] { "https://", "http://", "www." }) if (u.StartsWith(p, StringComparison.Ordinal)) u = u[p.Length..];
        if (u.StartsWith("www.", StringComparison.Ordinal)) u = u[4..];
        return u.TrimEnd('/');
    }

    /// <summary>Adds what's new to `settings` (quicklinks) and `store` (snippets); the caller saves the settings.</summary>
    public static ImportOutcome Merge(ImportItems items, SettingsData settings, SnippetStore store)
    {
        int links = 0, linksHad = 0, snippets = 0, snippetsHad = 0;
        foreach (var q in items.Quicklinks)
        {
            if (settings.Quicklinks.Any(x => SameSearch(x.Url, q.Url))) { linksHad++; continue; }
            // A keyword another quicklink already has stays with that one.
            if (q.Keyword.Length > 0 && settings.Quicklinks.Any(x => string.Equals(x.Keyword, q.Keyword, StringComparison.OrdinalIgnoreCase))) q.Keyword = "";
            settings.Quicklinks.Add(q);
            links++;
        }
        foreach (var (name, keyword, text) in items.Snippets)
        {
            var normalized = text.ReplaceLineEndings("\n");
            if (store.All.Any(s => s.Text == normalized)) { snippetsHad++; continue; }
            var key = keyword.Length > 0 && store.All.Any(s => string.Equals(s.Keyword, keyword, StringComparison.Ordinal)) ? "" : keyword;
            store.Add(name.Length > 60 ? name[..60] : name, normalized, key);
            snippets++;
        }
        var parts = new List<(string, int, int)>();
        if (items.Quicklinks.Count > 0 || items.Snippets.Count == 0) parts.Add(("quicklink", links, linksHad));
        if (items.Snippets.Count > 0) parts.Add(("snippet", snippets, snippetsHad));
        return ImportOutcome.Counts(parts.ToArray());
    }

    /// <summary>Imports into the live settings and snippets.json.</summary>
    public static ImportOutcome Apply(ImportItems items)
    {
        var next = Settings.Data.Clone();
        var outcome = Merge(items, next, SnippetStore.Shared);
        if (next.Quicklinks.Count != Settings.Data.Quicklinks.Count) Settings.Update(next);
        return outcome;
    }

    // ---- Sources on this PC ---------------------------------------------------------------------------------

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static IReadOnlyList<ImportSource> All => new[] { Raycast, Flow, CmdPal, AutoHotkey };

    /// <summary>A Raycast JSON export on the Desktop or in Downloads (the newest).</summary>
    public static string? RaycastFile() =>
        new[] { Path.Combine(Home, "Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(Home, "Downloads") }
            .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(d => SafeFiles(d, "raycast*.json"))
            .Where(f => { try { return LooksLikeRaycast(ReadShared(f)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } })
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    private static readonly ImportSource Raycast = new("raycast", "Raycast", "",
        () => RaycastFile() is { } f ? Describe(ParseRaycast(ReadShared(f))) + " · " + Path.GetFileName(f) : null,
        () => RaycastFile() is { } f ? ParseRaycast(ReadShared(f)) : ImportItems.Empty);

    /// <summary>Flow Launcher's WebSearch settings: roaming (%APPDATA%\FlowLauncher) or a portable install's UserData.</summary>
    public static string? FlowFile()
    {
        var roots = new List<string> { Path.Combine(AppData, "FlowLauncher") };
        var local = Path.Combine(LocalAppData, "FlowLauncher");
        if (Directory.Exists(local)) roots.AddRange(SafeDirectories(local, "app-*").OrderDescending(StringComparer.OrdinalIgnoreCase).Select(d => Path.Combine(d, "UserData")));
        return roots.Select(r => Path.Combine(r, @"Settings\Plugins\Flow.Launcher.Plugin.WebSearch\Settings.json")).FirstOrDefault(File.Exists);
    }

    private static readonly ImportSource Flow = new("flow", "Flow Launcher", "",
        () => FlowFile() is { } f && ParseFlowWebSearches(ReadShared(f)) is { Count: > 0 } list ? $"{N(list.Count, "web search", "web searches")} → quicklinks" : null,
        () => FlowFile() is { } f ? new ImportItems(ParseFlowWebSearches(ReadShared(f)), new()) : ImportItems.Empty);

    /// <summary>PowerToys Command Palette's bookmarks: its package's LocalState, or %LOCALAPPDATA%\Microsoft.CmdPal unpackaged.</summary>
    public static string? CmdPalFile()
    {
        var candidates = new List<string> { Path.Combine(LocalAppData, "Microsoft.CmdPal", "bookmarks.json") };
        var packages = Path.Combine(LocalAppData, "Packages");
        if (Directory.Exists(packages)) candidates.AddRange(SafeDirectories(packages, "Microsoft.CommandPalette*").Select(d => Path.Combine(d, "LocalState", "bookmarks.json")));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static readonly ImportSource CmdPal = new("powertoys", "PowerToys Command Palette", "",
        () => CmdPalFile() is { } f && ParseCmdPalBookmarks(ReadShared(f)) is { Count: > 0 } list ? $"{N(list.Count, "bookmark", "bookmarks")} → quicklinks" : null,
        () => CmdPalFile() is { } f ? new ImportItems(ParseCmdPalBookmarks(ReadShared(f)), new()) : ImportItems.Empty);

    /// <summary>AutoHotkey scripts where people keep them: Documents\AutoHotkey.ahk (v1's default), Documents\AutoHotkey\*.ahk,
    /// and the Startup folder.</summary>
    public static List<string> AutoHotkeyFiles()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var files = new List<string>();
        foreach (var dir in new[] { docs, Path.Combine(docs, "AutoHotkey"), Environment.GetFolderPath(Environment.SpecialFolder.Startup) })
        {
            if (Directory.Exists(dir)) files.AddRange(SafeFiles(dir, "*.ahk"));
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly ImportSource AutoHotkey = new("autohotkey", "AutoHotkey hotstrings", "",
        () =>
        {
            var files = AutoHotkeyFiles();
            int n = files.Sum(f => ParseAutoHotkey(ReadShared(f)).Count);
            return n == 0 ? null : $"{N(n, "hotstring", "hotstrings")} in {N(files.Count, "script", "scripts")} → snippets (keywords expand as you type)";
        },
        () => new ImportItems(new(), AutoHotkeyFiles().SelectMany(f => ParseAutoHotkey(ReadShared(f))).ToList()));

    /// <summary>"Import a File…": works out what the file is (the Mac's importFile).</summary>
    public static ImportItems? ReadFile(string path, out string? problem)
    {
        problem = null;
        string text;
        try { text = ReadShared(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = "Couldn't read " + Path.GetFileName(path); return null; }
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (ext == ".rayconfig") { problem = "A .rayconfig is encrypted: in Raycast, export again and choose JSON, or import on the Mac"; return null; }
            if ((ext == ".json" || text.TrimStart().StartsWith('{')) && LooksLikeRaycast(text)) return ParseRaycast(text);
            if (ext == ".json" && text.Contains("SearchSources", StringComparison.OrdinalIgnoreCase)) return new(ParseFlowWebSearches(text), new());
            if (ext == ".json" && text.Contains("\"Bookmark\"", StringComparison.OrdinalIgnoreCase)) return new(ParseCmdPalBookmarks(text), new());
            if (ext == ".ahk" || ext == ".ah2") return new(new(), ParseAutoHotkey(text));
            if (ext is ".csv" or ".txt" && ParseCsv(text) is { Count: > 0 } links) return new(links, new());
        }
        catch (JsonException) { problem = "That JSON couldn't be read"; return null; }
        problem = "Not a known format. Supported: a Raycast export (.json), Flow Launcher's WebSearch Settings.json, PowerToys' bookmarks.json, an AutoHotkey script (.ahk), a CSV of name,url,keyword";
        return null;
    }

    private static string Describe(ImportItems items) => $"{N(items.Quicklinks.Count, "quicklink", "quicklinks")} · {N(items.Snippets.Count, "snippet", "snippets")}";

    private static string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>Reads another app's file without locking it (it may be running and writing it).</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 8 * 1024 * 1024) throw new IOException("too large");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeDirectories(string dir, string pattern)
    {
        try { return Directory.EnumerateDirectories(dir, pattern).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static string? SafeDetect(ImportSource s)
    {
        try { return s.Detect(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // ---- UI: the cards (Settings → Import and the welcome tour) ---------------------------------------------

    /// <summary>A card per source found on this PC (Import), "Import a File…", and what can't be imported. Detection reads a
    /// few small files: it runs off the UI thread and the cards appear when it's done.</summary>
    public static FrameworkElement BuildList(Window owner)
    {
        var panel = new StackPanel();
        var status = new TextBlock { Text = "Looking for Raycast, Flow Launcher, PowerToys and AutoHotkey data…", Margin = new Thickness(2, 0, 0, 8) };
        status.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
        panel.Children.Add(status);
        var found = new StackPanel();
        panel.Children.Add(found);
        panel.Children.Add(FileCard(owner));
        var note = new SettingsCard
        {
            Header = "Not importable on Windows", Icon = "", Keywords = "win+v clipboard history text replacement",
            Description = "Windows' own clipboard history (Win+V) can only be read by packaged apps, so it can't be brought over; BetterPalette keeps its own from now on. Windows has no system-wide text replacements; AutoHotkey hotstrings are imported above.",
        };
        panel.Children.Add(note);
        // Test runs don't look at other apps' files.
        Task.Run(() => All.Where(_ => !Settings.IsTestRun).Select(s => (Source: s, Detail: SafeDetect(s))).Where(x => x.Detail != null).ToList()).ContinueWith(t =>
        {
            var list = t.IsCompletedSuccessfully ? t.Result : new();
            status.Text = list.Count == 0 ? "No Raycast export, Flow Launcher web searches, PowerToys bookmarks or AutoHotkey hotstrings found on this PC." : "Found on this PC. Nothing is changed in the other apps.";
            foreach (var (source, detail) in list) found.Children.Add(SourceCard(source, detail!));
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return panel;
    }

    private static SettingsCard SourceCard(ImportSource source, string detail)
    {
        var button = new Button { Content = "Import", MinWidth = 96 };
        button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var card = new SettingsCard { Header = source.Name, Icon = source.Glyph, Description = detail, Keywords = "import " + source.Id, Content = button };
        button.Click += (_, _) =>
        {
            ImportOutcome outcome;
            try { var items = source.Read(); outcome = items.IsEmpty ? ImportOutcome.Counts(("item", 0, 0)) : Apply(items); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { outcome = ImportOutcome.Failed(e.Message); }
            Show(card, button, outcome);
        };
        return card;
    }

    private static SettingsCard FileCard(Window owner)
    {
        var button = new Button { Content = "Choose File…", MinWidth = 120 };
        var card = new SettingsCard
        {
            Header = "Import a File…", Icon = "", Keywords = "import file csv raycast json ahk autohotkey rayconfig export aliases hotkeys settings snippets quicklinks restore merge",
            Description = "A BetterPalette export (snippets, quicklinks or settings), a Raycast export (.json, with its aliases and hotkeys), a CSV of name,url,keyword links, an AutoHotkey script, or Flow Launcher's or PowerToys' settings file. We'll work out which. What you already have is kept.",
            Content = button,
        };
        button.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import into BetterPalette", CheckFileExists = true,
                Filter = "Supported files (*.json;*.csv;*.ahk;*.ah2;*.txt;*.rayconfig)|*.json;*.csv;*.ahk;*.ah2;*.txt;*.rayconfig|All files (*.*)|*.*",
                InitialDirectory = Path.Combine(Home, "Desktop"),
            };
            if (dialog.ShowDialog(owner) != true) return;
            // A BetterPalette export, or a Raycast export with its aliases and hotkeys (Exchange.cs).
            if (Exchange.ImportFile(dialog.FileName) is { } exchanged) { Show(card, null, exchanged); return; }
            var items = ReadFile(dialog.FileName, out var problem);
            Show(card, null, items == null ? ImportOutcome.Failed(problem ?? "Couldn't read it") : items.IsEmpty ? ImportOutcome.Counts(("item", 0, 0)) : Apply(items));
        };
        return card;
    }

    private static void Show(SettingsCard card, Button? button, ImportOutcome outcome)
    {
        card.Description = $"{(outcome.Ok ? "✓" : "⚠")} {outcome.Status}: {outcome.Detail}";
        if (button != null && outcome.Ok) { button.IsEnabled = false; button.Content = outcome.Status; }
    }
}
