// Settings cards for the desktop features (PARITY items 16-20), built in code so SettingsWindow.xaml stays as it was:
// Palette → "CPU and memory on running apps" (appStats, the Mac's General toggle); Window Management → Menus (Search
// Menu Items, pinned menu items per app) and Displays (Change Display Resolution, presets); General → Screenshots.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? appStatsBox;
    private ComboBox? zoomBox;
    private StackPanel? menuPinList, presetList;
    private SettingsCard? menuPinsCard, presetsCard;

    /// <summary>Once, from the constructor (after Load and Wire).</summary>
    private void BuildDesktopCards()
    {
        var s = Settings.Data;

        // Palette: CPU and memory pills, before "Advanced".
        appStatsBox = new CheckBox { IsChecked = s.AppStats };
        appStatsBox.SetResourceReference(StyleProperty, "ToggleSwitch");
        appStatsBox.Click += (_, _) => Change(d => d.AppStats = appStatsBox.IsChecked == true);
        InsertBefore(PagePalette, "Advanced",
            Header("Running apps"),
            new SettingsCard
            {
                Header = "CPU and memory on running apps", Icon = "", Keywords = "cpu memory ram usage stats pills running process task manager",
                Description = "Pills on app rows and in Running Applications, as in Task Manager (CPU of one core, private memory). Measured only while the palette is open.",
                Content = appStatsBox,
            });

        // Window Management: menus and displays.
        menuPinList = new StackPanel();
        menuPinsCard = new SettingsCard
        {
            Header = "Pinned menu items", Icon = "", Keywords = "menu pin pinned app commands",
            Description = "Ctrl+Shift+P in Search Menu Items pins one: it comes first there, and on the empty search while that app is in front.",
            Body = menuPinList,
        };
        presetList = new StackPanel();
        presetsCard = new SettingsCard
        {
            Header = "Display presets", Icon = "", Keywords = "display resolution preset monitor screen",
            Description = "Ctrl+S in Change Display Resolution saves every monitor's resolution under a name; ↵ on it sets them all again.",
            Body = presetList,
        };
        PageWindows.Children.Add(Header("Menus"));
        PageWindows.Children.Add(new SettingsCard
        {
            Header = "Search Menu Items", Icon = "", Keywords = "menu bar items commands m search app",
            Description = "Type m and a space over any app: every command in its menu bar, with its shortcut. ↵ runs it. Classic menus are read without opening them; apps that draw their own menus (UI Automation) open each menu for a moment while it's read.",
        });
        PageWindows.Children.Add(menuPinsCard);
        PageWindows.Children.Add(Header("Displays"));
        PageWindows.Children.Add(new SettingsCard
        {
            Header = "Change Display Resolution", Icon = "", Keywords = "display resolution monitor screen refresh rate hz",
            Description = "Every resolution of each monitor, at its highest refresh rate; the current one is marked. A change asks to keep it and goes back after 15 seconds otherwise.",
        });
        PageWindows.Children.Add(presetsCard);

        // Window Management → Displays: zoom the screen with a modifier and the wheel (Native/ScreenZoom.cs).
        zoomBox = new ComboBox { Width = 190 };
        FillZoomChoices(s.ScreenZoom);
        zoomBox.SelectionChanged += (_, _) =>
        {
            if (zoomBox.SelectedItem is ComboBoxItem { Tag: string tag } && tag != ZoomSetting(Settings.Data.ScreenZoom)) Change(d => d.ScreenZoom = tag);
        };
        PageWindows.Children.Add(new SettingsCard
        {
            Header = "Zoom the screen", Icon = "", Keywords = "zoom magnify magnifier enlarge scroll wheel mouse alt screen accessibility",
            Description = "Hold the keys and turn the mouse wheel to zoom the whole screen in and out around the pointer, in any app. Uses a low-level mouse hook (only the wheel, while the keys are held), so it's off unless you pick one.",
            Content = zoomBox,
        });

        // General: screenshots.
        var open = new Button { Content = "Open folder", MinWidth = 110 };
        open.Click += (_, _) => OpenFolder(Screenshots.Folder);
        PageGeneral.Children.Add(Header("Screenshots"));
        PageGeneral.Children.Add(new SettingsCard
        {
            Header = "Search Screenshots", Icon = "", Keywords = "screenshot ocr text search pictures folder snip",
            Description = $"Searches {FileSearch.Tilde(Screenshots.Folder)} by name, date and the text in each picture. The text is read on this PC and kept in memory only, never written to disk.",
            Content = open,
        });

        RefreshDesktopLists();
        Settings.Changed += OnSettingsChangedDesktop;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedDesktop;
    }

    private void OnSettingsChangedDesktop(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(() =>
    {
        if (appStatsBox != null && appStatsBox.IsChecked != next.AppStats) appStatsBox.IsChecked = next.AppStats;
        if (zoomBox?.SelectedItem is ComboBoxItem { Tag: string tag } && tag != ZoomSetting(next.ScreenZoom)) FillZoomChoices(next.ScreenZoom);
        RefreshDesktopLists();
    });

    /// <summary>A windowsScreenZoom value in its plain form ("Ctrl+Alt" → "ctrl+alt"); "" for off or nonsense.</summary>
    private static string ZoomSetting(string value) => Native.ZoomMath.Setting(Native.ZoomMath.Modifiers(value));

    /// <summary>Off and the three usual modifiers, plus the file's own when it's another one ("ctrl+shift"); selects `value`.</summary>
    private void FillZoomChoices(string value)
    {
        if (zoomBox == null) return;
        var current = ZoomSetting(value);
        var choices = new List<string> { "", "alt", "ctrl+alt", "win" };
        if (!choices.Contains(current)) choices.Add(current);
        zoomBox.Items.Clear();
        foreach (var choice in choices)
        {
            zoomBox.Items.Add(new ComboBoxItem { Content = choice.Length == 0 ? "Off" : Native.ZoomMath.Label(Native.ZoomMath.Modifiers(choice)) + " + scroll", Tag = choice });
        }
        Pick(zoomBox, current);
    }

    /// <summary>Pinned menu items (per app, the Mac's bundle-id keys left out) and display presets, each with a remove button.</summary>
    private void RefreshDesktopLists()
    {
        if (menuPinList == null || presetList == null || menuPinsCard == null || presetsCard == null) return;
        var s = Settings.Data;
        menuPinList.Children.Clear();
        foreach (var (app, paths) in s.MenuPins.Where(p => !p.Key.Contains('.')).OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            foreach (var path in paths)
            {
                string key = app, pin = path;
                menuPinList.Children.Add(ListRow(pin, app, () => Change(d =>
                {
                    if (!d.MenuPins.TryGetValue(key, out var list)) return;
                    list.Remove(pin);
                    if (list.Count == 0) d.MenuPins.Remove(key);
                })));
            }
        }
        menuPinsCard.Visibility = menuPinList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        presetList.Children.Clear();
        foreach (var (name, preset) in s.DisplayPresets.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            string n = name;
            presetList.Children.Add(ListRow(n, string.Join(", ", preset.Values.Select(m => m.Label + (m.Frequency > 1 ? $" @ {m.Frequency} Hz" : ""))), () => Change(d => d.DisplayPresets.Remove(n))));
        }
        if (presetList.Children.Count == 0)
        {
            var none = new TextBlock { Text = "No presets yet." };
            none.SetResourceReference(StyleProperty, "Caption");
            presetList.Children.Add(none);
        }
    }

    private Border ListRow(string title, string detail, Action remove)
    {
        var button = new Button { Content = "", ToolTip = "Remove" };
        button.SetResourceReference(StyleProperty, "IconButton");
        button.Click += (_, _) => remove();
        DockPanel.SetDock(button, Dock.Right);
        var name = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        name.SetResourceReference(StyleProperty, "Body");
        var caption = new TextBlock { Text = detail, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        caption.SetResourceReference(StyleProperty, "Caption");
        var row = new Border { Child = new DockPanel { Children = { button, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, caption } } } } };
        row.SetResourceReference(StyleProperty, "ListRow");
        return row;
    }

    private TextBlock Header(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(StyleProperty, "GroupHeader");
        return t;
    }

    /// <summary>Puts `elements` before the group header titled `header` (at the end when there's none).</summary>
    private static void InsertBefore(StackPanel page, string header, params UIElement[] elements)
    {
        int at = page.Children.OfType<UIElement>().ToList().FindIndex(e => e is TextBlock { Text: var t } && t == header);
        if (at < 0) at = page.Children.Count;
        foreach (var e in elements) page.Children.Insert(at++, e);
    }

    /// <summary>For the self-test: the pinned menu items and presets as listed.</summary>
    internal (int Pins, int Presets) DesktopListCounts() =>
        (menuPinList?.Children.Count ?? 0, presetList?.Children.OfType<Border>().Count() ?? 0);

    /// <summary>For the self-test: the "Zoom the screen" box.</summary>
    internal ComboBox? ZoomBox => zoomBox;
}
