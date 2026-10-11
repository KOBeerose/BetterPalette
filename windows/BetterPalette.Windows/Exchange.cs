// Export and import (ROADMAP 5.15).
//
// Export writes one JSON file: {"betterPalette": "snippets" | "quicklinks" | "settings", "version": 1, …} with the
// snippets (snippets.json's own shape), the quicklinks (settings.json's), or every setting. No secret is ever in it:
// the AI key, MCP servers' environments and extension preferences live in secrets.dat (DPAPI) and the clipboard in its
// own sealed store, none of which is read here; and anything in the settings that is named like a secret (env, token,
// apiKey, password…) is dropped anyway, as are credentials inside the AI endpoint's URL.
//
// Import ("Import a File…", Import.cs) merges and never replaces: a quicklink to the same link or a snippet with the
// same text is skipped, a keyword, alias or hotkey that's taken stays with its owner. A settings file also brings its
// preferences (toggles and choices); lists and tables only gain what's missing. A managed policy still wins
// (Settings.Update). settings.json is copied to settings.json.before-import first.
//
// A Raycast export (JSON) also brings command aliases and hotkeys, in both shapes seen in the reference importers:
//   builtin_package_rootSearch.rootSearch [{key, path, hotkey: "Command-Shift-9", alias | searchTerms}]
//     (.examples/supercmd/src/main/raycast-config-import.ts:63-69, 425-461)
//   settings.commands [{id, alias, windowsHotkey | macosHotkey: {kind: {type: "SingleStep", shortcut: {modifiers, key: {code}}}}}]
//     (.examples/asyar/asyar-launcher/src-tauri/src/raycast_import/mod.rs:469-503, 815-850)
// Key codes are macOS virtual key codes in both. ⌘ and ⌃ become Ctrl, ⌥ Alt, Meta (a Windows hotkey) Win. A hotkey that
// would come out as Ctrl or Ctrl+Shift with a plain key is skipped: as a global hotkey it would take Ctrl+C or
// Ctrl+Shift+T away from every app. Only commands that exist here get one: apps by name, quicklinks, and the few
// built-ins both have.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static class Exchange
{
    public enum Kind { Snippets, Quicklinks, Settings }

    public const string Marker = "betterPalette";
    public const string ExportHint = "Snippets, quicklinks, or every setting as a JSON file. Never in it: the AI key, MCP servers' environments, extension preferences, the clipboard. Bring one back with Import a File… above: what you already have is kept.";

    /// <summary>The commands and apps on this PC, for matching Raycast's aliases and hotkeys (set by the Settings window).</summary>
    public static Func<IReadOnlyList<Hit>>? Catalog { get; set; }

    public static string DefaultFileName(Kind kind, DateTime now) => $"BetterPalette {kind.ToString().ToLowerInvariant()} {now:yyyy-MM-dd}.json";

    // ---- Export -----------------------------------------------------------------------------------------------

    public static string Export(Kind kind, SettingsData settings, IReadOnlyList<Snippet> snippets)
    {
        var root = new JsonObject
        {
            [Marker] = kind.ToString().ToLowerInvariant(),
            ["version"] = 1,
            ["exported"] = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        switch (kind)
        {
            case Kind.Snippets:
                root["snippets"] = JsonNode.Parse(SnippetStore.Encode(snippets));
                break;
            case Kind.Quicklinks:
                root["quicklinks"] = JsonSerializer.SerializeToNode(settings.Quicklinks, Settings.Json);
                break;
            default:
                // The user's own values (not what a managed policy lays over them), as settings.json has them.
                var node = JsonSerializer.SerializeToNode(ManagedOverlay.Current.ForFile(settings), Settings.Json) as JsonObject ?? new JsonObject();
                Scrub(node);
                root["settings"] = node;
                break;
        }
        return root.ToJsonString(Settings.Json);
    }

    /// <summary>A scheduled backup (ScheduledExport.cs): the settings export with the snippets beside it, in one file that
    /// Import a File… reads back on either OS.</summary>
    public static string ExportBackup(SettingsData settings, IReadOnlyList<Snippet> snippets)
    {
        var root = (JsonObject)JsonNode.Parse(Export(Kind.Settings, settings, snippets))!;
        root["snippets"] = JsonNode.Parse(SnippetStore.Encode(snippets));
        return root.ToJsonString(Settings.Json);
    }

    private static readonly HashSet<string> SecretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "env", "environment", "apiKey", "api_key", "aiKey", "aiApiKey", "token", "accessToken", "refreshToken", "secret", "secrets", "password",
        "authorization", "credentials", "extensionPreferences",
    };

    /// <summary>Removes anything named like a secret, at any depth, and credentials inside a URL setting.</summary>
    internal static void Scrub(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            foreach (var key in o.Select(p => p.Key).ToList())
            {
                if (SecretNames.Contains(key)) { o.Remove(key); continue; }
                if (key.EndsWith("BaseURL", StringComparison.OrdinalIgnoreCase) && o[key] is JsonValue v && v.TryGetValue<string>(out var text) && text.Contains('@')
                    && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0)
                {
                    o[key] = new UriBuilder(uri) { UserName = "", Password = "" }.Uri.ToString();
                    continue;
                }
                Scrub(o[key]);
            }
        }
        else if (node is JsonArray a)
        {
            foreach (var item in a) Scrub(item);
        }
    }

    // ---- Import -----------------------------------------------------------------------------------------------

    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>What a file would change. `Settings` is the merged settings to apply (null: unchanged).</summary>
    internal sealed record Result(ImportOutcome Outcome, SettingsData? Settings);

    /// <summary>"Import a File…": a BetterPalette export, or a Raycast export with its aliases and hotkeys; null when the
    /// file is neither (the other importers get it). Applies to the live settings and snippets.</summary>
    public static ImportOutcome? ImportFile(string path)
    {
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 8 * 1024 * 1024 || !string.Equals(info.Extension, ".json", StringComparison.OrdinalIgnoreCase)) return null;
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        Result? result;
        try { result = Import(text, Settings.Data, SnippetStore.Shared, Catalog?.Invoke() ?? Array.Empty<Hit>()); }
        catch (JsonException) { return null; }
        if (result == null) return null;
        if (result.Settings is { } next)
        {
            try
            {
                var file = Path.Combine(Settings.Directory, "settings.json");
                if (File.Exists(file)) File.Copy(file, file + ".before-import", overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Settings.Update(next);
        }
        return result.Outcome;
    }

    /// <summary>The merge itself: reads `json`, adds snippets to `store`, and returns the settings to apply. Pure apart
    /// from `store` (the self-test passes its own).</summary>
    internal static Result? Import(string json, SettingsData current, SnippetStore store, IReadOnlyList<Hit> catalog)
    {
        if (JsonNode.Parse(json, documentOptions: Lenient) is not JsonObject root) return null;
        var next = current.Clone();
        var parts = new List<Part>();
        var notes = new List<string>();
        bool changed = false;

        if (root[Marker] is JsonValue marker && marker.TryGetValue<string>(out var kind))
        {
            if (root["snippets"] is JsonArray snippets) parts.Add(MergeSnippets(SnippetStore.Decode(snippets.ToJsonString()), store));
            if (root["quicklinks"] is JsonArray links)
            {
                var part = MergeQuicklinks(links.Deserialize<List<Quicklink>>(Settings.Json) ?? new(), next);
                changed |= part.Added > 0;
                parts.Add(part);
            }
            if (kind == "settings" && root["settings"] is JsonObject incoming)
            {
                var (merged, count, linkPart) = MergeSettings(next, incoming);
                next = merged;
                changed |= count > 0 || linkPart.Added > 0;
                parts.Add(linkPart);
                parts.Add(new Part("setting", "settings", count, 0));
            }
            if (parts.Count == 0) return new Result(ImportOutcome.Failed("That BetterPalette file has nothing to import"), null);
        }
        else if (LooksLikeRaycast(root))
        {
            var items = Importers.ParseRaycast(Flattened(root).ToJsonString());
            var before = next.Quicklinks.Count;
            var existingSnippets = store.All.Count;
            Importers.Merge(items, next, store);
            int addedLinks = next.Quicklinks.Count - before, addedSnippets = store.All.Count - existingSnippets;
            changed |= addedLinks > 0;
            if (items.Quicklinks.Count > 0) parts.Add(new Part("quicklink", "quicklinks", addedLinks, items.Quicklinks.Count - addedLinks));
            if (items.Snippets.Count > 0) parts.Add(new Part("snippet", "snippets", addedSnippets, items.Snippets.Count - addedSnippets));
            var custom = RaycastCustomizations.Parse(root);
            var applied = RaycastCustomizations.Apply(custom, next, catalog);
            changed |= applied.Aliases.Added + applied.Hotkeys.Added > 0;
            if (custom.Any(c => c.Alias != null)) parts.Add(applied.Aliases);
            if (custom.Any(c => c.HotkeyGiven)) parts.Add(applied.Hotkeys);
            if (applied.Unmatched > 0) notes.Add($"{applied.Unmatched} for commands that aren't here");
            if (applied.Unusable > 0) notes.Add($"{applied.Unusable} hotkey{(applied.Unusable == 1 ? "" : "s")} that can't be a Windows hotkey");
            if (parts.Count == 0) return null;
        }
        else
        {
            return null;
        }
        return new Result(Summary(parts, notes), changed ? next : null);
    }

    internal sealed record Part(string One, string Many, int Added, int Existing)
    {
        public string Text(int n) => $"{n} {(n == 1 ? One : Many)}";
    }

    private static ImportOutcome Summary(List<Part> parts, List<string> notes)
    {
        int added = parts.Sum(p => p.Added);
        var addedText = parts.Where(p => p.Added > 0).Select(p => p.Text(p.Added)).ToList();
        var existing = parts.Where(p => p.Existing > 0).Select(p => p.Text(p.Existing)).ToList();
        var tail = (existing.Count == 0 ? "" : " · " + string.Join(", ", existing) + " already here") + (notes.Count == 0 ? "" : " · skipped " + string.Join(", ", notes));
        if (added == 0) return new("Up to date", ("Nothing new" + tail).Trim(), true);
        return new($"{added} added", "Imported " + string.Join(", ", addedText) + tail, true);
    }

    private static Part MergeSnippets(List<Snippet> incoming, SnippetStore store)
    {
        int added = 0, had = 0;
        foreach (var s in incoming.Where(s => s.Text.Length > 0))
        {
            var text = s.Text.ReplaceLineEndings("\n");
            if (store.All.Any(x => x.Text == text)) { had++; continue; }
            var keyword = s.Keyword.Length > 0 && store.All.Any(x => string.Equals(x.Keyword, s.Keyword, StringComparison.Ordinal)) ? "" : s.Keyword;
            store.Put(s with { Id = store.Find(s.Id) == null ? s.Id : Guid.NewGuid(), Text = text, Keyword = keyword });
            added++;
        }
        return new Part("snippet", "snippets", added, had);
    }

    private static Part MergeQuicklinks(List<Quicklink> incoming, SettingsData settings)
    {
        int added = 0, had = 0;
        foreach (var q in incoming.Where(q => !string.IsNullOrWhiteSpace(q.Name) && !string.IsNullOrWhiteSpace(q.Url)))
        {
            if (settings.Quicklinks.Any(x => Importers.SameSearch(x.Url, q.Url))) { had++; continue; }
            var copy = q.Clone();
            if (settings.Quicklinks.Any(x => x.Id == copy.Id)) copy.Id = Guid.NewGuid();
            if (copy.Keyword.Length > 0 && settings.Quicklinks.Any(x => string.Equals(x.Keyword, copy.Keyword, StringComparison.OrdinalIgnoreCase))) copy.Keyword = "";
            settings.Quicklinks.Add(copy);
            added++;
        }
        return new Part("quicklink", "quicklinks", added, had);
    }

    // ---- Settings merge ---------------------------------------------------------------------------------------

    /// <summary>Tables that only gain missing keys (what's here wins); those marked true hold lists, which are united.</summary>
    private static readonly Dictionary<string, bool> Tables = new(StringComparer.Ordinal)
    {
        ["aliases"] = false, ["windowsCommandHotkeys"] = false, ["commandHotkeys"] = false, ["queryPins"] = false, ["autoQuit"] = false,
        ["windowsDisplayPresets"] = false, ["keywords"] = true, ["menuPins"] = true, ["extensionPins"] = true,
    };

    /// <summary>Where this window sits or what this PC has seen: not something another PC's file should set.</summary>
    private static readonly HashSet<string> NotImported = new(StringComparer.Ordinal) { "palettePosition", "onboardingDone" };

    /// <summary>Lists of records: the field that says two are the same.</summary>
    private static readonly Dictionary<string, string> RecordLists = new(StringComparer.Ordinal)
    {
        ["favorites"] = "action", ["customLayouts"] = "name", ["aiCommands"] = "name", ["agents"] = "name", ["mcpServers"] = "name",
    };

    /// <summary>`incoming` (a settings export) merged into `current`: the merged settings, how many settings changed, and
    /// the quicklinks' own count.</summary>
    internal static (SettingsData Merged, int Changed, Part Quicklinks) MergeSettings(SettingsData current, JsonObject incoming)
    {
        incoming = (JsonObject)incoming.DeepClone();
        Scrub(incoming); // a hand-edited file can't bring secrets in either
        Settings.Migrate(incoming);
        var mine = JsonSerializer.SerializeToNode(current, Settings.Json) as JsonObject ?? new JsonObject();
        int changed = 0;
        var links = new Part("quicklink", "quicklinks", 0, 0);
        var hotkeysInUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { current.Hotkey };
        if (current.ClipboardHotkey is { Length: > 0 } clip) hotkeysInUse.Add(clip);
        foreach (var h in current.CommandHotkeys.Values) hotkeysInUse.Add(h);

        foreach (var (key, value) in incoming)
        {
            if (value == null || NotImported.Contains(key)) continue;
            if (key == "quicklinks")
            {
                if (value is JsonArray array) links = MergeQuicklinks(array.Deserialize<List<Quicklink>>(Settings.Json) ?? new(), current);
                continue;
            }
            var before = mine[key]?.ToJsonString();
            if (Tables.TryGetValue(key, out bool lists) && value is JsonObject table)
            {
                var target = mine[key] as JsonObject ?? new JsonObject();
                foreach (var (name, entry) in table)
                {
                    if (entry == null) continue;
                    if (!target.ContainsKey(name))
                    {
                        if (key == "windowsCommandHotkeys" && !(entry is JsonValue hv && hv.TryGetValue<string>(out var hotkey) && hotkeysInUse.Add(hotkey))) continue;
                        target[name] = entry.DeepClone();
                    }
                    else if (lists && target[name] is JsonArray have && entry is JsonArray more) Unite(have, more, null);
                }
                if (target.Parent == null) mine[key] = target;
            }
            else if (value is JsonArray list)
            {
                var target = mine[key] as JsonArray ?? new JsonArray();
                Unite(target, list, RecordLists.GetValueOrDefault(key));
                if (target.Parent == null) mine[key] = target;
            }
            else
            {
                mine[key] = value.DeepClone(); // a preference, or a group of them (snippetOptions): the file's
            }
            if (mine[key]?.ToJsonString() != before) changed++;
        }

        var merged = mine.Deserialize<SettingsData>(Settings.Json) ?? current;
        merged.Quicklinks = current.Quicklinks; // merged above, in place
        var keywords = SettingsData.DefaultKeywords();
        foreach (var (mode, words) in merged.Keywords) keywords[mode] = words;
        merged.Keywords = keywords;
        return (merged, changed, links);
    }

    /// <summary>Appends what `target` doesn't have: records by `identity` (or their id), anything else by value.</summary>
    private static void Unite(JsonArray target, JsonArray more, string? identity)
    {
        static string? Field(JsonNode? n, string name) => n is JsonObject o && o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        string Identity(JsonNode? n) => (identity != null ? Field(n, identity) : null) ?? Field(n, "id") ?? n?.ToJsonString() ?? "null";
        var seen = target.Select(Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in more)
        {
            if (item != null && seen.Add(Identity(item))) target.Add(item.DeepClone());
        }
    }

    // ---- Raycast ----------------------------------------------------------------------------------------------

    private static bool LooksLikeRaycast(JsonObject root) =>
        root.ContainsKey("quicklinks") || root.ContainsKey("snippets") || root.ContainsKey("commands") || root["settings"] is JsonObject { } s && s.ContainsKey("commands")
        || root.Any(p => p.Key.StartsWith("builtin_package_", StringComparison.Ordinal));

    /// <summary>{"quicklinks": […], "snippets": […]} from wherever the export keeps them, for Importers.ParseRaycast.</summary>
    private static JsonObject Flattened(JsonObject root)
    {
        static JsonNode? Either(JsonNode? a, JsonNode? b) => (a as JsonArray ?? b as JsonArray)?.DeepClone();
        var output = new JsonObject();
        if (Either(root["quicklinks"] is JsonObject q ? q["quicklinks"] : root["quicklinks"], (root["builtin_package_quicklinks"] as JsonObject)?["quicklinks"]) is { } links) output["quicklinks"] = links;
        if (Either(root["snippets"] is JsonObject s ? s["snippets"] : root["snippets"], (root["builtin_package_snippets"] as JsonObject)?["snippets"]) is { } snippets)
        {
            // The newer export names a snippet's name "title".
            foreach (var snippet in ((JsonArray)snippets).OfType<JsonObject>())
            {
                if (!snippet.ContainsKey("name") && snippet["title"] is { } title) snippet["name"] = title.DeepClone();
            }
            output["snippets"] = snippets;
        }
        return output;
    }
}

