// Menu-bar commands (Raycast's `mode: "menu-bar"`, MenuBarExtra) on Windows: a port of macos/Sources/Extensions/
// ExtensionMenuBar.swift for a system without a menu bar. Each activated command is a submenu of BetterPalette's tray
// menu (Native/MessageWindow.cs's TrayItem), named after the command and whatever title it renders ("Fixture 3").
//
// bp-overlay.js turns MenuBarExtra and its Item / Section / Submenu / Separator into host elements, so a menu-bar
// command renders like a view command and its tree arrives in UI/render:
//   menu-bar-extra {title, icon, tooltip, isLoading} > menu-bar-extra-item {title, subtitle, onAction},
//   menu-bar-extra-section {title}, menu-bar-extra-submenu {title}, menu-bar-extra-separator
//
// Lifecycle: a command is activated from root search (↵, or Ctrl+K → Activate Menu Bar Command), remembered in
// extensions\<name>\state.json ("menubar.<command>" = "1", the Mac's key) and restored a few seconds after launch.
// - Every run is one shot: a Node process starts, the command renders, and the process ends a moment after it stops
//   loading (30 s at most). No Node process is ever left running for a menu; the tray shows the last tree.
// - The manifest's `interval` is honoured sparingly: one timer per activated command, never more often than once a
//   minute (Raycast allows 10 s; a process per refresh is too dear for that), and only while the command is activated.
//   Commands without an interval refresh when the tray menu is opened (for the next time it opens) and on Refresh.
// - Clicking an item whose process has ended runs the command again, finds the same item by position and title, and
//   fires its onAction (as on the Mac).
// Nothing here runs at startup unless a menu-bar command is activated: no timer, no process.

using System.Text.Json.Nodes;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette.Extensions;

