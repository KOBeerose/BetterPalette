// UI-thread state for one running extension command: a port of the controller half of macos/Sources/Extensions/
// ExtensionView.swift and of ExtensionForms.swift. The palette asks it for rows and actions and forwards typing,
// selection, dropdown changes and navigation to the extension; it calls back with OnChange when the palette must
// redraw. No WPF elements here: rows are the palette's custom-drawn Row models.
//
// Forms (an extension's Form view, and our own preferences / arguments form) are rows: the field's title, its value on
// the right. ↵ edits the selected field in the search field (a password in a PasswordBox laid over it), toggles a
// checkbox, or opens a dropdown's options as a filterable list; typing on a text row starts editing it, Space toggles a
// checkbox, Tab / Shift+Tab move between fields, Ctrl+↵ runs the form's first action (Action.SubmitForm gets every
// field's value, as Vicinae's host does).

using System.Text.Json.Nodes;
using System.Windows.Input;

namespace BetterPalette.Extensions;

internal sealed class ExtensionSession
{
    public enum After { Launch, Relaunch, Close }
    public sealed record PrefsForm(List<ExtFormField> Fields, After After, bool Arguments = false, bool Blocked = false);
    public sealed record FormEdit(ExtFormField Field, int Key, int Index, string Draft);
    public sealed record FormPick(ExtFormField Field, int Key, int Index);
    public sealed record ActionMenu(string? ItemId, List<string> Path);

    public ExtensionHost Host { get; }
    /// <summary>The palette redraws; true means the selection goes back to the top (or to TakePreferredSelection).</summary>
    public Action<bool> OnChange { get; set; } = _ => { };

    private List<ExtScreen> stack = new();
    private List<ExtNode?> nodes = new();
    private List<string> queries = new() { "" };
    private List<ExtItem> visible = new();
    private int searchEvents;
    private bool pendingReset;
    private readonly Dictionary<int, string> dropdownValues = new();
    private string? lastSelectionId;
    private bool loadMoreRequested;

    // Forms: values per stack depth; the preferences form uses -1.
    private readonly Dictionary<int, Dictionary<string, JsonNode?>> formValues = new();
    private readonly Dictionary<int, Dictionary<string, int>> formCounts = new();
    public FormEdit? Editing { get; private set; }
    public FormPick? Picker { get; private set; }
    public ActionMenu? Menu { get; private set; }
    public PrefsForm? Prefs { get; private set; }
    private string overlayQuery = "";
    private int selectedIndex;
    private int? preferredSelection;

    public string? Failure { get; private set; }

    public ExtensionSession(ExtensionHost host)
    {
        Host = host;
        host.OnRender = Rendered;
        host.OnFailure = message =>
        {
            Failure = message;
            ExtensionHost.Log($"[{host.Ext.Name}/{host.Command.Name}] {message}");
            OnChange(true);
        };
        host.OnPopView = PopView;
        host.OnSetSearchText = text =>
        {
            queries[^1] = text;
            ApplyFilter();
            OnChange(true);
        };
        host.OnNeedsPreferences = _ => ShowPreferences(After.Launch, blocked: true);
        host.OnOpenPreferences = () => ShowPreferences(After.Relaunch);
        host.OnToastActionsChanged = () => OnChange(false);
    }

    public ExtScreen? Current => stack.Count > 0 ? stack[^1] : null;
    public IReadOnlyList<ExtItem> Visible => visible;
    public int Depth => stack.Count;
    public bool HasRendered => Host.RenderCount > 0;
    public bool IsLoading => Failure == null && Prefs == null && (!HasRendered || Current?.IsLoading == true);
    public bool OverlayActive => Editing != null || Picker != null || Menu != null || ActiveForm != null;
    public bool CanPop => stack.Count > 1 || OverlayActive && (Editing != null || Picker != null || Menu != null || Prefs != null);
    public bool IsDetailView => !OverlayActive && Current?.Kind == "detail";
    public bool ShowsSideDetail => !OverlayActive && Current?.Kind == "list" && Current.IsShowingDetail;
    public bool IsGrid => Current?.Kind == "grid";
    /// <summary>A grid with items, and nothing over it: the palette draws tiles (its empty view and overlays are rows).</summary>
    public bool ShowsTiles => IsGrid && !OverlayActive && Failure == null && visible.Count > 0;
    /// <summary>What the search field shows: the extension's query, or the text being edited / filtered in an overlay.</summary>
    public string Query => OverlayActive ? overlayQuery : queries[^1];
    private bool LocalFiltering => Current?.Filtering ?? Current?.OnSearchTextChange == null;

    public string Title
    {
        get
        {
            if (Prefs is { } p) return p.Arguments ? Host.Command.Title : $"{Host.Ext.Title} Preferences";
            return Current?.NavigationTitle is { Length: > 0 } t ? t : Host.Command.Title;
        }
    }

    public string Placeholder
    {
        get
        {
            if (Editing is { } e) return e.Field.Placeholder ?? e.Field.Title;
            if (Picker is { } p) return $"Choose {p.Field.Title}…";
            if (Menu is { } m) return $"Search {m.Path.LastOrDefault() ?? "actions"}…";
            if (ActiveForm != null) return "↵ edits the selected field";
            if (Current?.Kind == "detail") return ""; // Raycast's Detail has no search bar
            var title = Host.Command.Title;
            return Current?.Placeholder ?? (title.StartsWith("Search", StringComparison.Ordinal) ? $"{title}…" : $"Search {title}…");
        }
    }

    /// <summary>The palette should select this row after a reset (set when a form edit ends).</summary>
    public int? TakePreferredSelection()
    {
        var p = preferredSelection;
        preferredSelection = null;
        return p;
    }

