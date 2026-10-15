// The results list under the mouse: the row or tile the pointer rests on is lit a step lighter than the selection
// (Raycast's hover). One index; the highlight is a child DrawingVisual over the list, so a hover change redraws that
// one rounded rectangle and nothing else: the rows' own drawing (OnRender) is never invalidated by the mouse, and the
// palette never refreshes. Cleared when the pointer leaves, when the list scrolls or changes, and on any key; it comes
// back on the next real move (a move to the same point, which WPF sends after a layout pass, is ignored, so a still
// pointer never takes the highlight back from the keys).
//
// Clicks are the palette's (PaletteWindow.Mouse.cs): a click selects, a double-click runs, a right-click opens Ctrl+K,
// as on the Mac (macos/Sources/Views.swift ResultsView.mouseDown, TileGrid.swift).
//
// The hooks in ResultsList.cs are one line each: the constructor, ItemsSource, SelectedIndex, SetOffset, Measure.

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterPalette;

public sealed partial class ResultsList
{
    // A row: a fill lighter than the selection's 0x1A. A tile: a faint ring (a fill would tint its picture).
    private static readonly Brush HoverFill = Frozen(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));
    private static readonly Pen HoverRing = FrozenPen(Color.FromArgb(0x47, 0xFF, 0xFF, 0xFF));

    private readonly DrawingVisual hoverLayer = new();
    private int hovered = -1;
    private Point? lastPointer;

    /// <summary>The row or tile under the pointer, or -1.</summary>
    public int HoveredIndex => hovered;

    /// <summary>Tests: how many times the hover layer was drawn, and how many times the rows were invalidated.</summary>
    public int HoverDraws { get; private set; }
    public int Invalidations { get; private set; }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? hoverLayer : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Every redraw of the rows goes through here (counted, so tests can tell the mouse never asks for one).</summary>
    private void Redraw()
    {
        Invalidations++;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        HoverAt(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        lastPointer = null;
        SetHover(-1);
    }

    /// <summary>The pointer at `p` (this element's coordinates): what OnMouseMove does, and what tests drive.</summary>
    public void HoverAt(Point p)
    {
        if (lastPointer == p) return; // WPF's move after a layout pass, the pointer still: the keys keep the list
        lastPointer = p;
        SetHover(IndexAt(p));
    }

    /// <summary>A key was pressed, or the list scrolled or changed: no highlight until the pointer moves again.</summary>
    public void ClearHover() => SetHover(-1);

    private void SetHover(int index)
    {
        if (index >= items.Count) index = -1;
        if (index == hovered) return;
        hovered = index;
        DrawHover();
    }

    /// <summary>Draws the highlight alone (none on the selected row: the selection already says it).</summary>
    private void DrawHover()
    {
        HoverDraws++;
        using var dc = hoverLayer.RenderOpen();
        int i = hovered;
        if (i < 0 || i >= items.Count || i == selected || bodyTops.Length != items.Count) return;
        if (tiles != null)
        {
            var frame = new Rect(lefts[i], bodyTops[i] - offset, tileWidths[i], tileHeights[i]);
            dc.DrawRoundedRectangle(null, HoverRing, Inflate(frame), TileRadius, TileRadius);
        }
        else if (columns > 1)
        {
            dc.DrawRoundedRectangle(null, HoverRing, Inflate(new Rect(lefts[i], bodyTops[i] - offset, tile, tile)), 10, 10);
        }
        else
        {
            dc.DrawRoundedRectangle(HoverFill, null, new Rect(Inset, bodyTops[i] - offset, Math.Max(0, ActualWidth - 2 * Inset), BodyHeight(i)), 8, 8);
        }
    }
}
