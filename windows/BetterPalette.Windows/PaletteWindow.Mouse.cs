// The palette with the mouse (ROADMAP 6.33): what you'd point at answers the pointer, and a click does what the keys do.
//
// - Rows and tiles (ResultsList, custom-drawn): lit under the pointer (ResultsList.Hover.cs, one rectangle redrawn per
//   move, never a refresh). A click selects, a double-click runs ↵, a right-click opens Ctrl+K: the Mac's model
//   (macos/Sources/Views.swift ResultsView.mouseDown, TileGrid.swift). The cursor stays an arrow there, as in a list.
// - Ctrl+K: hovering selects, as in a menu; a click runs on release, on the action it ends on (press, drag, release);
//   after a right-click opened it, releasing the button on an action runs it like a context menu, but only once the
//   pointer moved onto another action or the button was held 0.4 s (the Mac's ActionPanelView, commit f28624c); the
//   wheel scrolls its list; a click anywhere else closes it and does nothing else.
// - Buttons, with a hand cursor and a lit background: the footer's hints press their keys (↵, Ctrl+K: the Mac's
//   FooterView.onClick → press), the left pill presses Tab where Tab cycles a filter, Ask AI Tab presses Tab, the
//   clipboard filter's segments and its Tab cap, the mode's chip goes back where Esc would. AI context chips have a ×.
//   The Information values copy themselves (or open, for a link). Code blocks in answers have a Copy link.
//
// Hooks elsewhere, one line each: the constructor (WireMouse), HandleKey (Results.ClearHover), OpenActions
// (ActionsOpened), UpdateFooter (UpdateFooterPillClick), Refresh (refreshes), OnDragDown (pressClosedActions).

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private int refreshes;               // tests: how many times the rows were rebuilt
    private bool pressClosedActions;     // this press only closed Ctrl+K (no drag, no row)
    private bool panelPressed, panelRightMoved;
    private long panelOpenedAt;
    private Win32.POINT panelPointer;    // where the pointer was (screen): a move to the same spot isn't the user's
    /// <summary>What a click on an Information value does with it (tests swap it for a recorder).</summary>
    internal Action<string> CopyValue = ClipboardHistory.CopyText;

    /// <summary>Once, from the constructor.</summary>
    private void WireMouse()
    {
        PreviewMouseDown += OnPalettePreviewMouseDown;
        Results.PreviewMouseLeftButtonDown += OnResultsMouseDown;
        Results.PreviewMouseRightButtonDown += OnResultsRightMouseDown;

        ActionList.PreviewMouseMove += OnActionsMouseMove;
        // Handled, all of them: the ListBox never captures the mouse or takes the focus from the search field.
        ActionList.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; PanelPress(ActionIndexAt(e.OriginalSource)); };
        ActionList.PreviewMouseLeftButtonUp += (_, e) => { e.Handled = true; PanelRelease(ActionIndexAt(e.OriginalSource)); };
        ActionList.PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; PanelHover(ActionIndexAt(e.OriginalSource)); };
        ActionList.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; PanelRightRelease(ActionIndexAt(e.OriginalSource)); };

        KeysButton(FooterPrimaryButton, Key.Enter, ModifierKeys.None);
        KeysButton(FooterActionsButton, Key.K, ModifierKeys.Control);
        KeysButton(AskHint, Key.Tab, ModifierKeys.None);
        KeysButton(ClipFilterTab, Key.Tab, ModifierKeys.None);
        FooterLeftPill.MouseLeftButtonDown += (_, e) =>
        {
            if (!FooterPillCycles()) return; // a plain label there: the press drags the palette as before
            e.Handled = true;
            Press(Key.Tab, ModifierKeys.None);
        };
        ModeChip.MouseLeftButtonDown += (_, e) => { e.Handled = true; GoBack(); };
        InfoRows.MouseLeftButtonDown += OnInfoValueClick;
    }

    /// <summary>What a key press does, from a click: HandleKey itself, so a button can never drift from its keys.</summary>
    private void Press(Key key, ModifierKeys mods) => HandleKey(key, mods, false);

    private void KeysButton(UIElement button, Key key, ModifierKeys mods) =>
        button.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // the field keeps the keys, and the press doesn't drag the palette
            Press(key, mods);
        };

    /// <summary>The mode's chip: back where Esc goes (out of an extension's pushed view, an Ask AI list, a mode), but
    /// never closing the palette: with "Esc closes it at once" on, back to root search (Shift+Esc).</summary>
    private void GoBack() => Press(Key.Escape, Settings.Data.EscapeCloses ? ModifierKeys.Shift : ModifierKeys.None);

    // ---- Rows ------------------------------------------------------------------------------------------------------

    private int RowIndexAt(MouseButtonEventArgs e) => Results.IndexAt(e.GetPosition(Results));

    private void OnResultsMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ClickRow(RowIndexAt(e), e.ClickCount)) e.Handled = true; // keep keyboard focus in the search field
    }

    private void OnResultsRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (RightClickRow(RowIndexAt(e))) e.Handled = true;
    }

    /// <summary>A click selects the row; a double-click runs its main action (↵), as on the Mac.</summary>
    internal bool ClickRow(int index, int clicks)
    {
        if (index < 0) return false;
        CloseActions();
        Results.SelectedIndex = index;
        SelectionChanged();
        if (clicks >= 2) RunAction(0);
        return true;
    }

    /// <summary>Right-click a row: select it and open its actions (Ctrl+K), as in Raycast and Wox.</summary>
    internal bool RightClickRow(int index)
    {
        if (index < 0) return false;
        CloseActions();
        Results.SelectedIndex = index;
        SelectionChanged();
        OpenActions();
        return true;
    }

    // ---- Ctrl+K ----------------------------------------------------------------------------------------------------

    /// <summary>With Ctrl+K open, a press anywhere outside it closes it and does nothing else (Raycast; the Mac's
    /// LauncherPanel.mouseDownHandler). Tunnelling, so it runs before the rows, the footer or the field see the press.</summary>
    private void OnPalettePreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        pressClosedActions = false;
        if (!ActionsOpen || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        if (e.OriginalSource is DependencyObject d && IsInside(d, ActionPanel)) return;
        pressClosedActions = true;
        CloseActions();
        e.Handled = true;
    }

    /// <summary>OpenActions' hook: a fresh panel, the pointer where it is now.</summary>
    private void ActionsOpened()
    {
        panelOpenedAt = Stopwatch.GetTimestamp();
        panelPressed = false;
        panelRightMoved = false;
        Win32.GetCursorPos(out panelPointer); // the panel appearing under a still pointer doesn't take the selection
    }

    private int ActionIndexAt(object? source)
    {
        var d = source as DependencyObject;
        while (d is not null and not Visual) d = LogicalTreeHelper.GetParent(d);
        return d != null && ItemsControl.ContainerFromElement(ActionList, d) is ListBoxItem item ? ActionList.ItemContainerGenerator.IndexFromContainer(item) : -1;
    }

    private void OnActionsMouseMove(object sender, MouseEventArgs e)
    {
        Win32.GetCursorPos(out var p);
        if (p.X == panelPointer.X && p.Y == panelPointer.Y) return; // WPF's move after a layout pass: the keys keep it
        panelPointer = p;
        PanelHover(ActionIndexAt(e.OriginalSource), e.RightButton == MouseButtonState.Pressed);
    }

    /// <summary>The pointer on action `i`: it's selected, as in a menu. `rightHeld`: still holding the right-click
    /// that opened the panel, now on another action, so releasing it there runs it.</summary>
    internal void PanelHover(int i, bool rightHeld = false)
    {
        if (i < 0 || i >= ActionList.Items.Count || i == ActionList.SelectedIndex) return;
        if (rightHeld) panelRightMoved = true;
        ActionList.SelectedIndex = i;
    }

    internal void PanelPress(int i)
    {
        panelPressed = true;
        if (i >= 0 && i < ActionList.Items.Count) ActionList.SelectedIndex = i;
    }

    /// <summary>A click, or press, move and release: runs the action it ends on (only for a press that began here).</summary>
    internal void PanelRelease(int i)
    {
        bool pressed = panelPressed;
        panelPressed = false;
        if (pressed && i >= 0 && i < ActionList.Items.Count) RunActionFromPanel(i);
    }

    /// <summary>The right button let go on an action: runs it once the pointer moved onto it or the button was held
    /// 0.4 s, never the release of the very click that opened the panel under the pointer.</summary>
    internal void PanelRightRelease(int i)
    {
        bool moved = panelRightMoved;
        panelRightMoved = false;
        if (i < 0 || i >= ActionList.Items.Count) return;
        if (!moved && Stopwatch.GetElapsedTime(panelOpenedAt).TotalSeconds <= 0.4) return;
        RunActionFromPanel(i);
    }

    // ---- Footer, chips, details ------------------------------------------------------------------------------------

    /// <summary>The modes whose Tab cycles a filter the left pill names ("Snippets · All (Tab to filter)").</summary>
    private bool FooterPillCycles() => Mode switch
    {
        Mode.Clipboard => true,
        Mode.Snippets => Store.All.Any(s => s.Tags.Count > 0),
        Mode.Ai => aiView is AiView.History or AiView.Translate,
        Mode.Stocks => Settings.Data.StockQuotes, // the range (PaletteWindow.Stocks.cs)
        Mode.Extension => extension?.DropdownLabel != null,
        _ => false,
    };

    /// <summary>UpdateFooter's hook: the left pill is a button (hand, lit: the LeftPill style's Tag="tab") only there.</summary>
    private void UpdateFooterPillClick()
    {
        bool on = FooterPillCycles();
        FooterLeftPill.Tag = on ? "tab" : null;
        FooterLeftPill.Cursor = on ? Cursors.Hand : null;
    }

    private void OnInfoValueClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not TextBlock { Tag: "value", DataContext: InfoRow row } value) return;
        e.Handled = true;
        ClickInfoValue(row, value);
    }

    /// <summary>An Information value clicked: a link opens; anything else is copied, the palette stays, and the value
    /// reads "Copied" for a moment.</summary>
    internal void ClickInfoValue(InfoRow row, TextBlock? shown)
    {
        if (row.Link is { } link) { OpenFromExtension(link); return; }
        CopyValue(row.Value);
        if (shown == null) return;
        shown.Text = "Copied";
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1.2) };
        timer.Tick += (_, _) => { timer.Stop(); shown.Text = row.Value; };
        timer.Start();
    }

    /// <summary>"Copy" after a code block's label in an answer (here and in the AI Chat window): underlined under the
    /// pointer, a click copies the block (as Ctrl+Shift+C does for the last answer's).</summary>
    internal static Run CopyLink(string text, Brush brush)
    {
        var link = new Run("Copy") { FontSize = 11, Foreground = brush, Cursor = Cursors.Hand };
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            ClipboardHistory.CopyText(text);
            link.Text = "Copied";
        };
        return link;
    }

    // ---- Selftest --------------------------------------------------------------------------------------------------

    internal ResultsList TestResults => Results;
    internal Border TestFooterActionsButton => FooterActionsButton;
    internal int TestRefreshes => refreshes;
    internal int TestPanelSelected => ActionList.SelectedIndex;

    /// <summary>The list laid out at this size when the palette hasn't been shown (--selftest).</summary>
    internal void TestLayoutList(double width, double height)
    {
        if (Results.ActualHeight > 0 && Results.ActualWidth > 0) return;
        Results.Measure(new Size(width, height));
        Results.Arrange(new Rect(0, 0, width, height));
    }

    /// <summary>Ctrl+K open on these actions; `age` seconds old (the right-click release rule).</summary>
    internal void TestOpenActions(List<PaletteAction> actions, double age = 0)
    {
        panelAll = actions;
        actionFilter = "";
        ApplyActionFilter();
        ActionPanel.Visibility = Visibility.Visible;
        ActionsOpened();
        panelOpenedAt -= (long)(age * Stopwatch.Frequency);
    }

    /// <summary>A left press through the window's own route, on one of: "results", "panel", "primary", "actions",
    /// "ask", "chip", "pill", "tab".</summary>
    internal bool TestPress(string target)
    {
        UIElement element = target switch
        {
            "results" => Results, "panel" => ActionList, "primary" => FooterPrimaryButton, "actions" => FooterActionsButton,
            "ask" => AskHint, "chip" => ModeChip, "pill" => FooterLeftPill, "tab" => ClipFilterTab,
            _ => throw new ArgumentException(target),
        };
        // The tunnel first (the outside-click rule), then the element's own press, as WPF raises them.
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = PreviewMouseDownEvent };
        element.RaiseEvent(down);
        if (down.Handled) return true;
        var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = MouseLeftButtonDownEvent };
        element.RaiseEvent(press);
        return press.Handled;
    }

    /// <summary>The AI context chips' × buttons, in order, as drawn under the conversation.</summary>
    internal List<Border> TestChipCloses() =>
        ChatText.Inlines.OfType<InlineUIContainer>().Select(c => c.Child).OfType<Border>()
            .Select(b => (b.Child as StackPanel)?.Children.OfType<Border>().LastOrDefault()).OfType<Border>().ToList();

    internal List<InfoRow> TestInfoRows => InfoRows.ItemsSource as List<InfoRow> ?? new();
}