/// <summary>One command's alias and hotkey in a Raycast export. `Hotkey` is in this app's form ("Ctrl+Alt+V"), null when
/// there was none or it can't be one here (`HotkeyGiven` tells which).</summary>
internal sealed record RaycastCustomization(string Key, string Path, string? Alias, string? Hotkey, bool HotkeyGiven);

internal static class RaycastCustomizations
{
    private const string AppPrefix = "c:r:applications::*::application::=::", QuicklinkPrefix = "c:r:quicklinks::*::quicklink::=::";

    /// <summary>The built-in commands both apps have (.examples/supercmd/src/main/raycast-config-import.ts:208-217).</summary>
    private static readonly Dictionary<string, string> BuiltIns = new(StringComparer.Ordinal)
    {
        ["builtin_command_clipboardHistory"] = "cmd:clipboard",
        ["builtin_command_searchEmoji"] = "cmd:emoji",
        ["builtin_command_lockScreen"] = "sys:lock",
    };

    public static List<RaycastCustomization> Parse(JsonObject root)
    {
        static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
        var output = new List<RaycastCustomization>();
        // Quicklinks are addressed by their Raycast id: their names, to find them here once imported.
        var linkNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var links = (root["quicklinks"] as JsonObject)?["quicklinks"] as JsonArray ?? root["quicklinks"] as JsonArray ?? (root["builtin_package_quicklinks"] as JsonObject)?["quicklinks"] as JsonArray;
        foreach (var q in links?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var linkId = Str(q, "id") is { Length: > 0 } i ? i : Str(q, "uuid");
            if (linkId.Length > 0 && Str(q, "name").Length > 0) linkNames[linkId] = Str(q, "name");
        }
        // The older export: rootSearch records.
        if ((root["builtin_package_rootSearch"] as JsonObject)?["rootSearch"] is JsonArray records)
        {
            foreach (var r in records.OfType<JsonObject>())
            {
                var raw = Str(r, "hotkey");
                var alias = CleanAlias(Str(r, "alias") is { Length: > 0 } a ? a : SingleTerm(Str(r, "searchTerms")));
                if (raw.Length == 0 && alias == null) continue;
                output.Add(new(Str(r, "key"), Str(r, "path"), alias, raw.Length == 0 ? null : DecodeClassic(raw), raw.Length > 0));
            }
        }
        // The newer one: commands with an id.
        var commands = (root["settings"] as JsonObject)?["commands"] as JsonArray ?? root["commands"] as JsonArray;
        if (commands != null)
        {
            foreach (var c in commands.OfType<JsonObject>())
            {
                var alias = CleanAlias(Str(c, "alias"));
                bool windows = c["windowsHotkey"] is JsonObject;
                var hotkey = c["windowsHotkey"] as JsonObject ?? c["macosHotkey"] as JsonObject;
                if (hotkey == null && alias == null) continue;
                var id = Str(c, "id");
                var path = id.StartsWith(AppPrefix, StringComparison.Ordinal) ? id[AppPrefix.Length..]
                    : id.StartsWith(QuicklinkPrefix, StringComparison.Ordinal) ? linkNames.GetValueOrDefault(id[QuicklinkPrefix.Length..], "") : "";
                output.Add(new(id, path, alias, hotkey == null ? null : DecodeStructured(hotkey, windows), hotkey != null));
            }
        }
        return output;
    }

