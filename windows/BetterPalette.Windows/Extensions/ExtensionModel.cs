// A running extension's render tree as a view model: a port of the model half of macos/Sources/Extensions/
// ExtensionView.swift (ExtScreen, ExtItem, ExtAction, ExtShortcut, ExtDropdown) and ExtensionForms.swift (ExtFormField),
// plus ExtensionMarkdown.swift's metadata entries. Pure: no WPF, built on the host's reader thread.
//
// Node types come from Vicinae's @vicinae/api components (.examples/vicinae/src/typescript/api/src/api/components):
//   list / grid                 root; isLoading, searchBarPlaceholder, navigationTitle, filtering, onSearchTextChange,
//                               searchText {value, eventCount}, onSelectionChange, isShowingDetail, pagination…
//   list-section / grid-section title, subtitle; list-item / grid-item: title, subtitle, keywords, icon / content,
//                               accessories; children action-panel, list-item-detail {markdown} > metadata
//   action-panel(-section|-submenu) / action   title, onAction (a "handler-…" id), onSubmit, shortcut, icon
//   dropdown / dropdown-section / dropdown-item   the search bar's accessory
//   empty-view, detail {markdown} > metadata, form > text-field, password-field, text-area-field, checkbox-field,
//   dropdown-field, date-picker-field, tag-picker-field, file-picker-field, form-description
//
// Shortcuts: the Mac's ⌘ is Ctrl here (SCOPE's "primary" rule); a Raycast shortcut written for both platforms
// ({macOS, Windows}) uses its Windows half.

using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows.Input;

namespace BetterPalette.Extensions;

/// <summary>One node of a UI/render snapshot: {"$t": type, …props, "children": […]}.</summary>
internal sealed class ExtNode
{
    public string Type { get; }
    public JsonObject Props { get; }
    public IReadOnlyList<ExtNode> Children { get; }

    public ExtNode(JsonObject json)
    {
        Type = json["$t"]?.ToString() ?? "";
        Props = json;
        Children = (json["children"] as JsonArray ?? new()).OfType<JsonObject>().Select(c => new ExtNode(c)).ToList();
    }