    // ---- Rendering ---------------------------------------------------------------------------------------------

    private void Rendered(IReadOnlyList<ExtNode?> views)
    {
        int oldCount = stack.Count;
        bool firstLive = oldCount == 0;
        var screens = new List<ExtScreen>();
        for (int i = 0; i < views.Count; i++)
        {
            if (i < nodes.Count && views[i] is { } same && ReferenceEquals(nodes[i], same) && i < stack.Count) { screens.Add(stack[i]); continue; } // unchanged view
            screens.Add(views[i]?.Screen ?? new ExtScreen());
        }
        nodes = views.ToList();
        stack = screens;
        bool reset = pendingReset || stack.Count != oldCount;
        pendingReset = false;
        if (stack.Count != oldCount) EndOverlays(keepPrefs: true);
        // One search text per view: a pushed view starts empty, a popped one is forgotten.
        int n = Math.Max(stack.Count, 1);
        queries = queries.Count > n ? queries.Take(n).ToList() : queries.Concat(Enumerable.Repeat("", n - queries.Count)).ToList();
        int depth = stack.Count - 1;
        if (Current is { } screen)
        {
            // Text typed before the first render still reaches onSearchTextChange (as Vicinae does).
            if (firstLive && queries[^1].Length > 0 && screen.OnSearchTextChange is { } h)
            {
                searchEvents++;
                Host.Activate(h, queries[^1], searchEvents);
            }
            // A controlled search bar: accept the extension's text unless the user has typed since.
            if (screen.SearchText is { } st && st.Count >= searchEvents && st.Value != queries[depth]) queries[depth] = st.Value;
            // First time a dropdown appears: resolve its value and tell the extension (value, remembered, default, first).
            if (screen.Dropdown is { } dd && !dropdownValues.ContainsKey(depth))
            {
                var stored = dd.StoreValue ? StoredState($"dropdown.{Host.Command.Name}") : null;
                string? Valid(string? v) => v != null && dd.Items.Any(i => i.Value == v) ? v : null;
                if ((dd.Value ?? Valid(stored) ?? dd.DefaultValue ?? dd.Items.FirstOrDefault().Value) is { } value)
                {
                    dropdownValues[depth] = value;
                    if (dd.OnChange is { } change) Host.Activate(change, value);
                }
            }
            else if (screen.Dropdown?.Value is { } controlled) dropdownValues[depth] = controlled;
            if (screen.Kind == "form")
            {
                SyncFormValues(screen.Fields, depth);
                // A form that just appeared starts on its first field you can edit (not a Form.Description).
                if (stack.Count != oldCount) preferredSelection = selectedIndex = Math.Max(0, screen.Fields.FindIndex(f => f.Kind != ExtFormField.FieldKind.Description));
            }
        }
        loadMoreRequested = false;
        ApplyFilter();
        if (reset) lastSelectionId = null;
        OnChange(reset);
    }

    // ---- Search ----------------------------------------------------------------------------------------------------

    /// <summary>Called on every palette refresh with the field's text.</summary>
    public void SetQuery(string text)
    {
        if (OverlayActive) { OverlayQueryChanged(text); return; }
        if (text == queries[^1]) return;
        queries[^1] = text;
        if (Current?.OnSearchTextChange is { } h)
        {
            searchEvents++;
            if (Current.Throttle) Throttled(h, text);
            else Host.Activate(h, text, searchEvents);
            if (!LocalFiltering) pendingReset = true;
        }
        ApplyFilter();
    }

    private System.Windows.Threading.DispatcherTimer? throttle;
    private (string Handler, string Text) throttled;

    /// <summary>throttle={true}: the latest text goes to the extension once typing pauses (300 ms), as Raycast does for
    /// searches that hit the network.</summary>
    private void Throttled(string handler, string text)
    {
        throttled = (handler, text);
        if (throttle == null)
        {
            throttle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            throttle.Tick += (_, _) =>
            {
                throttle.Stop();
                Host.Activate(throttled.Handler, throttled.Text, searchEvents);
            };
        }
        throttle.Stop();
        throttle.Start();
    }

    private string PinKey => ExtensionRegistry.Action(Host.Ext, Host.Command);
    private static string PinId(ExtItem item) => item.Id.Length == 0 ? item.Title : item.Id;
    private bool IsPinned(ExtItem item) => Settings.Data.ExtensionPins.TryGetValue(PinKey, out var pins) && pins.Contains(PinId(item));

    public void TogglePin(ExtItem item)
    {
        var next = Settings.Data.Clone();
        var pins = next.ExtensionPins.GetValueOrDefault(PinKey) ?? new();
        if (!pins.Remove(PinId(item))) pins.Add(PinId(item));
        if (pins.Count == 0) next.ExtensionPins.Remove(PinKey); else next.ExtensionPins[PinKey] = pins;
        Settings.Update(next);
        ApplyFilter();
        OnChange(false);
    }