    private static string? CleanAlias(string? alias)
    {
        var a = alias?.Trim() ?? "";
        return a.Length is > 0 and <= 20 && !a.Any(char.IsWhiteSpace) ? a : null;
    }

    /// <summary>searchTerms holds the alias in older exports, among other words: only a lone short word is taken as one.</summary>
    private static string? SingleTerm(string terms) => terms.Length is > 0 and <= 12 && terms.All(char.IsLetterOrDigit) ? terms.ToLowerInvariant() : null;

    // ---- Hotkeys ------------------------------------------------------------------------------------------------

    /// <summary>macOS virtual key codes (kVK_*) → key names Hotkey.Parse reads. Punctuation is left out.</summary>
    private static readonly Dictionary<int, string> MacKeys = new()
    {
        [0] = "A", [1] = "S", [2] = "D", [3] = "F", [4] = "H", [5] = "G", [6] = "Z", [7] = "X", [8] = "C", [9] = "V", [11] = "B", [12] = "Q", [13] = "W",
        [14] = "E", [15] = "R", [16] = "Y", [17] = "T", [18] = "1", [19] = "2", [20] = "3", [21] = "4", [22] = "6", [23] = "5", [25] = "9", [26] = "7",
        [28] = "8", [29] = "0", [31] = "O", [32] = "U", [34] = "I", [35] = "P", [36] = "Return", [37] = "L", [38] = "J", [40] = "K", [45] = "N", [46] = "M",
        [48] = "Tab", [49] = "Space", [53] = "Escape", [96] = "F5", [97] = "F6", [98] = "F7", [99] = "F3", [100] = "F8", [101] = "F9", [103] = "F11",
        [109] = "F10", [111] = "F12", [114] = "Insert", [115] = "Home", [116] = "PageUp", [117] = "Delete", [118] = "F4", [119] = "End", [120] = "F2",
        [121] = "PageDown", [122] = "F1", [123] = "Left", [124] = "Right", [125] = "Down", [126] = "Up",
    };