    public JsonNode? this[string key] => Props[key];
    public string? Str(string key) => Props[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public bool? Bool(string key) => Props[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    public double? Num(string key) => Props[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    public ExtNode? Child(string type) => Children.FirstOrDefault(c => c.Type == type);

    /// <summary>The view model, built once (on the host's reader thread for live renders).</summary>
    private ExtScreen? screen;
    public ExtScreen Screen => screen ??= new ExtScreen(this);
}

internal sealed class ExtShortcut
{
    public Key Key { get; }
    public ModifierKeys Modifiers { get; }
    /// <summary>"Ctrl+Shift+C": the PaletteAction form (one keycap per part).</summary>
    public string Label { get; }

    private ExtShortcut(Key key, ModifierKeys modifiers, string keyName)
    {
        Key = key;
        Modifiers = modifiers;
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(keyName);
        Label = string.Join('+', parts);
    }

    /// <summary>Raycast's Keyboard.Shortcut.Common names with Windows keys (the Mac's ⌘ → Ctrl). Delete-like ones follow
    /// BetterPalette's own Windows keys: Ctrl+D deletes, Ctrl+Shift+D duplicates.</summary>
    private static readonly Dictionary<string, (string Key, string[] Mods)> Common = new()
    {
        ["copy"] = ("c", new[] { "ctrl", "shift" }), ["save"] = ("s", new[] { "ctrl" }), ["duplicate"] = ("d", new[] { "ctrl", "shift" }),
        ["edit"] = ("e", new[] { "ctrl" }), ["move-down"] = ("arrowDown", new[] { "ctrl", "alt" }), ["move-up"] = ("arrowUp", new[] { "ctrl", "alt" }),
        ["new"] = ("n", new[] { "ctrl" }), ["open"] = ("o", new[] { "ctrl" }), ["open-with"] = ("o", new[] { "ctrl", "shift" }),
        ["pin"] = ("p", new[] { "ctrl", "shift" }), ["refresh"] = ("r", new[] { "ctrl" }), ["remove"] = ("d", new[] { "ctrl" }),
        ["remove-all"] = ("delete", new[] { "ctrl", "shift" }),
    };

    private static readonly Dictionary<string, (Key Key, string Label)> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["return"] = (Key.Enter, "↵"), ["enter"] = (Key.Enter, "↵"), ["tab"] = (Key.Tab, "Tab"), ["space"] = (Key.Space, "Space"),
        ["backspace"] = (Key.Back, "⌫"), ["delete"] = (Key.Delete, "Del"), ["deleteForward"] = (Key.Delete, "Del"), ["escape"] = (Key.Escape, "Esc"),
        ["arrowUp"] = (Key.Up, "↑"), ["arrowDown"] = (Key.Down, "↓"), ["arrowLeft"] = (Key.Left, "←"), ["arrowRight"] = (Key.Right, "→"),
        ["pageUp"] = (Key.PageUp, "PgUp"), ["pageDown"] = (Key.PageDown, "PgDn"), ["home"] = (Key.Home, "Home"), ["end"] = (Key.End, "End"),
        ["."] = (Key.OemPeriod, "."), [","] = (Key.OemComma, ","), [";"] = (Key.OemSemicolon, ";"), ["="] = (Key.OemPlus, "="),
        ["+"] = (Key.OemPlus, "Plus"), ["-"] = (Key.OemMinus, "-"), ["["] = (Key.OemOpenBrackets, "["), ["]"] = (Key.OemCloseBrackets, "]"),
        ["\\"] = (Key.OemBackslash, "\\"), ["'"] = (Key.OemQuotes, "'"), ["`"] = (Key.OemTilde, "`"), ["/"] = (Key.OemQuestion, "/"),
    };

    public static ExtShortcut? Parse(JsonNode? raw)
    {
        string? key = null;
        IEnumerable<string> mods = Array.Empty<string>();
        bool windowsForm = false;
        if (raw is JsonValue v && v.TryGetValue<string>(out var name) && Common.TryGetValue(name, out var common))
        {
            key = common.Key;
            mods = common.Mods;
            windowsForm = true;
        }
        else if (raw is JsonObject o)
        {
            // Cross-platform form {macOS: {…}, Windows: {…}}: the Windows half as written, else the Mac half mapped.
            if (o["Windows"] is JsonObject win) { o = win; windowsForm = true; }
            else if (o["windows"] is JsonObject win2) { o = win2; windowsForm = true; }
            else if (o["macOS"] is JsonObject mac) o = mac;
            key = o["key"]?.ToString();
            mods = (o["modifiers"] as JsonArray ?? new()).Select(m => m?.ToString() ?? "");
        }
        if (string.IsNullOrEmpty(key)) return null;
        var m = ModifierKeys.None;
        foreach (var mod in mods)
        {
            switch (mod.ToLowerInvariant())
            {
                case "cmd" or "command" or "ctrl" or "control": m |= ModifierKeys.Control; break;
                case "opt" or "option" or "alt": m |= ModifierKeys.Alt; break;
                case "shift": m |= ModifierKeys.Shift; break;
                case "windows" or "win" or "meta" when windowsForm: m |= ModifierKeys.Windows; break;
            }
        }
        if (Named.TryGetValue(key, out var named)) return new ExtShortcut(named.Key, m, named.Label);
        if (key.Length == 1 && char.IsAsciiLetter(key[0])) return new ExtShortcut(Key.A + (char.ToUpperInvariant(key[0]) - 'A'), m, key.ToUpperInvariant());
        if (key.Length == 1 && char.IsAsciiDigit(key[0])) return new ExtShortcut(Key.D0 + (key[0] - '0'), m, key);
        return null;
    }

    /// <summary>A shortcut without modifiers would swallow typing (or ↵); Raycast requires one too.</summary>
    public bool Matches(Key key, ModifierKeys mods) =>
        Modifiers != ModifierKeys.None && mods == Modifiers && (key == Key || (Key is >= Key.D0 and <= Key.D9 && key == Key.NumPad0 + (Key - Key.D0)));
}

internal sealed record ExtAction(string Title, string? Handler, ExtShortcut? Shortcut, JsonNode? Icon)
{
    /// <summary>Action.SubmitForm: called with every field's value.</summary>
    public string? OnSubmit { get; init; }
    /// <summary>ActionPanel.Submenu: ↵ opens its actions as a list (and fires onOpen).</summary>
    public IReadOnlyList<ExtAction>? Submenu { get; init; }
    public string? OnOpen { get; init; }
    /// <summary>Action.CopyToClipboard and friends serialize as plain actions; the style is kept for the panel.</summary>
    public string? Style { get; init; }
}

/// <summary>One row of a Detail.Metadata panel.</summary>
internal abstract record ExtMetaEntry
{
    public sealed record Label(string Title, string Text) : ExtMetaEntry;
    public sealed record Link(string Title, string Text, string Target) : ExtMetaEntry;
    public sealed record Tags(string Title, IReadOnlyList<string> Items) : ExtMetaEntry;
    public sealed record Separator : ExtMetaEntry;

    public static List<ExtMetaEntry> Parse(ExtNode? node)
    {
        var output = new List<ExtMetaEntry>();
        if (node == null) return output;
        foreach (var c in node.Children)
        {
            switch (c.Type)
            {
                case "metadata-label":
                    var text = c.Str("text") ?? (c["text"] as JsonObject)?["value"]?.ToString() ?? "";
                    output.Add(new Label(c.Str("title") ?? "", text));
                    break;
                case "metadata-link":
                    output.Add(new Link(c.Str("title") ?? "", c.Str("text") ?? "", c.Str("target") ?? ""));
                    break;
                case "metadata-tag-list":
                case "tag-list":
                    output.Add(new Tags(c.Str("title") ?? "", c.Children.Select(t => t.Str("text") ?? "").Where(t => t.Length > 0).ToList()));
                    break;
                case "metadata-separator":
                    output.Add(new Separator());
                    break;
            }
        }
        return output;
    }
}

/// <summary>How a Grid (or one of its sections) lays out its tiles: Raycast's columns, aspectRatio, fit and inset
/// (ExtGridStyle in the Mac's ExtensionView.swift).</summary>
internal sealed record ExtGridStyle(int Columns = 5, double Aspect = 1, bool Fill = false, double Inset = 0)
{
    public ExtGridStyle OverriddenBy(ExtNode node)
    {
        var s = this;
        if (node.Num("columns") is { } c && c >= 1) s = s with { Columns = Math.Min((int)c, 8) };
        // aspectRatio arrives as a number, or as Raycast's strings ("3/2", "16/9").
        if (node.Num("aspectRatio") is { } a && a > 0) s = s with { Aspect = a };
        else if (node.Str("aspectRatio") is { } text)
        {
            var parts = text.Split('/');
            if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && w > 0 && h > 0) s = s with { Aspect = w / h };
            else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0) s = s with { Aspect = v };
        }
        if (node.Str("fit") is { } fit) s = s with { Fill = fit == "fill" };
        if (node.Str("inset") is { } inset) s = s with { Inset = inset switch { "zero" => 0, "small" => 0.08, "medium" => 0.16, "large" => 0.24, _ => s.Inset } };
        return s;
    }
}