/// <summary>One activated menu-bar command: its last tree, and the one-shot runs that refresh it.</summary>
internal sealed class MenuBarCommand
{
    /// <summary>One clickable item: where it is in the tree (child indexes from the root), its title and handler.</summary>
    public sealed record Target(IReadOnlyList<int> Path, string Title, string? Handler);

    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);

    public string Action { get; }
    public InstalledExtension Ext { get; }
    public ExtensionCommand Command { get; }
    public ExtNode? Root { get; private set; }
    public string? Failure { get; private set; }
    public int Runs { get; private set; }
    public DateTime LastRun { get; private set; }
    public bool IsRunning => host?.IsRunning == true;
    public bool IsLoading => Root == null || Root.Bool("isLoading") == true;
    public bool HasTimer => timer != null;
    public TimeSpan? Interval => timer?.Interval;
    /// <summary>Called after every render, failure and end of a run.</summary>
    public Action OnUpdate { get; set; } = () => { };

    private readonly Dispatcher ui;
    private ExtensionHost? host;
    private DispatcherTimer? timer, stop;
    private Target? pendingClick;

    public MenuBarCommand(InstalledExtension ext, ExtensionCommand command, Dispatcher ui)
    {
        Ext = ext;
        Command = command;
        Action = ExtensionRegistry.Action(ext, command);
        this.ui = ui;
        if (command.Interval is { } every)
        {
            timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = every < MinimumInterval ? MinimumInterval : every };
            timer.Tick += (_, _) => { if (!IsRunning) Run("Background"); };
            timer.Start();
        }
    }

    /// <summary>Starts one run (launch type "User" or "Background"); a run already going is left alone.</summary>
    public void Run(string type)
    {
        if (IsRunning) return;
        EndRun();
        Runs++;
        LastRun = DateTime.UtcNow;
        Failure = null;
        var h = new ExtensionHost(Ext, Command, ui) { LaunchOptions = new ExtLaunchOptions { Type = type } };
        h.OnRender = views => { if (host == h) Rendered(views.Count > 0 ? views[^1] : null); };
        h.OnFailure = message =>
        {
            if (host != h) return;
            Failure = message;
            ExtensionHost.Log($"[{Action}] menu bar: {message}");
            EndRun();
            OnUpdate();
        };
        h.OnNeedsPreferences = missing =>
        {
            Failure = "Needs preferences: " + string.Join(", ", missing);
            OnUpdate();
        };
        h.OnToast = (text, _) => Hud.Show(text);
        h.OnOpenPreferences = () => ExtensionMenuBar.OpenCommand(Action, new ExtLaunchOptions(), true);
        h.OnLaunchCommand = (action, options) => ExtensionMenuBar.OpenCommand(action, options, false);
        ExtensionMenuBar.PrepareHost?.Invoke(h);
        host = h;
        h.Start();
        if (host == h) StopAfter(TimeSpan.FromSeconds(30)); // whatever happens, the process doesn't outlive this
    }

    private void Rendered(ExtNode? node)
    {
        Root = node;
        Failure = null;
        bool fired = false;
        if (pendingClick is { } target && node != null && (Find(target, node) != null || !IsLoading))
        {
            pendingClick = null;
            fired = Fire(target);
        }
        // Settled: the process ends in a moment (later after a click, whose action may still be working).
        if (fired) StopAfter(TimeSpan.FromSeconds(8));
        else if (!IsLoading && pendingClick == null) StopAfter(TimeSpan.FromSeconds(1.5));
        OnUpdate();
    }

    private void StopAfter(TimeSpan delay)
    {
        stop?.Stop();
        var mine = host;
        stop = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = delay };
        stop.Tick += (_, _) =>
        {
            if (host != mine) return;
            EndRun();
            OnUpdate();
        };
        stop.Start();
    }

    private void EndRun()
    {
        stop?.Stop();
        stop = null;
        var h = host;
        host = null;
        h?.Stop();
    }

    /// <summary>Runs an item's onAction; if the command's process has ended, runs the command again first.</summary>
    public void Click(Target target)
    {
        if (IsRunning && Root != null && Fire(target)) { StopAfter(TimeSpan.FromSeconds(8)); return; }
        EndRun();
        pendingClick = target;
        Run("User");
    }

    private bool Fire(Target target)
    {
        if (Root == null || host == null || Find(target, Root) is not { } handler) return false;
        host.Activate(handler, new JsonObject { ["type"] = "left-click" });
        return true;
    }

    /// <summary>Ends everything of this command (deactivated, uninstalled, quitting).</summary>
    public void Remove()
    {
        timer?.Stop();
        timer = null;
        pendingClick = null;
        EndRun();
    }

    // ---- The tree as a menu ------------------------------------------------------------------------------------------

    /// <summary>The tray submenu's label: the command's title and what it renders as its own ("Fixture Menu  ·  Fixture 3").</summary>
    public string Label
    {
        get
        {
            var title = Root?.Str("title");
            return string.IsNullOrEmpty(title) || title == Command.Title ? Command.Title : $"{Command.Title}  ·  {title}";
        }
    }

    /// <summary>Every clickable item of the last tree, in menu order.</summary>
    public List<Target> Targets()
    {
        var output = new List<Target>();
        void Walk(ExtNode node, List<int> path)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                var here = path.Append(i).ToList();
                if (child.Type == "menu-bar-extra-item") output.Add(new Target(here, child.Str("title") ?? "", child.Str("onAction")));
                else if (child.Type is "menu-bar-extra-section" or "menu-bar-extra-submenu") Walk(child, here);
            }
        }
        if (Root != null) Walk(Root, new());
        return output;
    }

    /// <summary>The item at `target`'s path in a (newer) tree if it's still the same item, else the first item with its
    /// title: its handler.</summary>
    public static string? Find(Target target, ExtNode root)
    {
        var node = root;
        foreach (int i in target.Path)
        {
            if (i < 0 || i >= node.Children.Count) { node = root; break; }
            node = node.Children[i];
        }
        if (node.Type == "menu-bar-extra-item" && node.Str("title") == target.Title && node.Str("onAction") is { } same) return same;
        string? Search(ExtNode n)
        {
            if (n.Type == "menu-bar-extra-item" && n.Str("title") == target.Title && n.Str("onAction") is { } h) return h;
            foreach (var c in n.Children) if (Search(c) is { } found) return found;
            return null;
        }
        return Search(root);
    }

    /// <summary>The tray submenu: the command's items (sections set off by separators, items without an onAction greyed
    /// out, as Raycast shows them), then Refresh, Configure and Deactivate.</summary>
    public List<TrayItem> Menu()
    {
        var items = new List<TrayItem>();
        if (Root != null) Add(Root.Children, new List<int>(), items);
        else items.Add(new TrayItem(Failure == null ? $"Loading {Command.Title}…" : Command.Title, null));
        if (Failure is { } failure)
        {
            Separate(items);
            items.Add(new TrayItem("⚠ " + Escape(failure.Length > 80 ? failure[..80] : failure), null));
        }
        Separate(items);
        items.Add(new TrayItem("Refresh", () => Run("User")));
        items.Add(new TrayItem($"Configure {Escape(Ext.Title)}…", () => ExtensionMenuBar.OpenCommand(Action, new ExtLaunchOptions(), true)));
        items.Add(new TrayItem($"Deactivate {Escape(Command.Title)}", () => ExtensionMenuBar.Deactivate(Action)));
        return items;
    }

    private static string Escape(string text) => text.Replace("&", "&&", StringComparison.Ordinal).Replace('\t', ' ').Replace('\n', ' ');

    private static void Separate(List<TrayItem> items)
    {
        if (items.Count > 0 && items[^1].Title != "-") items.Add(new TrayItem("-", null));
    }

    private void Add(IReadOnlyList<ExtNode> nodes, List<int> path, List<TrayItem> into)
    {
        bool afterSection = false;
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var here = path.Append(i).ToList();
            switch (node.Type)
            {
                case "menu-bar-extra-section":
                    Separate(into);
                    if (node.Str("title") is { Length: > 0 } header) into.Add(new TrayItem(Escape(header), null));
                    Add(node.Children, here, into);
                    afterSection = true;
                    continue;
                case "menu-bar-extra-separator":
                    Separate(into);
                    break;
                case "menu-bar-extra-item":
                    if (afterSection) Separate(into);
                    var title = Escape(node.Str("title") ?? "");
                    // A tab right-aligns what follows, the way menus show accelerators: the subtitle goes there.
                    if (node.Str("subtitle") is { Length: > 0 } subtitle) title += "\t" + Escape(subtitle);
                    var target = new Target(here, node.Str("title") ?? "", node.Str("onAction"));
                    into.Add(new TrayItem(title, target.Handler == null ? null : () => Click(target)));
                    break;
                case "menu-bar-extra-submenu":
                    if (afterSection) Separate(into);
                    var children = new List<TrayItem>();
                    Add(node.Children, here, children);
                    into.Add(new TrayItem(Escape(node.Str("title") ?? ""), null, Children: children));
                    break;
                default:
                    continue;
            }
            afterSection = false;
        }
        if (into.Count > 0 && into[^1].Title == "-") into.RemoveAt(into.Count - 1);
    }

    /// <summary>A menu as text, for tests: "(…)" is greyed out, "---" a separator, "a > [b, c]" a submenu.</summary>
    public static string Dump(IEnumerable<TrayItem> items) => string.Join(", ", items.Select(item =>
        item.Title == "-" ? "---"
        : item.Children is { } children ? $"{item.Title} > [{Dump(children)}]"
        : item.Run == null ? $"({item.Title.Replace("\t", " | ")})" : item.Title.Replace("\t", " | ")));
}

