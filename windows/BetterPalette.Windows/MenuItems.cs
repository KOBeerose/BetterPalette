// Search Menu Items (`m`/`menu`, cmd:menu): every enabled command in the menus of the window the palette was opened
// over, with its shortcut; ↵ runs it. The Windows side of macos/Sources/MenuItems.swift (PARITY item 17).
//
// - Classic menu bars (GetMenu): read straight from the menu handle with GetMenuItemInfo. That sends the app no
//   message, so a hung app can't hang us, and nothing opens on screen. ↵ posts the item's WM_COMMAND to the window.
// - Apps that draw their own menu bar (WinUI, WPF, Electron, Qt): UI Automation (System.Windows.Automation, part
//   of the WPF framework, no package). Their submenus only exist while open, so the walk expands each menu
//   (ExpandCollapsePattern), reads its items and collapses it again; ↵ walks the same path and Invokes the item.
// - Both run on a background thread with a timeout (Load), never on the UI thread.
// - Items are disabled ones left out (as on the Mac), separators and owner-drawn items too. A menu's state is
//   what the app last set: an app that enables items only as its menu opens shows them as they were then.

using System.Windows.Automation;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>A menu, or an item in one: from a menu handle, UI Automation, or made up (the self-test).</summary>
internal sealed record MenuNode(string Title, string Shortcut, bool Enabled, IReadOnlyList<MenuNode> Children, uint CommandId = 0)
{
    public bool IsSeparator => Title.Length == 0;
}

/// <summary>One command: "Export as PDF…" in "File › Export". Path joins the titles with " › ", as the Mac's (pins use it).</summary>
internal sealed record MenuCommand(string Title, string Path, string Shortcut, uint CommandId, bool ViaAutomation)
{
    public string Parent => Path.Length > Title.Length + 3 ? Path[..^(Title.Length + 3)] : "";
}

/// <summary>What Load found: the commands, how they were read, and the app they belong to.</summary>
internal sealed record MenuSet(IntPtr Window, string AppName, string AppKey, string ExePath, List<MenuCommand> Commands, string? Problem);

internal static class MenuItems
{
    public const string Separator = " › ";

    // ---- Pure: text, flattening, search ------------------------------------------------------------