internal sealed class ExtItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    /// <summary>A list item's icon or a grid item's content (image or {color}).</summary>
    public JsonNode? Icon { get; init; }
    public string Accessory { get; init; } = "";
    public IReadOnlyList<ExtAction> Actions { get; init; } = Array.Empty<ExtAction>();
    public string? Detail { get; init; }
    public IReadOnlyList<ExtMetaEntry> DetailMetadata { get; init; } = Array.Empty<ExtMetaEntry>();
    public bool HasDetail { get; init; }
    public string? Section { get; init; }
    /// <summary>A grid item's layout (its section's, else its grid's); null for list items.</summary>
    public ExtGridStyle? Grid { get; init; }

    // Lowercased search fields, made once when the view arrives (off the UI thread), not per keystroke.
    private string? lowTitle, lowSubtitle;
    private string[]? titleWords, lowKeywords;
    public string LowTitle => lowTitle ??= Title.ToLowerInvariant();
    public string LowSubtitle => lowSubtitle ??= Subtitle.ToLowerInvariant();
    public string[] TitleWords => titleWords ??= Words(LowTitle);

    private static string[] Words(string s)
    {
        var words = new List<string>();
        int start = -1;
        for (int i = 0; i <= s.Length; i++)
        {
            bool letter = i < s.Length && char.IsLetterOrDigit(s[i]);
            if (letter && start < 0) start = i;
            else if (!letter && start >= 0) { words.Add(s[start..i]); start = -1; }
        }
        return words.ToArray();
    }
    public string[] LowKeywords => lowKeywords ??= Keywords.Select(k => k.ToLowerInvariant()).ToArray();

    public void Warm() { _ = TitleWords; _ = LowKeywords; _ = LowSubtitle; }

    public ExtItem With(string? section) => new()
    {
        Id = Id, Title = Title, Subtitle = Subtitle, Keywords = Keywords, Icon = Icon, Accessory = Accessory, Actions = Actions,
        Detail = Detail, DetailMetadata = DetailMetadata, HasDetail = HasDetail, Section = section, Grid = Grid,
    };
}