    private void ApplyFilter()
    {
        var items = Current?.Items ?? new List<ExtItem>();
        var words = queries[^1].ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!LocalFiltering || words.Length == 0)
        {
            visible = items;
        }
        else
        {
            // Raycast-style: title, subtitle and keywords; ranked inside each section, sections keep their order.
            var order = new Dictionary<string, int>();
            visible = items.Select((item, i) => (item, i, score: Score(item, words)))
                .Where(x => x.score != null)
                .Select(x => (x.item, x.i, x.score, section: order.TryGetValue(x.item.Section ?? "", out var s) ? s : order[x.item.Section ?? ""] = order.Count))
                .OrderBy(x => x.section).ThenByDescending(x => x.score).ThenBy(x => x.i)
                .Select(x => x.item).ToList();
        }
        // Pinned items of the command's first view first, in the order they were pinned.
        if (stack.Count == 1 && Settings.Data.ExtensionPins.TryGetValue(PinKey, out var pins) && pins.Count > 0)
        {
            var pinned = visible.Where(IsPinned).OrderBy(i => pins.IndexOf(PinId(i))).Select(i => i.With("Pinned")).ToList();
            if (pinned.Count > 0) visible = pinned.Concat(visible.Where(i => !IsPinned(i))).ToList();
        }
    }

    private static int? Score(ExtItem item, string[] words)
    {
        int total = 0;
        foreach (var w in words)
        {
            if (item.LowTitle == w) total += 100;
            else if (item.LowTitle.StartsWith(w, StringComparison.Ordinal)) total += 80;
            else if (item.TitleWords.Any(t => t.StartsWith(w, StringComparison.Ordinal))) total += 60;
            else if (item.LowTitle.Contains(w, StringComparison.Ordinal)) total += 40;
            else if (item.LowKeywords.Any(k => k.StartsWith(w, StringComparison.Ordinal))) total += 30;
            else if (item.LowKeywords.Any(k => k.Contains(w, StringComparison.Ordinal))) total += 20;
            else if (item.LowSubtitle.Contains(w, StringComparison.Ordinal)) total += 10;
            else return null;
        }
        return total;
    }

    // ---- Rows and actions ----------------------------------------------------------------------------------------

    /// <summary>What the list shows: the overlay's rows, the failure, the items, or the empty view.</summary>
    public List<ExtRow> Rows()
    {
        if (OverlayRows() is { } overlay) return overlay;
        if (Failure is { } failure) return new() { new ExtRow(failure, "", Glyph: "") };
        if (Current is not { } screen || screen.Kind == "detail") return new();
        if (visible.Count == 0)
        {
            if (screen.IsLoading || !HasRendered) return new();
            var empty = screen.EmptyView;
            return new() { new ExtRow(empty?.Title ?? (Query.Length == 0 ? "Nothing here" : "No results"), empty?.Description ?? "", Icon: empty?.Icon, Glyph: "") };
        }
        var rows = new List<ExtRow>(visible.Count);
        string? last = null;
        bool first = true;
        foreach (var item in visible)
        {
            string? section = null;
            if (first || item.Section != last)
            {
                if (!string.IsNullOrEmpty(item.Section)) section = item.Section;
                last = item.Section;
                first = false;
            }
            rows.Add(new ExtRow(item.Title, item.Subtitle, item.Accessory, item.Icon, section, Item: item));
        }
        return rows;
    }

    public ExtItem? Item(int index) => !OverlayActive && index >= 0 && index < visible.Count ? visible[index] : null;

    private IReadOnlyList<ExtAction> ExtActions(int index)
    {
        if (Item(index) is { } item) return item.Actions;
        if (Current is not { } screen || Failure != null) return Array.Empty<ExtAction>();
        return visible.Count == 0 && screen.EmptyActions.Count > 0 ? screen.EmptyActions : screen.RootActions;
    }

    public static readonly ExtShortcut ConfigureShortcut = ExtShortcut.Parse(JsonNode.Parse("""{"modifiers":["ctrl","shift"],"key":","}"""))!;

    public PaletteAction ConfigureAction => new("Configure Extension", ConfigureShortcut.Label, () => ShowPreferences(After.Relaunch));

    /// <summary>↵ runs the first action, Ctrl+↵ the second; the rest show their own shortcuts in Ctrl+K. Every command
    /// also gets Configure Extension (Ctrl+Shift+,) at the end.</summary>
    public List<PaletteAction> Actions(int index)
    {
        if (OverlayActions(index) is { } overlay) return overlay;
        var own = ExtActions(index);
        var itemId = Item(index)?.Id;
        // A Mac ⌘V or ⌘C maps to Ctrl+V or Ctrl+C, which the search field keeps for editing: those actions are
        // reached through Ctrl+K only, so the panel doesn't show a shortcut that won't fire.
        static string Label(ExtShortcut? s) => s == null || PaletteWindow.IsEditingChord(s.Key, s.Modifiers) ? "" : s.Label;
        var list = own.Select((a, i) => new PaletteAction(a.Submenu == null ? a.Title : a.Title + " ›",
            i == 0 ? "↵" : i == 1 ? "Ctrl+↵" : Label(a.Shortcut), () => Run(a, itemId)) { Danger = string.Equals(a.Style, "destructive", StringComparison.OrdinalIgnoreCase) ? true : null }).ToList();
        // The current toast's actions (Toast.primaryAction / secondaryAction), after the item's own.
        list.AddRange(Host.ToastActions.Select(t => new PaletteAction(t.Title, t.Shortcut?.Label ?? "", () => Host.RunToastAction(t))));
        if (Item(index) is { } item && Current?.Kind is "list" or "grid" && stack.Count == 1)
        {
            // The extension's own Ctrl+Shift+P wins (ActionMatching), so then Pin to Top has no shortcut.
            bool taken = own.Any(a => a.Shortcut?.Matches(Key.P, ModifierKeys.Control | ModifierKeys.Shift) == true);
            list.Add(new PaletteAction(IsPinned(item) ? "Unpin" : "Pin to Top", taken ? "" : "Ctrl+Shift+P", () => TogglePin(item)));
        }
        if (!own.Any(a => a.Title == "Configure Extension")) list.Add(ConfigureAction);
        return list;
    }

    /// <summary>An action whose own shortcut matches the key (Configure Extension, a toast's, the item's).</summary>
    public PaletteAction? ActionMatching(Key key, ModifierKeys mods, int index)
    {
        if (ConfigureShortcut.Matches(key, mods)) return ConfigureAction;
        if (OverlayActive) return null;
        if (Host.ToastActions.FirstOrDefault(t => t.Shortcut?.Matches(key, mods) == true) is { } toast)
            return new PaletteAction(toast.Title, toast.Shortcut!.Label, () => Host.RunToastAction(toast));
        var itemId = Item(index)?.Id;
        if (ExtActions(index).FirstOrDefault(a => a.Shortcut?.Matches(key, mods) == true) is { } action)
            return new PaletteAction(action.Title, action.Shortcut!.Label, () => Run(action, itemId));
        if (Item(index) is { } item && mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.P && stack.Count == 1)
            return new PaletteAction("Pin to Top", "Ctrl+Shift+P", () => TogglePin(item));
        return null;
    }

    public void Run(ExtAction action, string? itemId = null)
    {
        if (action.Submenu != null) { OpenActionMenu(action, itemId); return; }
        if (action.OnSubmit is { } submit)
        {
            if (action.Handler is { } h) Host.Activate(h);
            Host.Activate(submit, FormSubmission(stack.Count - 1));
            return;
        }
        if (action.Handler is not { } handler) { Hud.Show($"{action.Title} isn't supported yet"); return; }
        Host.Activate(handler);
    }

    /// <summary>The list's onSelectionChange and pagination: called when the palette's selection moves.</summary>
    public void SelectionChanged(int index)
    {
        if (ActiveForm != null && Editing == null && Picker == null && Menu == null) selectedIndex = index;
        if (OverlayActive || Current is not { } screen) return;
        if (Item(index) is { } item && item.Id != lastSelectionId)
        {
            lastSelectionId = item.Id;
            if (screen.OnSelectionChange is { } h) Host.Activate(h, item.Id);
        }
        if (screen.HasMore && screen.LoadMore is { } more && !loadMoreRequested && index >= visible.Count - 5)
        {
            loadMoreRequested = true;
            Host.Activate(more);
        }
    }

    // ---- Dropdown ----------------------------------------------------------------------------------------------------

    public string? DropdownValue => dropdownValues.GetValueOrDefault(stack.Count - 1);

    public string? DropdownLabel
    {
        get
        {
            if (OverlayActive || Current?.Dropdown is not { } dd || DropdownValue is not { } v) return null;
            return dd.Items.FirstOrDefault(i => i.Value == v).Title ?? v;
        }
    }

    /// <summary>Tab / Shift+Tab: the search-bar dropdown's next value, or the next field of a form.</summary>
    public bool CycleDropdown(int delta)
    {
        if (ActiveForm != null) return CycleFormField(delta);
        if (OverlayActive || Current?.Dropdown is not { Items.Count: > 0 } dd) return false;
        int i = Math.Max(0, dd.Items.ToList().FindIndex(x => x.Value == DropdownValue));
        return SelectDropdown(dd.Items[(i + delta + dd.Items.Count) % dd.Items.Count].Value);
    }

    public bool SelectDropdown(string next)
    {
        if (Current?.Dropdown is not { } dd || dd.Items.All(i => i.Value != next)) return false;
        dropdownValues[stack.Count - 1] = next;
        if (dd.StoreValue) StoreState($"dropdown.{Host.Command.Name}", next);
        if (dd.OnChange is { } h) Host.Activate(h, next);
        pendingReset = true;
        OnChange(false);
        return true;
    }

    private string? StoredState(string key) => ExtensionRegistry.State(Host.Ext.Name).GetValueOrDefault(key);
    private void StoreState(string key, string? value) => ExtensionRegistry.SetState(Host.Ext.Name, key, value);

    // ---- Navigation -----------------------------------------------------------------------------------------------------

    /// <summary>Esc / Backspace in a pushed view, or the extension's own pop(): drop the top view and tell the extension.
    /// With a form edit, option list, submenu or the preferences form open, this closes that instead.</summary>
    public void PopView()
    {
        if (CloseOverlay()) return;
        if (stack.Count <= 1) return;
        Host.ViewPopped();
        stack.RemoveAt(stack.Count - 1);
        nodes.RemoveAt(nodes.Count - 1);
        dropdownValues.Remove(stack.Count);
        formValues.Remove(stack.Count);
        queries = queries.Take(stack.Count).ToList();
        ApplyFilter();
        OnChange(true);
    }

    public string Footer
    {
        get
        {
            if (OverlayFooter is { } hint) return hint;
            var parts = new List<string> { Title };
            if (DropdownLabel is { } d) parts.Add($"{d}  (Tab to change)");
            if (IsLoading) parts.Add("Loading…");
            if (IsGrid && visible.Count > 0) parts.Add($"{visible.Count} items");
            return string.Join("  ·  ", parts);
        }
    }

    // ---- Forms ------------------------------------------------------------------------------------------------------

    /// <summary>The form on screen: the preferences form, or the extension's own Form view.</summary>
    public (List<ExtFormField> Fields, int Key)? ActiveForm
    {
        get
        {
            if (Prefs is { } p) return (p.Fields, -1);
            if (Current is { Kind: "form" } c && Failure == null) return (c.Fields, stack.Count - 1);
            return null;
        }
    }

    public JsonNode? FormValue(ExtFormField field, int key) => formValues.GetValueOrDefault(key)?.GetValueOrDefault(field.Id);

    /// <summary>Resolves each field's value when a form renders: the extension's controlled value, else ours (remembered
    /// with storeValue, the default, or the kind's empty value).</summary>
    private void SyncFormValues(List<ExtFormField> fields, int key)
    {
        var values = formValues.GetValueOrDefault(key) ?? new();
        var counts = formCounts.GetValueOrDefault(key) ?? new();
        foreach (var f in fields.Where(f => f.Kind != ExtFormField.FieldKind.Description))
        {
            if (f.Value != null)
            {
                if (f.ValueCount == null || f.ValueCount >= counts.GetValueOrDefault(f.Id)) values[f.Id] = f.Value.DeepClone();
            }
            else if (!values.ContainsKey(f.Id))
            {
                JsonNode? v = null;
                if (f.StoreValue && StoredState($"form.{Host.Command.Name}.{f.Id}") is { } s)
                    v = f.Kind == ExtFormField.FieldKind.Checkbox ? JsonValue.Create(s == "true") : JsonValue.Create(s);
                v ??= f.DefaultValue?.DeepClone();
                if (f.Kind == ExtFormField.FieldKind.Dropdown && v?.ToString() is { } dv && f.Options.All(o => o.Value != dv)) v = null;
                var resolved = v ?? f.KindDefault;
                values[f.Id] = resolved;
                // Raycast fires a dropdown's onChange with its first value.
                if (f.Kind == ExtFormField.FieldKind.Dropdown && f.OnChange is { } h && resolved?.ToString() is { Length: > 0 } first) Host.Activate(h, first);
            }
        }
        formValues[key] = values;
    }

    private void SetFormValue(ExtFormField field, int key, JsonNode? value)
    {
        if (!formValues.ContainsKey(key)) formValues[key] = new();
        formValues[key][field.Id] = value;
        if (key < 0) return; // the preferences form is ours
        if (!formCounts.ContainsKey(key)) formCounts[key] = new();
        int count = formCounts[key].GetValueOrDefault(field.Id) + 1;
        formCounts[key][field.Id] = count;
        if (field.StoreValue)
        {
            var s = value is JsonValue b && b.TryGetValue<bool>(out var on) ? (on ? "true" : "false") : value?.ToString();
            StoreState($"form.{Host.Command.Name}.{field.Id}", s);
        }
        if (field.OnChange is { } h)
        {
            if (field.IsTextLike) Host.Activate(h, value?.DeepClone(), count); else Host.Activate(h, value?.DeepClone());
        }
    }

    /// <summary>Action.SubmitForm's argument: every field's value by id.</summary>
    public JsonObject FormSubmission(int key)
    {
        var output = new JsonObject();
        foreach (var f in Current?.Fields ?? new())
        {
            if (f.Kind == ExtFormField.FieldKind.Description) continue;
            var v = formValues.GetValueOrDefault(key)?.GetValueOrDefault(f.Id);
            output[f.Id] = (v ?? f.KindDefault)?.DeepClone();
        }
        return output;
    }

    // ---- Overlay rows, actions, footer -----------------------------------------------------------------------------------

    private List<ExtRow>? OverlayRows()
    {
        if (Menu != null)
        {
            var items = ActionMenuItems;
            if (items.Count == 0) return new() { new ExtRow(Current?.IsLoading == true ? "Loading…" : "No actions", "", Glyph: "") };
            return items.Select(a => new ExtRow(a.Submenu == null ? a.Title : a.Title + " ›", "", a.Shortcut?.Label ?? "", a.Icon, Glyph: "")).ToList();
        }
        if (Editing is { } e)
        {
            var shown = e.Field.Kind == ExtFormField.FieldKind.Password ? "" : e.Field.Display(JsonValue.Create(e.Draft));
            return new() { new ExtRow(e.Field.Title, "↵ saves  ·  Esc cancels", shown, Glyph: e.Field.Glyph) };
        }
        if (Picker is { } p)
        {
            var options = PickerOptions;
            if (options.Count == 0) return new() { new ExtRow("No matching options", "", Glyph: "") };
            var current = FormValue(p.Field, p.Key);
            var chosen = current is JsonArray arr ? arr.Select(x => x?.ToString() ?? "").ToHashSet() : new HashSet<string> { current?.ToString() ?? "" };
            return options.Select(o => new ExtRow(o.Title, "", chosen.Contains(o.Value) ? "✓" : "", Glyph: "")).ToList();
        }
        if (ActiveForm is not { } form) return null;
        if (form.Fields.Count == 0) return new() { new ExtRow($"{Host.Ext.Title} has no preferences", "", Glyph: "") };
        var rows = form.Fields.Select(f =>
        {
            if (f.Kind == ExtFormField.FieldKind.Description) return new ExtRow(f.Text ?? "", f.Title, Glyph: f.Glyph);
            var value = FormValue(f, form.Key);
            var subtitle = f.Info ?? f.Placeholder ?? "";
            if (!ExtPreference.HasValue(value) && f.Required) subtitle = "Required" + (subtitle.Length == 0 ? "" : "  ·  " + subtitle);
            if (!string.IsNullOrEmpty(f.Error)) subtitle = "⚠ " + f.Error;
            var glyph = f.Kind == ExtFormField.FieldKind.Checkbox && ExtFormField.IsOn(value) ? "" : f.Glyph;
            return new ExtRow(f.Title + (f.Required ? " *" : ""), subtitle, f.Display(value), Glyph: glyph);
        }).ToList();
        if (Prefs?.Arguments == true) rows[0] = rows[0] with { Section = $"{Host.Command.Title} needs its arguments" };
        else if (Prefs?.Blocked == true) rows[0] = rows[0] with { Section = $"{Host.Ext.Title} needs a few settings first" };
        return rows;
    }

    private List<(string Title, string Value)> PickerOptions
    {
        get
        {
            if (Picker is not { } p) return new();
            var q = overlayQuery.ToLowerInvariant();
            return p.Field.Options.Where(o => q.Length == 0 || o.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || o.Value.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    /// <summary>The form's own actions: Save for preferences, the extension's action panel for its forms.</summary>
    private List<(string Title, string? Shortcut, Action Run)> FormActions()
    {
        if (Prefs is { } p)
        {
            return new() { (p.Arguments ? $"Run {Host.Command.Title}" : "Save Preferences", null, SavePreferences), ("Cancel", "Esc", () => CloseOverlay()) };
        }
        return (Current?.RootActions ?? Array.Empty<ExtAction>()).Select(a => (a.Title, a.Shortcut?.Label, (Action)(() => Run(a)))).ToList();
    }

    private List<PaletteAction>? OverlayActions(int index)
    {
        var list = new List<(string Title, string? Shortcut, Action Run)>();
        if (Menu is { } menu)
        {
            var items = ActionMenuItems;
            if (index >= 0 && index < items.Count)
            {
                var a = items[index];
                list.Add((a.Title, null, () =>
                {
                    if (a.Submenu != null) { OpenActionMenu(a, menu.ItemId); return; }
                    Menu = null;
                    overlayQuery = "";
                    OnChange(true);
                    Run(a, menu.ItemId);
                }));
            }
            list.Add(("Back", "Esc", () => CloseOverlay()));
        }
        else if (Editing is { } e)
        {
            list.Add(($"Save {e.Field.Title}", null, () => CommitEdit(null)));
            var formActions = FormActions();
            if (formActions.Count > 0)
            {
                var primary = formActions[0];
                list.Add(($"Save and {primary.Title}", null, () => { CommitEdit(null); primary.Run(); }));
            }
            list.Add(("Cancel Editing", "Esc", CancelEdit));
        }
        else if (Picker != null)
        {
            var options = PickerOptions;
            if (index >= 0 && index < options.Count)
            {
                var option = options[index];
                list.Add(($"Choose {option.Title}", null, () => Pick(option.Value)));
            }
            list.Add(("Back to the Form", "Esc", () => CloseOverlay()));
        }
        else if (ActiveForm is { } form)
        {
            if (index >= 0 && index < form.Fields.Count)
            {
                var f = form.Fields[index];
                int key = form.Key;
                switch (f.Kind)
                {
                    case ExtFormField.FieldKind.Checkbox: list.Add(($"Toggle {f.Title}", null, () => Toggle(f, key, index))); break;
                    case ExtFormField.FieldKind.Dropdown or ExtFormField.FieldKind.Tags: list.Add(($"Choose {f.Title}…", null, () => BeginPick(f, key, index))); break;
                    case ExtFormField.FieldKind.Description: break;
                    case ExtFormField.FieldKind.File:
                        list.Add(($"Choose {f.Title}…", null, () => ChooseFiles(f, key, index)));
                        break;
                    default: list.Add(($"Edit {f.Title}", null, () => BeginEdit(f, key, index, null))); break;
                }
            }
            list.AddRange(FormActions());
            // Ctrl+↵ still submits; typing the paths comes after the form's own actions.
            if (index >= 0 && index < form.Fields.Count && form.Fields[index] is { Kind: ExtFormField.FieldKind.File } file)
            {
                int fileKey = form.Key, fileIndex = index;
                list.Add(($"Type {file.Title} Paths…", null, () => BeginEdit(file, fileKey, fileIndex, null)));
            }
        }
        else
        {
            return null;
        }
        var output = list.Select((a, i) => new PaletteAction(a.Title, i == 0 ? "↵" : i == 1 ? "Ctrl+↵" : a.Shortcut ?? "", a.Run)).ToList();
        if (Prefs == null && Editing == null && Picker == null) output.Add(ConfigureAction);
        return output;
    }

    private string? OverlayFooter
    {
        get
        {
            if (Menu is { } m) return $"{string.Join(" › ", m.Path)}  ·  ↵ run  ·  Esc back";
            if (Editing is { } e) return $"Editing {e.Field.Title}  ·  ↵ save  ·  Tab next field  ·  Esc cancel";
            if (Picker is { } p) return $"{p.Field.Title}  ·  ↵ choose  ·  Esc back";
            if (Prefs is { } pf) return $"{Title}  ·  ↵ edit  ·  Ctrl+↵ {(pf.Arguments ? "run" : "save")}  ·  Esc cancel";
            if (ActiveForm != null) return $"{Title}  ·  ↵ edit field  ·  Ctrl+↵ {FormActions().FirstOrDefault().Title ?? "submit"}";
            return null;
        }
    }

    // ---- Action submenus ----------------------------------------------------------------------------------------------

    private void OpenActionMenu(ExtAction action, string? itemId)
    {
        if (action.OnOpen is { } h) Host.Activate(h);
        var path = Menu != null && Menu.ItemId == itemId ? Menu.Path.ToList() : new List<string>();
        path.Add(action.Title);
        Menu = new ActionMenu(itemId, path);
        overlayQuery = "";
        preferredSelection = 0;
        OnChange(true);
    }

    /// <summary>The open submenu's actions, looked up in the latest render (onOpen may have filled it in).</summary>
    private List<ExtAction> ActionMenuItems
    {
        get
        {
            if (Menu is not { } menu) return new();
            IReadOnlyList<ExtAction> list = menu.ItemId != null && visible.FirstOrDefault(i => i.Id == menu.ItemId) is { } item
                ? item.Actions
                : Current is { } screen ? (visible.Count == 0 && screen.EmptyActions.Count > 0 ? screen.EmptyActions : screen.RootActions) : Array.Empty<ExtAction>();
            foreach (var title in menu.Path)
            {
                if (list.FirstOrDefault(a => a.Title == title && a.Submenu != null)?.Submenu is not { } sub) return new();
                list = sub;
            }
            var q = overlayQuery;
            return list.Where(a => q.Length == 0 || a.Title.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    // ---- Typing in an overlay -----------------------------------------------------------------------------------------

    private void OverlayQueryChanged(string text)
    {
        if (Editing is { } e)
        {
            if (e.Field.Kind != ExtFormField.FieldKind.Password) { Editing = e with { Draft = text }; overlayQuery = text; }
            return;
        }
        if (Picker != null || Menu != null)
        {
            if (text != overlayQuery) { overlayQuery = text; preferredSelection = 0; }
            return;
        }
        if (ActiveForm is not { } form || text.Length == 0 || selectedIndex < 0 || selectedIndex >= form.Fields.Count) { overlayQuery = ""; return; }
        var f = form.Fields[selectedIndex];
        overlayQuery = "";
        switch (f.Kind)
        {
            case ExtFormField.FieldKind.Checkbox:
                if (text == " ") Toggle(f, form.Key, selectedIndex);
                else OnChange(false); // clear the typed character from the search field
                break;
            case ExtFormField.FieldKind.Dropdown or ExtFormField.FieldKind.Tags:
                BeginPick(f, form.Key, selectedIndex, text);
                break;
            case ExtFormField.FieldKind.Description:
                OnChange(false);
                break;
            default:
                BeginEdit(f, form.Key, selectedIndex, text);
                break;
        }
    }

    /// <summary>Tab / Shift+Tab: save the field being edited and move to the next (previous) one.</summary>
    private bool CycleFormField(int delta)
    {
        if (ActiveForm is not { Fields.Count: > 0 } form) return false;
        int index = selectedIndex;
        if (Editing is { } e) { index = e.Index; CommitEdit(null); }
        else if (Picker is { } p) { index = p.Index; CloseOverlay(); }
        preferredSelection = (index + delta + form.Fields.Count) % form.Fields.Count;
        selectedIndex = preferredSelection.Value;
        OnChange(true);
        return true;
    }

    public void BeginEdit(ExtFormField field, int key, int index, string? initial)
    {
        var start = initial ?? field.EditableText(FormValue(field, key));
        // A password is typed in the PasswordBox the palette lays over the field, never into the search field.
        if (field.Kind == ExtFormField.FieldKind.Password) start = "";
        Editing = new FormEdit(field, key, index, start);
        overlayQuery = start;
        OnChange(true);
    }

    /// <summary>Saves the edit; `secret` is the PasswordBox's text for a password field.</summary>
    public void CommitEdit(string? secret)
    {
        if (Editing is not { } e) return;
        Editing = null;
        overlayQuery = "";
        var text = secret ?? e.Draft;
        // A file picker's paths, typed: "a | b" ('|' can't be in a Windows path) → ["a", "b"].
        if (e.Field.Kind == ExtFormField.FieldKind.File)
            SetFormValue(e.Field, e.Key, new JsonArray(text.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).Select(x => (JsonNode?)JsonValue.Create(ExtensionHost.FilePath(x))).ToArray()));
        else SetFormValue(e.Field, e.Key, JsonValue.Create(text));
        preferredSelection = e.Index;
        OnChange(true);
    }

    /// <summary>Form.FilePicker on Windows: the common item dialog (Native/FileOpenDialog.cs), shown by the palette over
    /// itself; files or folders, one or several, as the field asks. Without a picker (a test, or no window) the paths are
    /// typed instead.</summary>
    public Func<ExtFormField, List<string>?>? PickFiles { get; set; }
    /// <summary>Tests: answers the file dialog.</summary>
    internal static Func<ExtFormField, List<string>?>? FilePickerOverride { get; set; }

    private void ChooseFiles(ExtFormField field, int key, int index)
    {
        if ((FilePickerOverride ?? PickFiles) is not { } pick) { BeginEdit(field, key, index, null); return; }
        if (pick(field) is not { } paths) return; // cancelled
        if (!field.AllowMultiple && paths.Count > 1) paths = paths.Take(1).ToList();
        SetFormValue(field, key, new JsonArray(paths.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()));
        preferredSelection = index;
        OnChange(true);
    }

    /// <summary>The PasswordBox's text as it's typed (it never goes through the search field).</summary>
    public void SetSecretDraft(string text)
    {
        if (Editing is { Field.Kind: ExtFormField.FieldKind.Password } e) Editing = e with { Draft = text };
    }

    public void CancelEdit()
    {
        if (Editing is not { } e) return;
        Editing = null;
        overlayQuery = "";
        preferredSelection = e.Index;
        OnChange(true);
    }

    private void Toggle(ExtFormField field, int key, int index)
    {
        SetFormValue(field, key, JsonValue.Create(!ExtFormField.IsOn(FormValue(field, key))));
        preferredSelection = index;
        OnChange(true);
    }

    private void BeginPick(ExtFormField field, int key, int index, string filter = "")
    {
        Picker = new FormPick(field, key, index);
        overlayQuery = filter;
        var v = FormValue(field, key)?.ToString();
        preferredSelection = filter.Length == 0 ? Math.Max(0, field.Options.ToList().FindIndex(o => o.Value == v)) : 0;
        OnChange(true);
    }

    private void Pick(string value)
    {
        if (Picker is not { } p) return;
        Picker = null;
        overlayQuery = "";
        if (p.Field.Kind == ExtFormField.FieldKind.Tags)
        {
            var list = (FormValue(p.Field, p.Key) as JsonArray ?? new()).Select(x => x?.ToString() ?? "").ToList();
            if (!list.Remove(value)) list.Add(value);
            SetFormValue(p.Field, p.Key, new JsonArray(list.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()));
        }
        else
        {
            SetFormValue(p.Field, p.Key, JsonValue.Create(value));
        }
        preferredSelection = p.Index;
        OnChange(true);
    }

    /// <summary>Esc / Backspace on an empty field: leave the submenu, the edit, the option list or the preferences form.</summary>
    public bool CloseOverlay()
    {
        if (Menu is { } menu)
        {
            var path = menu.Path.Take(menu.Path.Count - 1).ToList();
            Menu = path.Count == 0 ? null : menu with { Path = path };
            overlayQuery = "";
            OnChange(true);
            return true;
        }
        if (Editing != null) { CancelEdit(); return true; }
        if (Picker is { } p)
        {
            Picker = null;
            overlayQuery = "";
            preferredSelection = p.Index;
            OnChange(true);
            return true;
        }
        if (Prefs is not { } prefs) return false;
        Prefs = null;
        overlayQuery = "";
        if (prefs.After is After.Launch or After.Close) Host.OnPopToRoot(); // the command never ran
        else OnChange(true);
        return true;
    }

    /// <summary>A push or pop replaced the view: drop any edit in progress.</summary>
    private void EndOverlays(bool keepPrefs)
    {
        Editing = null;
        Picker = null;
        Menu = null;
        if (!keepPrefs) Prefs = null;
        overlayQuery = "";
    }

    // ---- Preferences and arguments ------------------------------------------------------------------------------------

    /// <summary>The preferences form for this command (the extension's and the command's preferences).</summary>
    public void ShowPreferences(After after, bool blocked = false)
    {
        var declared = ExtensionRegistry.DeclaredPreferences(Host.Ext, Host.Command);
        var fields = declared.Select(ExtFormField.FromPreference).ToList();
        var values = ExtensionRegistry.Preferences(Host.Ext, Host.Command).Values;
        formValues[-1] = fields.ToDictionary(f => f.Id, f => (values[f.Id] ?? f.KindDefault)?.DeepClone());
        EndOverlays(keepPrefs: true);
        // A running command restarts with the new values; one that never started starts or just saves.
        if (after == After.Relaunch && !HasRendered && !Host.IsRunning) after = Host.Command.IsView ? After.Launch : After.Close;
        Prefs = new PrefsForm(fields, after, Blocked: blocked);
        preferredSelection = Math.Max(0, fields.FindIndex(f => f.Required && !ExtPreference.HasValue(formValues[-1].GetValueOrDefault(f.Id))));
        selectedIndex = preferredSelection.Value;
        OnChange(true);
    }

    /// <summary>Starts the command, asking for its required arguments first.</summary>
    public void Start()
    {
        if (ExtensionRegistry.MissingArguments(Host.Command, Host.LaunchOptions.Arguments).Count == 0) Host.Start();
        else ShowArguments();
    }

    private void ShowArguments()
    {
        var fields = ExtensionRegistry.DeclaredArguments(Host.Command).Select(ExtFormField.FromPreference).ToList();
        formValues[-1] = fields.ToDictionary(f => f.Id, f => (Host.LaunchOptions.Arguments[f.Id] ?? f.KindDefault)?.DeepClone());
        EndOverlays(keepPrefs: false);
        Prefs = new PrefsForm(fields, After.Launch, Arguments: true);
        preferredSelection = 0;
        selectedIndex = 0;
        OnChange(true);
    }

    public void SavePreferences()
    {
        if (Prefs is not { } p) return;
        var values = formValues.GetValueOrDefault(-1) ?? new();
        int missing = p.Fields.FindIndex(f => f.Required && !ExtPreference.HasValue(values.GetValueOrDefault(f.Id)));
        if (missing >= 0)
        {
            Host.OnToast($"{p.Fields[missing].Title} is required", "Failure");
            preferredSelection = missing;
            OnChange(true);
            return;
        }
        if (p.Arguments)
        {
            var args = new JsonObject();
            foreach (var (k, v) in values.Where(kv => ExtPreference.HasValue(kv.Value))) args[k] = v?.DeepClone();
            Host.LaunchOptions.Arguments = args;
            Prefs = null;
            overlayQuery = "";
            if (!Host.Command.IsView) Host.OnCloseMainWindow();
            OnChange(true);
            Host.Start();
            return;
        }
        var ids = p.Fields.Select(f => f.Id).ToHashSet();
        if (!ExtensionRegistry.SavePreferences(Host.Ext, values.Where(kv => ids.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value)))
        {
            Host.OnToast($"Couldn't save {ExtensionRegistry.PreferencesFile(Host.Ext)}", "Failure");
            return;
        }
        Prefs = null;
        overlayQuery = "";
        ExtensionHost.Log($"[{Host.Ext.Name}/{Host.Command.Name}] saved preferences ({string.Join(", ", ids.Order())})");
        switch (p.After)
        {
            case After.Launch:
                if (!Host.Command.IsView) Host.OnCloseMainWindow();
                OnChange(true);
                Host.Start();
                break;
            case After.Relaunch:
                ResetForRelaunch();
                OnChange(true);
                Host.Relaunch();
                break;
            case After.Close:
                Host.OnToast("Preferences saved", "Success");
                Host.OnPopToRoot();
                break;
        }
    }

    private void ResetForRelaunch()
    {
        stack = new();
        nodes = new();
        queries = new() { "" };
        visible = new();
        dropdownValues.Clear();
        formValues.Clear();
        formCounts.Clear();
        Failure = null;
        lastSelectionId = null;
        searchEvents = 0;
    }
}

/// <summary>A row as the session describes it; the palette turns it into a drawn Row with its icon.</summary>
internal sealed record ExtRow(string Title, string Subtitle, string Accessory = "", JsonNode? Icon = null, string? Section = null, string Glyph = "", ExtItem? Item = null);