    /// <summary>"&amp;Save As…\tCtrl+Shift+S" → ("Save As…", "Ctrl+Shift+S"). "&amp;&amp;" is a literal ampersand.</summary>
    public static (string Title, string Shortcut) ParseWin32Text(string raw)
    {
        var shortcut = "";
        int tab = raw.IndexOf('\t');
        if (tab < 0) tab = raw.IndexOf('\b'); // right-aligned accelerator text
        if (tab >= 0) { shortcut = raw[(tab + 1)..].Trim(); raw = raw[..tab]; }
        var sb = new System.Text.StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '&')
            {
                if (i + 1 < raw.Length && raw[i + 1] == '&') { sb.Append('&'); i++; }
                continue;
            }
            sb.Append(raw[i]);
        }
        // "(&F)" mnemonics in CJK menus ("ファイル(F)") stay; a trailing "..." reads like the Mac's ellipsis.
        var title = sb.ToString().Trim();
        if (title.EndsWith("...", StringComparison.Ordinal)) title = title[..^3].TrimEnd() + "…";
        return (title, shortcut);
    }

    /// <summary>Every enabled leaf under the menu bar's menus, with its path (the Mac's walk: depth below 6, at most `limit`).</summary>
    public static List<MenuCommand> Flatten(IEnumerable<MenuNode> menuBar, bool viaAutomation = false, int limit = 1500)
    {
        var output = new List<MenuCommand>();
        void Walk(MenuNode node, List<string> path, int depth)
        {
            if (depth >= 6 || output.Count >= limit) return;
            foreach (var child in node.Children)
            {
                if (output.Count >= limit) return;
                if (child.IsSeparator) continue;
                if (child.Children.Count > 0)
                {
                    if (child.Enabled) Walk(child, new List<string>(path) { child.Title }, depth + 1);
                    continue;
                }
                if (!child.Enabled) continue;
                output.Add(new MenuCommand(child.Title, string.Join(Separator, path.Append(child.Title)), child.Shortcut, child.CommandId, viaAutomation));
            }
        }
        foreach (var menu in menuBar)
        {
            if (menu.IsSeparator || !menu.Enabled) continue;
            // A command right on the menu bar (no menu under it).
            if (menu.Children.Count == 0) { if (viaAutomation || menu.CommandId != 0) output.Add(new MenuCommand(menu.Title, menu.Title, menu.Shortcut, menu.CommandId, viaAutomation)); continue; }
            Walk(menu, new List<string> { menu.Title }, 0);
            if (output.Count >= limit) break;
        }
        return output;
    }

    /// <summary>Every word must be in the title or the path; title word starts rank first, then menu order (the Mac
    /// queries a core index; this list changes with each app, and core indexes can't be freed).</summary>
    public static List<MenuCommand> Search(IReadOnlyList<MenuCommand> list, string query)
    {
        var words = query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return list.ToList();
        int? Score(MenuCommand m)
        {
            var title = m.Title.ToLowerInvariant();
            var path = m.Path.ToLowerInvariant();
            int total = 0;
            foreach (var w in words)
            {
                int at = title.IndexOf(w, StringComparison.Ordinal);
                if (at == 0 || (at > 0 && !char.IsLetterOrDigit(title[at - 1]))) continue; // a word in the title starts with it
                if (at > 0) { total += 1; continue; }
                if (path.Contains(w, StringComparison.Ordinal)) { total += 2; continue; }
                return null;
            }
            return total;
        }
        return list.Select((m, i) => (m, i, score: Score(m))).Where(x => x.score != null)
            .OrderBy(x => x.score).ThenBy(x => x.i).Select(x => x.m).ToList();
    }

    /// <summary>Pinned paths first (in the menu's order), then the rest.</summary>
    public static List<MenuCommand> PinnedFirst(List<MenuCommand> list, ICollection<string> pins) =>
        pins.Count == 0 ? list : list.Where(m => pins.Contains(m.Path)).Concat(list.Where(m => !pins.Contains(m.Path))).ToList();

    // ---- The app behind a window ------------------------------------------------------------------

    /// <summary>The key for menuPins (the process name, "notepad"), the app's name and its exe. A Store app's frame
    /// (ApplicationFrameHost) is named after the app inside it.</summary>
    public static (string Key, string Name, string Exe) AppOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return ("", "the app", "");
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        var exe = Processes.ImagePath(pid) ?? "";
        if (Path.GetFileNameWithoutExtension(exe).Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            uint inner = 0;
            Win32.EnumChildWindows(hwnd, (child, _) =>
            {
                Win32.GetWindowThreadProcessId(child, out uint p);
                if (p == 0 || p == pid) return true;
                inner = p;
                return false;
            }, IntPtr.Zero);
            if (inner != 0 && Processes.ImagePath(inner) is { } app) exe = app;
        }
        string name;
        try { name = Processes.WindowAppName(hwnd) ?? Path.GetFileNameWithoutExtension(exe); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { name = Path.GetFileNameWithoutExtension(exe); }
        return (Path.GetFileNameWithoutExtension(exe), name.Length == 0 ? "the app" : name, exe);
    }

    // ---- Loading (background) -------------------------------------------------------------------------

    /// <summary>The window's menus, read on a background thread; null when it took longer than `timeoutMs` (the app
    /// isn't answering UI Automation). The classic menu bar first; UI Automation when there is none.</summary>
    public static async Task<MenuSet> Load(IntPtr hwnd, int timeoutMs = 4000)
    {
        var (key, name, exe) = AppOf(hwnd);
        var work = Task.Run(() =>
        {
            try
            {
                var classic = Flatten(ReadWin32(hwnd));
                if (classic.Count > 0) return (classic, (string?)null);
                var automated = Flatten(ReadAutomation(hwnd), viaAutomation: true);
                return (automated, automated.Count == 0 ? $"{name} has no menus to search" : null);
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or TimeoutException)
            {
                return (new List<MenuCommand>(), $"Couldn't read {name}'s menus ({e.Message})");
            }
        });
        var done = await Task.WhenAny(work, Task.Delay(timeoutMs)).ConfigureAwait(false);
        if (done != work) return new MenuSet(hwnd, name, key, exe, new(), $"{name} isn't answering");
        var (commands, problem) = await work.ConfigureAwait(false);
        return new MenuSet(hwnd, name, key, exe, commands, problem);
    }

    /// <summary>The classic menu bar as nodes. Read-only: GetMenuItemInfo never messages the app.</summary>
    public static List<MenuNode> ReadWin32(IntPtr hwnd)
    {
        var bar = DesktopNative.GetMenu(hwnd);
        return bar != IntPtr.Zero && DesktopNative.IsMenu(bar) ? ReadMenu(bar, 0) : new();
    }

    private static List<MenuNode> ReadMenu(IntPtr menu, int depth)
    {
        var output = new List<MenuNode>();
        int count = DesktopNative.GetMenuItemCount(menu);
        for (uint i = 0; i < count && i < 200; i++)
        {
            if (DesktopNative.ReadItem(menu, i) is not { } item) continue;
            if ((item.Type & DesktopNative.MFT_SEPARATOR) != 0 || item.Text.Length == 0) { output.Add(new MenuNode("", "", true, Array.Empty<MenuNode>())); continue; }
            var (title, shortcut) = ParseWin32Text(item.Text);
            bool enabled = (item.State & DesktopNative.MFS_DISABLED) == 0;
            var children = item.SubMenu != IntPtr.Zero && depth < 6 ? ReadMenu(item.SubMenu, depth + 1) : new List<MenuNode>();
            output.Add(new MenuNode(title, shortcut, enabled, children, item.Id));
        }
        return output;
    }

    // UI Automation: the window's own menu bar (not the system menu), each menu expanded in turn.
    private static readonly Condition MenuItemCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem);
    private static readonly Condition MenuCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Menu);

    /// <summary>The window's menu bar: breadth first, at most 8 levels and 600 elements deep, so a browser's or an
    /// editor's huge tree is never walked whole (a menu bar sits near the top of a window).</summary>
    internal static AutomationElement? MenuBar(IntPtr hwnd)
    {
        var walker = TreeWalker.ControlViewWalker;
        var level = new List<AutomationElement> { AutomationElement.FromHandle(hwnd) };
        // WPF's Menu control says it's a Menu, not a MenuBar: the first one in the window stands in when there's no MenuBar.
        AutomationElement? menu = null;
        int visited = 0;
        for (int depth = 0; depth < 8 && level.Count > 0; depth++)
        {
            var next = new List<AutomationElement>();
            foreach (var parent in level)
            {
                for (var child = walker.GetFirstChild(parent); child != null; child = walker.GetNextSibling(child))
                {
                    if (++visited > 600) return menu;
                    var info = child.Current;
                    if (info.ControlType == ControlType.MenuBar && info.AutomationId != "SystemMenuBar") return child;
                    if (info.ControlType == ControlType.Menu && menu == null && !IsPopupClass(info.ClassName)) menu = child;
                    next.Add(child);
                }
            }
            level = next;
        }
        return menu;
    }

    private static bool IsPopupClass(string? name) =>
        name != null && (name.Contains("Popup", StringComparison.OrdinalIgnoreCase) || name.Contains("Flyout", StringComparison.OrdinalIgnoreCase));

    /// <summary>The menus showing as popups right now: a classic popup menu or a XAML popup window of the process on the
    /// desktop, or (WinUI 3: Windows 11's Notepad) a "Pop-upHost" child of the app's own window with the menu inside.</summary>
    private static List<AutomationElement> PopupMenus(AutomationElement? window, int pid)
    {
        var output = new List<AutomationElement>();
        void From(AutomationElement parent, Condition condition)
        {
            foreach (AutomationElement e in parent.FindAll(TreeScope.Children, condition))
            {
                var info = e.Current;
                if (info.ControlType == ControlType.Menu) output.Add(e);
                else if (IsPopupClass(info.ClassName)) output.AddRange(e.FindAll(TreeScope.Descendants, MenuCondition).Cast<AutomationElement>());
            }
        }
        From(AutomationElement.RootElement, new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
        if (window != null) From(window, Condition.TrueCondition);
        return output;
    }

    private static List<MenuNode> ReadAutomation(IntPtr hwnd)
    {
        if (MenuBar(hwnd) is not { } bar) return new();
        var output = new List<MenuNode>();
        int pid = bar.Current.ProcessId;
        var window = AutomationElement.FromHandle(hwnd);
        foreach (AutomationElement top in bar.FindAll(TreeScope.Children, MenuItemCondition))
        {
            var info = top.Current;
            if (!info.IsEnabled || info.Name.Length == 0) continue;
            bool sub = top.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p) && p is ExpandCollapsePattern e && e.Current.ExpandCollapseState != ExpandCollapseState.LeafNode;
            var children = sub ? ReadSubmenu(top, pid, 0, window) : new List<MenuNode>();
            if (sub && children.Count == 0) continue; // a menu that couldn't be read: not a command
            output.Add(new MenuNode(info.Name, info.AcceleratorKey ?? "", true, children));
        }
        return output;
    }

    /// <summary>A menu item's submenu, opened for the time it takes to read it (and closed again).</summary>
    private static List<MenuNode> ReadSubmenu(AutomationElement item, int pid, int depth, AutomationElement? window)
    {
        if (depth > 2 || !item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p) || p is not ExpandCollapsePattern expand) return new();
        if (expand.Current.ExpandCollapseState == ExpandCollapseState.LeafNode) return new();
        bool opened = false;
        try
        {
            var known = PopupMenus(window, pid); // the menus this one sits in
            if (expand.Current.ExpandCollapseState != ExpandCollapseState.Expanded) { expand.Expand(); opened = true; }
            var items = OpenItems(item, pid, window, known);
            var output = new List<MenuNode>();
            foreach (var child in items)
            {
                var c = child.Current;
                if (c.Name.Length == 0) { output.Add(new MenuNode("", "", true, Array.Empty<MenuNode>())); continue; }
                bool sub = child.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var cp) && cp is ExpandCollapsePattern ce
                           && ce.Current.ExpandCollapseState != ExpandCollapseState.LeafNode;
                var children = sub ? ReadSubmenu(child, pid, depth + 1, window) : new List<MenuNode>();
                // A submenu that couldn't be read is left out rather than offered as a command that does nothing.
                if (sub && children.Count == 0) continue;
                output.Add(new MenuNode(c.Name, c.AcceleratorKey ?? "", c.IsEnabled, children));
            }
            return output;
        }
        finally
        {
            if (opened)
            {
                try { expand.Collapse(); } catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException) { }
            }
        }
    }

    /// <summary>The items of a menu that was just opened: under the item itself (WPF), or in a popup menu that wasn't
    /// showing before (`known`): classic popups, XAML flyouts, WinUI 3's popup hosts. Waits up to half a second for them.</summary>
    private static List<AutomationElement> OpenItems(AutomationElement item, int pid, AutomationElement? window, List<AutomationElement> known)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            var inside = item.FindAll(TreeScope.Descendants, MenuItemCondition).Cast<AutomationElement>().ToList();
            if (inside.Count > 0) return DirectItems(item, inside);
            foreach (var popup in PopupMenus(window, pid))
            {
                if (known.Any(k => Automation.Compare(k, popup))) continue;
                var items = popup.FindAll(TreeScope.Children, MenuItemCondition).Cast<AutomationElement>().ToList();
                if (items.Count > 0) return items;
            }
            Thread.Sleep(50);
        }
        return new();
    }

    /// <summary>Only the items whose nearest menu-item ancestor is `item` (not those of nested submenus).</summary>
    private static List<AutomationElement> DirectItems(AutomationElement item, List<AutomationElement> all)
    {
        var walker = TreeWalker.ControlViewWalker;
        return all.Where(e =>
        {
            var parent = walker.GetParent(e);
            while (parent != null && !Automation.Compare(parent, item))
            {
                if (parent.Current.ControlType == ControlType.MenuItem) return false;
                parent = walker.GetParent(parent);
            }
            return parent != null;
        }).ToList();
    }

    // ---- Running a command (after the palette is gone) ------------------------------------------------

    /// <summary>Runs the command in `window`: WM_COMMAND for a classic menu; for UI Automation the path is opened menu by
    /// menu and the item invoked. Returns a problem to show, or null. Call off the UI thread.</summary>
    public static string? Run(IntPtr window, MenuCommand command)
    {
        if (!Win32.IsWindow(window)) return "That window is gone";
        if (!command.ViaAutomation)
        {
            return Win32.PostMessage(window, (uint)Win32.WM_COMMAND, (IntPtr)(command.CommandId & 0xFFFF), IntPtr.Zero) ? null : "The app refused it (run as administrator?)";
        }
        try
        {
            if (MenuBar(window) is not { } bar) return "Its menu bar is gone";
            int pid = bar.Current.ProcessId;
            var root = AutomationElement.FromHandle(window);
            var names = command.Path.Split(Separator);
            var level = bar.FindAll(TreeScope.Children, MenuItemCondition).Cast<AutomationElement>().ToList();
            for (int i = 0; i < names.Length; i++)
            {
                var element = level.FirstOrDefault(e => e.Current.Name == names[i]);
                if (element == null) return $"“{names[i]}” isn't in the menu right now";
                if (i == names.Length - 1)
                {
                    if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var inv) && inv is InvokePattern invoke) { invoke.Invoke(); return null; }
                    if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var tog) && tog is TogglePattern toggle) { toggle.Toggle(); return null; }
                    return "That item can't be run from outside the app";
                }
                if (!element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var exp) || exp is not ExpandCollapsePattern expand) return $"“{names[i]}” doesn't open";
                var known = PopupMenus(root, pid);
                expand.Expand();
                level = OpenItems(element, pid, root, known);
            }
            return null;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return "Couldn't run that menu item: " + e.Message;
        }
    }
}