internal sealed record ExtDropdown(string? OnChange, IReadOnlyList<(string Title, string Value)> Items, string? Value, string? DefaultValue, bool StoreValue, string? Tooltip);

/// <summary>One view of the extension's navigation stack, flattened for the palette.</summary>
internal sealed class ExtScreen
{
    /// <summary>list | grid | detail | form | loading</summary>
    public string Kind { get; } = "loading";
    public bool IsLoading { get; }
    public string? Placeholder { get; }
    public string? NavigationTitle { get; }
    public string? OnSearchTextChange { get; }
    public bool? Filtering { get; }
    public (string Value, int Count)? SearchText { get; }
    public string? OnSelectionChange { get; }
    public ExtDropdown? Dropdown { get; }
    public List<ExtItem> Items { get; } = new();
    public IReadOnlyList<ExtAction> RootActions { get; } = Array.Empty<ExtAction>();
    public IReadOnlyList<ExtAction> EmptyActions { get; } = Array.Empty<ExtAction>();
    public (string Title, string Description, JsonNode? Icon)? EmptyView { get; }
    public string? Markdown { get; }
    public IReadOnlyList<ExtMetaEntry> Metadata { get; } = Array.Empty<ExtMetaEntry>();
    public List<ExtFormField> Fields { get; } = new();
    public bool IsShowingDetail { get; }
    public string? LoadMore { get; }
    public bool HasMore { get; }
    public int GridColumns => GridStyle.Columns;
    public ExtGridStyle GridStyle { get; } = new();
    /// <summary>List/Grid throttle: onSearchTextChange waits for a pause in typing instead of firing per keystroke.</summary>
    public bool Throttle { get; }

    public ExtScreen() { }

    public ExtScreen(ExtNode root)
    {
        Kind = root.Type;
        IsLoading = root.Bool("isLoading") ?? false;
        Placeholder = root.Str("searchBarPlaceholder");
        NavigationTitle = root.Str("navigationTitle");
        OnSearchTextChange = root.Str("onSearchTextChange");
        Filtering = root.Bool("filtering");
        if (root["searchText"] is JsonObject st && st["value"]?.ToString() is { } stv)
            SearchText = (stv, st["eventCount"] is JsonValue ec && ec.TryGetValue<int>(out var n) ? n : 0);
        OnSelectionChange = root.Str("onSelectionChange");
        IsShowingDetail = root.Bool("isShowingDetail") ?? false;
        LoadMore = root.Str("paginationOnLoadMore");
        HasMore = root.Bool("paginationHasMore") ?? false;
        Markdown = root.Str("markdown");
        bool isGrid = Kind == "grid";
        if (isGrid) GridStyle = GridStyle.OverriddenBy(root);
        Throttle = root.Bool("throttle") ?? false;
        foreach (var child in root.Children)
        {
            switch (child.Type)
            {
                case "list-section":
                case "grid-section":
                    var header = child.Str("title") ?? "";
                    if (child.Str("subtitle") is { Length: > 0 } sub) header += header.Length == 0 ? sub : "  ·  " + sub;
                    var style = isGrid ? GridStyle.OverriddenBy(child) : null;
                    Items.AddRange(child.Children.Select(c => Item(c, header, style)).OfType<ExtItem>());
                    break;
                case "list-item":
                case "grid-item":
                    if (Item(child, null, isGrid ? GridStyle : null) is { } item) Items.Add(item);
                    break;
                case "dropdown":
                    Dropdown = ParseDropdown(child);
                    break;
                case "action-panel":
                    RootActions = Actions(child);
                    break;
                case "empty-view":
                    EmptyView = (child.Str("title") ?? "No results", child.Str("description") ?? "", child["icon"]);
                    if (child.Child("action-panel") is { } panel) EmptyActions = Actions(panel);
                    break;
                case "metadata":
                    Metadata = ExtMetaEntry.Parse(child);
                    break;
                default:
                    if (Kind == "form" && ExtFormField.From(child) is { } field) Fields.Add(field);
                    break;
            }
        }
        foreach (var i in Items) i.Warm();
    }

