// Checks for the palette with the mouse (ROADMAP 6.33, PaletteWindow.Mouse.cs, ResultsList.Hover.cs), through the same
// handlers the pointer reaches: the hover index on rows, grid and tiles (and what clears it), its cost (200 moves, no
// refresh, the rows never redrawn), click / double-click / right-click on rows, Ctrl+K as a menu (hover, click, press
// and release, the right-click release rule, a click outside), the footer's hints pressing their keys, the mode chip,
// the clipboard filter's Tab, the AI context chips' ×, Information values and the code blocks' Copy. Nothing is
// launched: double-clicks and ↵ land on mode commands, Ctrl+K runs recorded test actions.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void MouseChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        // A root search whose rows include a mode command (Clipboard History…), and that row's index.
        static int ModeRow(PaletteWindow palette, out Mode target)
        {
            target = Mode.Root;
            foreach (var q in new[] { "clipboard history", "search emoji", "search snippets", "search fonts" })
            {
                palette.TestEnter(Mode.Root, q);
                var hits = palette.TestHits;
                for (int i = 0; i < hits.Count && i < 8; i++)
                {
                    if (ModeInfo.ForCommand(hits[i].Action) is { } m) { target = m; return i; }
                }
            }
            return -1;
        }

        static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

        Check("mouse: rows light under the pointer, one index, cleared by keys, leaving and scrolling; 200 moves < 1 ms each, no refresh, rows never redrawn", () =>
        {
            try
            {
                palette.TestEnter(Mode.Root, "a");
                palette.TestLayoutList(700, 420);
                var list = palette.TestResults;
                int visible = 0;
                while (visible < palette.TestRows.Count && list.RowBounds(visible) is { } b && b.Bottom <= list.ActualHeight) visible++;
                if (visible < 3) return $"only {visible} rows on screen ({palette.TestRows.Count} rows, {list.ActualHeight:0} high)";
                for (int i = 0; i < visible; i++)
                {
                    list.HoverAt(Middle(list.RowBounds(i)!.Value));
                    if (list.HoveredIndex != i) return $"row {i}: hovered {list.HoveredIndex}";
                }
                // The cost: 200 moves over the rows (a new point each time, the index changing every few), timed one by one.
                int refreshes = palette.TestRefreshes, invalidations = list.Invalidations, draws = list.HoverDraws;
                var times = new List<double>(200);
                int changes = 0, last = list.HoveredIndex;
                for (int n = 0; n < 200; n++)
                {
                    var r = list.RowBounds(n / 3 % visible)!.Value;
                    var p = new Point(r.X + 10 + n % 3 * 7, r.Y + r.Height / 2);
                    long t0 = Stopwatch.GetTimestamp();
                    list.HoverAt(p);
                    times.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                    if (list.HoveredIndex != last) { changes++; last = list.HoveredIndex; }
                }
                times.Sort();
                double p50 = times[100], p95 = times[189], worst = times[^1];
                Notes["mouseHover"] = $"200 moves over {visible} rows: p50 {p50:0.000} ms, p95 {p95:0.000} ms, worst {worst:0.000} ms; {changes} highlight changes, {list.HoverDraws - draws} hover draws, {list.Invalidations - invalidations} row redraws, {palette.TestRefreshes - refreshes} refreshes";
                if (palette.TestRefreshes != refreshes) return $"{palette.TestRefreshes - refreshes} refreshes";
                if (list.Invalidations != invalidations) return $"the rows were redrawn {list.Invalidations - invalidations} times";
                if (list.HoverDraws - draws != changes) return $"{list.HoverDraws - draws} hover draws for {changes} changes";
                if (p95 >= 1) return $"a move costs {p95:0.00} ms (p95)";

                // A key clears it; the pointer standing still (WPF's move after a layout) doesn't bring it back; a real move does.
                var two = Middle(list.RowBounds(2)!.Value);
                list.HoverAt(two);
                palette.TestKey(Key.Down);
                if (list.HoveredIndex != -1) return "a key left the highlight";
                list.HoverAt(two);
                if (list.HoveredIndex != -1) return "a still pointer took the highlight back";
                list.HoverAt(new Point(two.X + 1, two.Y));
                if (list.HoveredIndex != 2) return "a real move didn't light the row";
                // Leaving the list clears it; typing (new rows) clears it.
                list.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
                if (list.HoveredIndex != -1) return "leaving left the highlight";
                list.HoverAt(two);
                palette.TestType("ab");
                return list.HoveredIndex == -1 ? null : "typing left the highlight";
            }
            finally { palette.TestEnter(Mode.Root, ""); }
        });

        Check("mouse: grid and tiles light under the pointer; the wheel clears it", () =>
        {
            // The emoji grid's layout (8 a line) and an extension Grid's tiles, on lists of their own.
            var rows = Enumerable.Range(0, 400).Select(i => new Row { Title = "t" + i, Section = i == 0 ? "One" : i == 50 ? "Two" : null }).ToList();
            var grid = new ResultsList { Columns = 8, ItemsSource = rows };
            grid.Measure(new Size(640, 360));
            grid.Arrange(new Rect(0, 0, 640, 360));
            int found = -1; // tile 9 (the second line's second), found as the pointer would: IndexAt
            for (double y = 0; y < 360 && found < 0; y += 4)
                for (double x = 0; x < 640 && found < 0; x += 4)
                    if (grid.IndexAt(new Point(x, y)) == 9) { found = 9; grid.HoverAt(new Point(x + 6, y + 6)); }
            if (found < 0 || grid.HoveredIndex != 9) return $"grid: hovered {grid.HoveredIndex}";
            grid.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.MouseWheelEvent });
            if (grid.HoveredIndex != -1) return "the wheel left the highlight";

            var tiles = new ResultsList { Tiles = new[] { new ResultsList.Tile(4, 16 / 10.0) } };
            tiles.ItemsSource = rows.Take(20).Select(r => new Row { Title = r.Title }).ToList();
            tiles.Measure(new Size(640, 360));
            tiles.Arrange(new Rect(0, 0, 640, 360));
            for (int i = 0; i < 8; i++)
            {
                Point? at = null;
                for (double y = 0; y < 360 && at == null; y += 5)
                    for (double x = 0; x < 640 && at == null; x += 5)
                        if (tiles.IndexAt(new Point(x, y)) == i) at = new Point(x + 3, y + 3);
                if (at == null) return $"tile {i} not on screen";
                tiles.HoverAt(at.Value);
                if (tiles.HoveredIndex != i) return $"tile {i}: hovered {tiles.HoveredIndex}";
            }
            // The selected tile has no hover highlight on top of its own; the index is still known.
            tiles.SelectedIndex = tiles.HoveredIndex;
            return tiles.HoveredIndex == 7 ? null : "selecting dropped the hover index";
        });

        Check("mouse: a click selects, a double-click runs ↵, a right-click opens Ctrl+K (rows)", () =>
        {
            try
            {
                int row = ModeRow(palette, out var target);
                if (row < 0) return "no mode command in root search";
                int other = row == 0 ? 1 : 0;
                if (!palette.ClickRow(other, 1) || palette.TestSelectedIndex != other) return "click didn't select";
                if (!palette.ClickRow(row, 1) || palette.TestSelectedIndex != row || palette.TestMode != "root") return $"click on {row}: {palette.TestSelectedIndex} {palette.TestMode}";
                if (palette.ClickRow(-1, 1)) return "a click on no row did something";
                if (!palette.RightClickRow(other) || !palette.TestActionsOpen || palette.TestSelectedIndex != other) return "right-click: no Ctrl+K";
                palette.TestKey(Key.Escape);
                palette.ClickRow(row, 2);
                return palette.TestMode == target.Id() ? null : $"double-click: {palette.TestMode}, wanted {target.Id()}";
            }
            finally { palette.TestEnter(Mode.Root, ""); }
        });

        Check("mouse: Ctrl+K is a menu (hover selects, click and drag-release run, right-click release, a click outside closes)", () =>
        {
            try
            {
                palette.TestEnter(Mode.Root, "a");
                var ran = new List<int>();
                List<PaletteAction> Actions() => Enumerable.Range(0, 6).Select(i => new PaletteAction("Test Action " + i, "", () => ran.Add(i))).ToList();
                palette.TestOpenActions(Actions());
                palette.PanelHover(3);
                if (palette.TestPanelSelected != 3) return "hover didn't select";
                palette.PanelHover(-1);
                if (palette.TestPanelSelected != 3) return "off the rows changed it";
                // Click: press and release on the same action.
                palette.PanelPress(1);
                palette.PanelRelease(1);
                if (ran.Count != 1 || ran[0] != 1 || palette.TestActionsOpen) return "click: ran " + string.Join(",", ran);
                // Press on one, drag onto another, release there.
                palette.TestOpenActions(Actions());
                palette.PanelPress(1);
                palette.PanelHover(4);
                palette.PanelRelease(4);
                if (ran.Count != 2 || ran[1] != 4) return "drag-release: ran " + string.Join(",", ran);
                // A release with no press here (it began elsewhere) runs nothing.
                palette.TestOpenActions(Actions());
                palette.PanelRelease(2);
                if (ran.Count != 2 || !palette.TestActionsOpen) return "a stray release ran something";
                // Right-click release: not the click that opened it; yes once moved onto another action, or held 0.4 s.
                palette.TestOpenActions(Actions());
                palette.PanelRightRelease(0);
                if (ran.Count != 2 || !palette.TestActionsOpen) return "the opening right-click's release ran an action";
                palette.PanelHover(2, rightHeld: true);
                palette.PanelRightRelease(2);
                if (ran.Count != 3 || ran[2] != 2) return "right-drag release: ran " + string.Join(",", ran);
                palette.TestOpenActions(Actions(), age: 1);
                palette.PanelRightRelease(5);
                if (ran.Count != 4 || ran[3] != 5) return "held right-click release: ran " + string.Join(",", ran);
                // A click inside keeps it; a click outside (the list, the footer) closes it and does nothing else.
                palette.TestOpenActions(Actions());
                int selected = palette.TestSelectedIndex;
                palette.TestPress("panel");
                if (!palette.TestActionsOpen) return "a click inside closed it";
                palette.TestPress("results");
                if (palette.TestActionsOpen || palette.TestSelectedIndex != selected || ran.Count != 4) return "a click on the list: open " + palette.TestActionsOpen;
                palette.TestOpenActions(Actions());
                palette.TestPress("primary");
                return !palette.TestActionsOpen && ran.Count == 4 ? null : "a click on the footer ran it or left the panel";
            }
            finally { palette.TestKey(Key.Escape); palette.TestEnter(Mode.Root, ""); }
        });

        Check("mouse: footer hints press their keys (↵, Ctrl+K), Ask AI presses Tab, the chip goes back, the filter's Tab and pill cycle", () =>
        {
            try
            {
                int row = ModeRow(palette, out var target);
                if (row < 0) return "no mode command in root search";
                palette.TestSelect(row);
                if (!palette.TestPress("actions") || !palette.TestActionsOpen) return "Actions didn't open Ctrl+K";
                palette.TestPress("actions");
                if (palette.TestActionsOpen) return "Actions again didn't close it";
                if (!palette.TestPress("primary") || palette.TestMode != target.Id()) return $"↵: {palette.TestMode}, wanted {target.Id()}";
                if (!palette.TestPress("chip") || palette.TestMode != "root") return "the chip: " + palette.TestMode;
                // Ask AI ⇥ is Tab: "cb" Tab goes into Clipboard History.
                palette.TestEnter(Mode.Root, "");
                palette.TestType("cb");
                if (!palette.TestPress("ask") || palette.TestMode != "clipboard") return "Ask AI's Tab: " + palette.TestMode;
                palette.TestPress("tab");
                if (!palette.TestFooter.Contains("· Text", StringComparison.Ordinal)) return "the filter's Tab: " + palette.TestFooter;
                if (!palette.TestPress("pill") || !palette.TestFooter.Contains("· Link", StringComparison.Ordinal)) return "the pill: " + palette.TestFooter;
                palette.TestPress("chip");
                return palette.TestMode == "root" ? null : "the chip from Clipboard History: " + palette.TestMode;
            }
            finally { palette.TestEnter(Mode.Root, ""); }
        });

        Check("mouse: AI context chips' ×, Information values copy, code blocks have Copy", () =>
        {
            try
            {
                palette.TestEnter(Mode.Ai, "");
                var chat = palette.TestChat;
                chat.Chips.Clear();
                chat.Chips.Add(new AiContextChip("clipboard", "first", "one"));
                chat.Chips.Add(new AiContextChip("clipboard", "second", "two"));
                palette.TestRenderChat();
                var closes = palette.TestChipCloses();
                if (closes.Count != 2 || closes[0].Cursor != Cursors.Hand) return $"{closes.Count} × buttons";
                closes[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                if (chat.Chips.Count != 1 || chat.Chips[0].Label != "second" || palette.TestChipCloses().Count != 1) return "× removed: " + string.Join(",", chat.Chips.Select(c => c.Label));
                chat.Chips.Clear();

                var copied = new List<string>();
                var real = palette.CopyValue;
                palette.CopyValue = copied.Add;
                try
                {
                    var shown = new TextBlock { Text = "Text" };
                    palette.ClickInfoValue(new InfoRow("Type", "Text"), shown);
                    if (copied.Count != 1 || copied[0] != "Text" || shown.Text != "Copied") return $"value: copied {string.Join(",", copied)}, shows {shown.Text}";
                }
                finally { palette.CopyValue = real; }
                if (!new InfoRow("Site", "x", "https://example.com").IsLink || new InfoRow("A", "b").IsLink) return "links";

                var text = new TextBlock();
                PaletteWindow.AddAnswerWithCode(text.Inlines, "Here:\n```python\nprint('bp')\n```\n", System.Windows.Media.Brushes.Gray);
                var copy = text.Inlines.OfType<Run>().FirstOrDefault(r => r.Text == "Copy");
                return copy != null && copy.Cursor == Cursors.Hand ? null : "no Copy link on the code block";
            }
            finally { palette.TestLeaveAi(); palette.TestEnter(Mode.Root, ""); }
        });
    }
}