    /// <summary>"Command-Shift-9": modifier names, then a macOS key code.</summary>
    internal static string? DecodeClassic(string raw)
    {
        var parts = raw.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || !int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var code)) return null;
        return Compose(parts[..^1], code, windows: false);
    }

    /// <summary>{kind: {type: "SingleStep", shortcut: {modifiers: [{modifier}], key: {type: "LayoutIndependent", code}}}}.</summary>
    internal static string? DecodeStructured(JsonObject hotkey, bool windows)
    {
        if (hotkey["kind"] is not JsonObject kind || (kind["type"] as JsonValue)?.ToString() != "SingleStep" || kind["shortcut"] is not JsonObject shortcut) return null;
        if (shortcut["key"] is not JsonObject key || key["code"] is not JsonValue codeValue || !codeValue.TryGetValue<int>(out var code)) return null;
        var modifiers = (shortcut["modifiers"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(m => (m["modifier"] as JsonValue)?.ToString() ?? "").ToArray();
        return Compose(modifiers, code, windows);
    }

    private static string? Compose(IEnumerable<string> modifiers, int code, bool windows)
    {
        if (!MacKeys.TryGetValue(code, out var key)) return null;
        bool ctrl = false, alt = false, shift = false, win = false;
        foreach (var m in modifiers)
        {
            switch (m.ToLowerInvariant())
            {
                case "command" or "cmd" or "meta": if (windows) win = true; else ctrl = true; break;
                case "control" or "ctrl": ctrl = true; break;
                case "option" or "alt": alt = true; break;
                case "shift": shift = true; break;
                case "hyper": ctrl = alt = shift = win = true; break;
                default: return null; // fn, or something unknown
            }
        }
        // Ctrl(+Shift) with a plain key belongs to the app in front (Ctrl+C, Ctrl+Shift+T): never a global hotkey.
        bool functionKey = key.Length > 1 && key[0] == 'F' && char.IsDigit(key[1]);
        if (!alt && !win && !functionKey) return null;
        var text = string.Join("+", new[] { ctrl ? "Ctrl" : null, alt ? "Alt" : null, shift ? "Shift" : null, win ? "Win" : null, key }.Where(p => p != null));
        return Hotkey.Parse(text)?.Label;
    }

    // ---- Applying -----------------------------------------------------------------------------------------------

    internal sealed record Applied(Exchange.Part Aliases, Exchange.Part Hotkeys, int Unmatched, int Unusable);

    /// <summary>The action here for a Raycast command: a built-in both have, an app by its path or name, a quicklink by name.</summary>
    internal static string? Resolve(RaycastCustomization c, SettingsData settings, IReadOnlyList<Hit> catalog)
    {
        if (BuiltIns.TryGetValue(c.Key, out var builtIn)) return builtIn;
        if (c.Key.StartsWith(QuicklinkPrefix, StringComparison.Ordinal))
        {
            var name = c.Path; // the quicklink's name in the file (Parse)
            return settings.Quicklinks.FirstOrDefault(q => name.Length > 0 && string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase))?.Action;
        }
        if (c.Path.Length == 0) return null;
        var app = catalog.FirstOrDefault(h => h.Kind == Kind.App && string.Equals(h.Action, c.Path, StringComparison.OrdinalIgnoreCase));
        if (app != null) return app.Action;
        var file = c.Path.TrimEnd('/', '\\');
        var appName = file[(file.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
        foreach (var ext in new[] { ".app", ".exe", ".lnk" }) if (appName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) appName = appName[..^ext.Length];
        return appName.Length == 0 ? null : catalog.FirstOrDefault(h => h.Kind == Kind.App && string.Equals(h.Title, appName, StringComparison.OrdinalIgnoreCase))?.Action;
    }

    /// <summary>Adds the aliases and hotkeys to `settings`: what a command already has stays, and so does an alias or
    /// hotkey that something else uses.</summary>
    internal static Applied Apply(List<RaycastCustomization> items, SettingsData settings, IReadOnlyList<Hit> catalog)
    {
        int aliases = 0, aliasesHad = 0, hotkeys = 0, hotkeysHad = 0, unmatched = 0, unusable = 0;
        var usedHotkeys = new HashSet<string>(settings.CommandHotkeys.Values, StringComparer.OrdinalIgnoreCase) { settings.Hotkey };
        if (settings.ClipboardHotkey is { Length: > 0 } clip) usedHotkeys.Add(clip);
        foreach (var c in items)
        {
            if (Resolve(c, settings, catalog) is not { } action) { unmatched++; continue; }
            if (c.Alias is { } alias)
            {
                if (settings.Aliases.ContainsKey(action) || settings.Aliases.Values.Contains(alias, StringComparer.OrdinalIgnoreCase)) aliasesHad++;
                else { settings.Aliases[action] = alias; aliases++; }
            }
            if (!c.HotkeyGiven) continue;
            if (c.Hotkey is not { } hotkey) { unusable++; continue; }
            if (settings.CommandHotkeys.ContainsKey(action) || !usedHotkeys.Add(hotkey)) hotkeysHad++;
            else { settings.CommandHotkeys[action] = hotkey; hotkeys++; }
        }
        return new Applied(new("alias", "aliases", aliases, aliasesHad), new("hotkey", "hotkeys", hotkeys, hotkeysHad), unmatched, unusable);
    }
}