    private static ExtItem? Item(ExtNode node, string? section, ExtGridStyle? grid)
    {
        if (node.Type is not ("list-item" or "grid-item")) return null;
        var accessories = new List<string>();
        foreach (var a in (node["accessories"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            string? text = null;
            foreach (var key in new[] { "text", "tag" })
            {
                if (a[key] is JsonValue s && s.TryGetValue<string>(out var str)) { text = str; break; }
                if (a[key] is JsonObject d && d["value"]?.ToString() is { } dv) { text = dv; break; }
            }
            if (text == null && a["date"] is JsonNode date) text = RelativeDate(date is JsonObject dd ? dd["value"]?.ToString() : date.ToString());
            if (!string.IsNullOrEmpty(text)) accessories.Add(text);
        }
        var accessory = string.Join("  ", accessories);
        if (accessory.Length == 0 && (node["accessory"] as JsonObject)?["tooltip"]?.ToString() is { } tip) accessory = tip;
        var detail = node.Child("list-item-detail");
        return new ExtItem
        {
            Id = node.Str("id") ?? Guid.NewGuid().ToString(),
            Title = node.Str("title") ?? node.Str("tooltip") ?? "",
            Subtitle = node.Str("subtitle") ?? "",
            Keywords = (node["keywords"] as JsonArray ?? new()).Select(k => k?.ToString() ?? "").ToList(),
            Icon = node.Type == "grid-item" ? node["content"] : node["icon"],
            Accessory = accessory,
            Actions = node.Child("action-panel") is { } panel ? Actions(panel) : Array.Empty<ExtAction>(),
            Detail = detail?.Str("markdown"),
            DetailMetadata = ExtMetaEntry.Parse(detail?.Child("metadata")),
            HasDetail = detail != null,
            Section = section,
            Grid = grid,
        };
    }

    /// <summary>Accessory dates arrive as ISO strings: shown the way Raycast does ("3h", "2d").</summary>
    public static string? RelativeDate(string? iso)
    {
        if (iso == null || !DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return null;
        var s = Math.Abs((DateTimeOffset.UtcNow - date).TotalSeconds);
        if (s < 60) return "now";
        if (s < 3600) return $"{(int)(s / 60)}m";
        if (s < 86400) return $"{(int)(s / 3600)}h";
        if (s < 86400 * 30) return $"{(int)(s / 86400)}d";
        return date.LocalDateTime.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
    }

    /// <summary>Flattens an action panel: sections become runs of actions; a submenu is one action whose children open
    /// as a list. Same-named actions are told apart by their section (the panel has no section headers).</summary>
    public static List<ExtAction> Actions(ExtNode panel)
    {
        var output = new List<(ExtAction Action, string? Section)>();
        void Walk(ExtNode n, string? section)
        {
            foreach (var c in n.Children)
            {
                switch (c.Type)
                {
                    case "action":
                        output.Add((new ExtAction(c.Str("title") ?? "Action", c.Str("onAction"), ExtShortcut.Parse(c["shortcut"]), c["icon"])
                        {
                            OnSubmit = c.Str("onSubmit"), Style = c.Str("style"),
                        }, section));
                        break;
                    case "action-panel-section":
                        Walk(c, c.Str("title") ?? section);
                        break;
                    case "action-panel-submenu":
                        output.Add((new ExtAction(c.Str("title") ?? "More", null, ExtShortcut.Parse(c["shortcut"]), c["icon"])
                        {
                            Submenu = Actions(c), OnOpen = c.Str("onOpen"),
                        }, section));
                        break;
                }
            }
        }
        Walk(panel, null);
        var counts = output.GroupBy(o => o.Action.Title).ToDictionary(g => g.Key, g => g.Count());
        return output.Select(o => counts[o.Action.Title] > 1 && !string.IsNullOrEmpty(o.Section) && o.Section != o.Action.Title
            ? o.Action with { Title = $"{o.Action.Title} ({o.Section})" } : o.Action).ToList();
    }

    private static ExtDropdown ParseDropdown(ExtNode node)
    {
        var items = new List<(string, string)>();
        void Walk(ExtNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.Type == "dropdown-item" && c.Str("value") is { } v) items.Add((c.Str("title") ?? v, v));
                if (c.Type == "dropdown-section") Walk(c);
            }
        }
        Walk(node);
        return new ExtDropdown(node.Str("onChange"), items, node.Str("value"), node.Str("defaultValue"), node.Bool("storeValue") ?? false,
            node.Str("tooltip") ?? node.Str("placeholder"));
    }
}

/// <summary>One field of a Form view, or of the preferences / arguments form (ExtensionForms.swift's ExtFormField).</summary>
internal sealed class ExtFormField
{
    public enum FieldKind { Text, Password, TextArea, Checkbox, Dropdown, Date, Tags, File, Description }