/// <summary>The activated menu-bar commands.</summary>
internal static class ExtensionMenuBar
{
    private static readonly Dictionary<string, MenuBarCommand> active = new();
    public static IReadOnlyDictionary<string, MenuBarCommand> Active => active;

    /// <summary>Opens a command in the palette (set by the palette): launchCommand from a menu-bar command, and
    /// Configure (`true`: its preferences form).</summary>
    public static Action<string, ExtLaunchOptions, bool> OpenCommand { get; set; } = (_, _, _) => { };
    /// <summary>Tests: set up each new host (capture side effects) before it starts.</summary>
    public static Action<ExtensionHost>? PrepareHost { get; set; }
    /// <summary>The tray menu changed (a command rendered or went away).</summary>
    public static Action OnUpdate { get; set; } = () => { };

    private static string StateKey(ExtensionCommand command) => "menubar." + command.Name;

    public static bool IsActivated(InstalledExtension ext, ExtensionCommand command) =>
        ExtensionRegistry.State(ext.Name).GetValueOrDefault(StateKey(command)) == "1";

    /// <summary>Brings the remembered menu-bar commands up (once each) and drops those that are gone, switched off in
    /// Settings or not allowed by the managed policy. Cheap when there are none: it reads state.json only for
    /// extensions that have a menu-bar command. Never in test runs.</summary>
    public static void Sync(Dispatcher ui)
    {
        if (Settings.IsTestRun) return;
        var disabled = Settings.Data.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ext in ExtensionRegistry.Installed)
        {
            if (!ext.Commands.Any(c => c.IsMenuBar) || ManagedPolicy.Current.ExtensionBlockReason(ext.Name) != null) continue;
            var state = ExtensionRegistry.State(ext.Name);
            foreach (var c in ext.Commands.Where(c => c.IsMenuBar && state.GetValueOrDefault(StateKey(c)) == "1"))
            {
                var action = ExtensionRegistry.Action(ext, c);
                if (!disabled.Contains(action)) wanted.Add(action);
            }
        }
        foreach (var action in active.Keys.Where(a => !wanted.Contains(a)).ToList()) Drop(action);
        foreach (var action in wanted.Where(a => !active.ContainsKey(a))) Start(action, ui);
    }

    private static MenuBarCommand? Start(string action, Dispatcher ui)
    {
        if (ExtensionRegistry.Find(action) is not { } found || !found.Command.IsMenuBar) return null;
        var item = new MenuBarCommand(found.Ext, found.Command, ui) { OnUpdate = () => OnUpdate() };
        active[action] = item;
        item.Run("Background");
        return item;
    }

    private static void Drop(string action)
    {
        if (active.Remove(action, out var item)) item.Remove();
        OnUpdate();
    }

    public static MenuBarCommand? Activate(string action, Dispatcher ui)
    {
        if (ExtensionRegistry.Find(action) is not { } found || !found.Command.IsMenuBar) return null;
        ExtensionRegistry.SetState(found.Ext.Name, StateKey(found.Command), "1");
        return active.GetValueOrDefault(action) ?? Start(action, ui);
    }

    public static void Deactivate(string action)
    {
        if (ExtensionRegistry.Find(action) is { } found) ExtensionRegistry.SetState(found.Ext.Name, StateKey(found.Command), null);
        Drop(action);
    }

    /// <summary>Every command of an extension (it is being uninstalled or switched off).</summary>
    public static void DropExtension(string name)
    {
        foreach (var action in active.Where(kv => kv.Value.Ext.Name == name).Select(kv => kv.Key).ToList()) Drop(action);
    }

    public static void StopAll()
    {
        foreach (var action in active.Keys.ToList()) Drop(action);
    }

    /// <summary>↵ on a menu-bar command in root search: activate it, or refresh it if it's already there.</summary>
    public static void LaunchFromRoot(string action, Dispatcher ui)
    {
        if (active.TryGetValue(action, out var item))
        {
            item.Run("User");
            Hud.Show($"Refreshed {item.Command.Title}");
            return;
        }
        if (Activate(action, ui) is { } started)
            Hud.Show(Settings.Data.ShowTrayIcon
                ? $"{started.Command.Title} is in BetterPalette's tray menu (right-click the icon)"
                : $"{started.Command.Title} is on, but the tray icon is hidden: show it in Settings → General");
    }

    /// <summary>Root Ctrl+K actions for a menu-bar command.</summary>
    public static List<PaletteAction> PaletteActions(string action, Dispatcher ui)
    {
        if (ExtensionRegistry.Find(action) is not { } found || !found.Command.IsMenuBar) return new();
        if (IsActivated(found.Ext, found.Command))
            return new() { new PaletteAction("Deactivate Menu Bar Command", "", () => { Deactivate(action); Hud.Show($"{found.Command.Title} is off"); }) };
        return new() { new PaletteAction("Activate Menu Bar Command", "", () => LaunchFromRoot(action, ui)) };
    }

    /// <summary>The tray menu's lines for the activated commands (none: nothing). Opening the menu also refreshes a
    /// command that has no interval and hasn't run for a minute, so the next opening is fresh.</summary>
    public static List<TrayItem> TrayItems()
    {
        var items = new List<TrayItem>();
        foreach (var item in active.Values.OrderBy(i => i.Command.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            items.Add(new TrayItem(item.Label.Replace("&", "&&", StringComparison.Ordinal), null, Children: item.Menu()));
            if (!item.HasTimer && !item.IsRunning && DateTime.UtcNow - item.LastRun > MenuBarCommand.MinimumInterval) item.Run("User");
        }
        if (items.Count > 0) items.Add(new TrayItem("-", null));
        return items;
    }
}