    public required string Id { get; init; }
    public required FieldKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string? Placeholder { get; init; }
    public string? Info { get; init; }
    public string? Error { get; init; }
    /// <summary>A checkbox's text.</summary>
    public string? Label { get; init; }
    public IReadOnlyList<(string Title, string Value)> Options { get; init; } = Array.Empty<(string, string)>();
    public string? OnChange { get; init; }
    /// <summary>A controlled value from the extension, and its eventCount (text fields).</summary>
    public JsonNode? Value { get; init; }
    public int? ValueCount { get; init; }
    public JsonNode? DefaultValue { get; init; }
    public bool StoreValue { get; init; }
    public bool Required { get; init; }
    /// <summary>Form.Description's text.</summary>
    public string? Text { get; init; }
    /// <summary>Form.FilePicker: Raycast's allowMultipleSelection (default on), canChooseDirectories (off), canChooseFiles
    /// (on) and showHiddenFiles (off).</summary>
    public bool AllowMultiple { get; init; } = true;
    public bool ChooseDirectories { get; init; }
    public bool ChooseFiles { get; init; } = true;
    public bool ShowHidden { get; init; }

    private static readonly Dictionary<string, FieldKind> Kinds = new()
    {
        ["text-field"] = FieldKind.Text, ["password-field"] = FieldKind.Password, ["text-area-field"] = FieldKind.TextArea,
        ["checkbox-field"] = FieldKind.Checkbox, ["dropdown-field"] = FieldKind.Dropdown, ["date-picker-field"] = FieldKind.Date,
        ["tag-picker-field"] = FieldKind.Tags, ["file-picker-field"] = FieldKind.File, ["form-description"] = FieldKind.Description,
    };

    public static ExtFormField? From(ExtNode node)
    {
        if (!Kinds.TryGetValue(node.Type, out var kind)) return null;
        var options = new List<(string, string)>();
        void Walk(ExtNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.Type is "dropdown-item" or "tag-picker-item" && c.Str("value") is { } v) options.Add((c.Str("title") ?? v, v));
                if (c.Type == "dropdown-section") Walk(c);
            }
        }
        Walk(node);
        JsonNode? value = node["value"];
        int? count = null;
        if (value is JsonObject counted && counted.ContainsKey("eventCount"))
        {
            count = counted["eventCount"] is JsonValue ec && ec.TryGetValue<int>(out var n) ? n : 0;
            value = counted["value"];
        }
        return new ExtFormField
        {
            Id = node.Str("id") ?? $"{node.Type}-{node.Str("title")}",
            Kind = kind,
            Title = node.Str("title") ?? (kind == FieldKind.Checkbox ? node.Str("label") : null) ?? "",
            Placeholder = node.Str("placeholder"),
            Info = node.Str("info"),
            Error = node.Str("error"),
            Label = node.Str("label"),
            Options = options,
            OnChange = node.Str("onChange"),
            Value = value?.DeepClone(),
            ValueCount = count,
            DefaultValue = node["defaultValue"]?.DeepClone(),
            StoreValue = node.Bool("storeValue") ?? false,
            Text = node.Str("text"),
            AllowMultiple = node.Bool("allowMultipleSelection") ?? true,
            ChooseDirectories = node.Bool("canChooseDirectories") ?? false,
            ChooseFiles = node.Bool("canChooseFiles") ?? true,
            ShowHidden = node.Bool("showHiddenFiles") ?? false,
        };
    }

    public static ExtFormField FromPreference(ExtPreference p) => new()
    {
        Id = p.Name,
        Kind = p.Type switch { "password" => FieldKind.Password, "checkbox" => FieldKind.Checkbox, "dropdown" => FieldKind.Dropdown, _ => FieldKind.Text },
        Title = p.Title,
        Placeholder = p.Placeholder,
        Info = p.Description.Length == 0 ? null : p.Description,
        Label = p.Label,
        Options = p.Options,
        DefaultValue = p.DefaultValue?.DeepClone(),
        Required = p.Required,
    };

    public bool IsTextLike => Kind is FieldKind.Text or FieldKind.Password or FieldKind.TextArea or FieldKind.Date or FieldKind.File;

    public JsonNode? KindDefault => Kind switch
    {
        FieldKind.Checkbox => JsonValue.Create(false),
        FieldKind.Dropdown => JsonValue.Create(Options.Count > 0 ? Options[0].Value : ""),
        FieldKind.Tags or FieldKind.File => new JsonArray(),
        FieldKind.Date => null,
        _ => JsonValue.Create(""),
    };

    public static bool IsOn(JsonNode? v) => v is JsonValue b && b.TryGetValue<bool>(out var on) && on;

    /// <summary>The value as the row shows it on the right.</summary>
    public string Display(JsonNode? value)
    {
        switch (Kind)
        {
            case FieldKind.Password:
                return string.IsNullOrEmpty(value?.ToString()) ? "" : "••••••••";
            case FieldKind.Checkbox:
                bool on = IsOn(value);
                return (on ? "☑" : "☐") + (Label != null ? " " + Label : on ? " On" : " Off");
            case FieldKind.Dropdown:
                var v = value?.ToString() ?? "";
                return Options.FirstOrDefault(o => o.Value == v).Title ?? v;
            case FieldKind.Tags:
            case FieldKind.File:
                var list = (value as JsonArray ?? new()).Select(x => x?.ToString() ?? "");
                return string.Join(", ", list.Select(x => Options.FirstOrDefault(o => o.Value == x).Title ?? x));
            case FieldKind.Date:
                var s = value?.ToString();
                if (string.IsNullOrEmpty(s)) return "";
                return ParseDate(s) is { } d ? d.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : s;
            default:
                return (value?.ToString() ?? "").Replace("\n", " ⏎ ");
        }
    }

    /// <summary>Dates arrive as ISO strings (a JS Date in JSON); they're edited as "2026-10-01 14:00", which JavaScript's
    /// Date parses as local time.</summary>
    public static DateTimeOffset? ParseDate(string s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;

    public string EditableText(JsonNode? value)
    {
        if (Kind == FieldKind.File && value is JsonArray paths) return string.Join(" | ", paths.Select(x => x?.ToString() ?? ""));
        var s = value?.ToString() ?? "";
        if (Kind == FieldKind.Date && ParseDate(s) is { } d) return d.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return s;
    }

    /// <summary>Segoe Fluent Icons glyph for the row.</summary>
    public string Glyph => Kind switch
    {
        FieldKind.Text => "", FieldKind.Password => "", FieldKind.TextArea => "", FieldKind.Checkbox => "",
        FieldKind.Dropdown => "", FieldKind.Date => "", FieldKind.Tags => "", FieldKind.File => "", _ => "",
    };
}
