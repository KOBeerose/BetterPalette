// Building blocks for the Settings window, in the shape of the Windows Community Toolkit's SettingsCard
// (what PowerToys Settings is made of): an icon, a header, a description and the control on the right.
// Drawn by the templates in SettingsTheme.xaml with the Fluent theme's own brushes, so light and dark mode
// and the accent colour follow Windows. No packages: plain WPF on .NET 10's Fluent theme.
//
// Cards that follow each other on a page form one group, drawn as one surface with a line between rows (the
// Mac's grouped form, WinUI's open SettingsExpander). SettingsGroups works that out from the page as built, so
// the code that adds cards doesn't change; a description longer than one sentence moves under its group, as a
// footnote (research/settings-design.md).

using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterPalette;

/// <summary>Where a card sits in its group: which corners are rounded, and whether a line separates it from the one above.</summary>
public enum CardPosition { Only, First, Middle, Last }

public class SettingsCard : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(object), typeof(SettingsCard), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    /// <summary>Extra words the settings search should match ("hotkey shortcut keyboard").</summary>
    public static readonly DependencyProperty KeywordsProperty = DependencyProperty.Register(nameof(Keywords), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    /// <summary>Content below the header row, full width (lists, multi-line boxes).</summary>
    public static readonly DependencyProperty BodyProperty = DependencyProperty.Register(nameof(Body), typeof(object), typeof(SettingsCard), new PropertyMetadata(null));
    /// <summary>Set by SettingsGroups: the card's place in its group.</summary>
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(CardPosition), typeof(SettingsCard), new PropertyMetadata(CardPosition.Only));
    /// <summary>Set by SettingsGroups: the description is shown in the group's footnote rather than under the header.</summary>
    public static readonly DependencyProperty DescriptionInFootnoteProperty = DependencyProperty.Register(nameof(DescriptionInFootnote), typeof(bool), typeof(SettingsCard), new PropertyMetadata(false));
    /// <summary>Set by SettingsGroups on a group's last card: the footnote drawn under the group.</summary>
    public static readonly DependencyProperty FootnoteProperty = DependencyProperty.Register(nameof(Footnote), typeof(object), typeof(SettingsCard), new PropertyMetadata(null));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>A Segoe Fluent Icons code point.</summary>
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string Keywords { get => (string)GetValue(KeywordsProperty); set => SetValue(KeywordsProperty, value); }
    public object? Body { get => GetValue(BodyProperty); set => SetValue(BodyProperty, value); }
    public CardPosition Position { get => (CardPosition)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public bool DescriptionInFootnote { get => (bool)GetValue(DescriptionInFootnoteProperty); set => SetValue(DescriptionInFootnoteProperty, value); }
    public object? Footnote { get => GetValue(FootnoteProperty); set => SetValue(FootnoteProperty, value); }

    /// <summary>An image drawn instead of the glyph (an extension's or a command's icon), 20 px.</summary>
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(nameof(Picture), typeof(ImageSource), typeof(SettingsCard), new PropertyMetadata(null));
    /// <summary>WinUI's IsClickEnabled: the whole row is a button to another page (a chevron on the right, hover, Enter and
    /// Space); the controls on it still work on their own.</summary>
    public static readonly DependencyProperty IsClickEnabledProperty = DependencyProperty.Register(nameof(IsClickEnabled), typeof(bool), typeof(SettingsCard),
        new PropertyMetadata(false, (d, e) => ((SettingsCard)d).Focusable = (bool)e.NewValue));

    /// <summary>The body is a list with nothing in it yet (no run commands, no Auto Quit apps): it takes no room, so the row
    /// is as tall as its neighbours. Worked out on each measure, so a first item brings the space back.</summary>
    public static readonly DependencyProperty BodyEmptyProperty = DependencyProperty.Register(nameof(BodyEmpty), typeof(bool), typeof(SettingsCard), new PropertyMetadata(false));
    public bool BodyEmpty { get => (bool)GetValue(BodyEmptyProperty); private set => SetValue(BodyEmptyProperty, value); }

    protected override Size MeasureOverride(Size constraint)
    {
        bool empty = Body is Panel { Children.Count: 0 } or ItemsControl { HasItems: false };
        if (empty != BodyEmpty) BodyEmpty = empty;
        return base.MeasureOverride(constraint);
    }

    public ImageSource? Picture { get => (ImageSource?)GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public bool IsClickEnabled { get => (bool)GetValue(IsClickEnabledProperty); set => SetValue(IsClickEnabledProperty, value); }

    /// <summary>A click on a clickable row (not on a control in it), or Enter / Space on it.</summary>
    public event RoutedEventHandler? Click;

    internal void PerformClick() => Click?.Invoke(this, new RoutedEventArgs());

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsClickEnabled || e.Handled) return; // a button or switch on the row handled its own click
        e.Handled = true;
        PerformClick();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsClickEnabled || e.Handled || e.OriginalSource != this || e.Key is not (Key.Enter or Key.Space)) return;
        e.Handled = true;
        PerformClick();
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new SettingsCardPeer(this);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // What decides the grouping changed: regroup the page (coalesced, before the next frame).
        if (e.Property == DescriptionProperty || e.Property == VisibilityProperty || e.Property == ContentProperty || e.Property == BodyProperty) SettingsGroups.Invalidate(this);
    }

    /// <summary>A clickable row is a button named after its header to UI Automation; other rows are groups.</summary>
    private sealed class SettingsCardPeer(SettingsCard card) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(card), System.Windows.Automation.Provider.IInvokeProvider
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            card.IsClickEnabled ? System.Windows.Automation.Peers.AutomationControlType.Button : System.Windows.Automation.Peers.AutomationControlType.Group;
        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : card.Header;
        protected override string GetClassNameCore() => nameof(SettingsCard);
        public override object? GetPattern(System.Windows.Automation.Peers.PatternInterface pattern) =>
            pattern == System.Windows.Automation.Peers.PatternInterface.Invoke && card.IsClickEnabled ? this : base.GetPattern(pattern);
        public void Invoke() => card.PerformClick();
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        SettingsGroups.Invalidate(this); // added to a page (or a list filled later, like Import's sources)
    }
}

/// <summary>Groups a page's cards: consecutive visible cards (nested vertical StackPanels are looked through) form a group
/// until a group header, another element or the page's end. Long descriptions go to the group's footnote.</summary>
internal static partial class SettingsGroups
{
    /// <summary>A secondary line under a row's label stays one sentence of at most this many characters.</summary>
    public const int InlineLimit = 110;

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-Z0-9“""‘(])")]
    private static partial Regex SentenceBreak();

    /// <summary>Whether a card's description stays under its label: info rows (nothing on the right, no body) always do.</summary>
    public static bool IsInline(SettingsCard card) =>
        card.Description is not string text || (card.Content == null && card.Body == null) || IsShort(text);

    public static bool IsShort(string text) => text.Length <= InlineLimit && !text.Contains('\n') && !SentenceBreak().IsMatch(text);

    /// <summary>Asks the card's window to regroup its current page (SettingsWindow.RequestRegroup).</summary>
    public static void Invalidate(SettingsCard card)
    {
        if (Window.GetWindow(card) is SettingsWindow w) w.RequestRegroup();
    }

    /// <summary>Groups the cards in `page` (and the vertical StackPanels inside it).</summary>
    public static void Apply(Panel page)
    {
        var run = new List<SettingsCard>();
        Walk(page, run);
        Flush(run);
    }

    private static void Walk(Panel panel, List<SettingsCard> run)
    {
        foreach (UIElement child in panel.Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (child is SettingsCard card) run.Add(card);
            else if (child is StackPanel { Orientation: Orientation.Vertical } inner) Walk(inner, run);
            else Flush(run);
        }
    }

    private static void Flush(List<SettingsCard> run)
    {
        if (run.Count == 0) return;
        var moved = new List<SettingsCard>();
        for (int i = 0; i < run.Count; i++)
        {
            var card = run[i];
            card.Position = run.Count == 1 ? CardPosition.Only : i == 0 ? CardPosition.First : i == run.Count - 1 ? CardPosition.Last : CardPosition.Middle;
            bool footnote = !IsInline(card) && ((string)card.Description!).Length > 0;
            card.DescriptionInFootnote = footnote;
            if (footnote) moved.Add(card);
            if (i < run.Count - 1) card.Footnote = null;
        }
        run[^1].Footnote = moved.Count == 0 ? null : FootnoteFor(moved, labelled: run.Count > 1);
        run.Clear();
    }

    /// <summary>The moved descriptions, one paragraph each; in a group of several rows each starts with its row's label.</summary>
    private static FrameworkElement FootnoteFor(List<SettingsCard> cards, bool labelled)
    {
        var panel = new StackPanel();
        foreach (var card in cards)
        {
            var text = new TextBlock { Margin = new Thickness(0, 0, 0, 4) };
            text.SetResourceReference(FrameworkElement.StyleProperty, "Footnote");
            if (labelled) text.Inlines.Add(new Run(card.Header + ": ") { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new Run((string)card.Description!));
            panel.Children.Add(text);
        }
        return panel;
    }
}

/// <summary>A settings page: a vertical StackPanel that can lay out only its first screenful at first (`Defer`), so a long
/// page (General has some 70 rows, each a Fluent template) is on screen in one short layout pass; `Reveal` lays out the
/// rest, a moment after the first frame (SettingsWindow.ShowPage).</summary>
public class PagePanel : StackPanel
{
    private double deferBelow = double.PositiveInfinity;
    private int measured;

    public bool IsDeferred => !double.IsPositiveInfinity(deferBelow);

    /// <summary>Lays out only the children that start within `height`; the others aren't measured, templated or drawn yet.</summary>
    public void Defer(double height)
    {
        deferBelow = height;
        InvalidateMeasure();
    }

    public void Reveal()
    {
        if (!IsDeferred) return;
        deferBelow = double.PositiveInfinity;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (!IsDeferred || Orientation != Orientation.Vertical) return base.MeasureOverride(constraint);
        var available = new Size(constraint.Width, double.PositiveInfinity);
        double width = 0, height = 0;
        measured = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (height >= deferBelow) break;
            child.Measure(available);
            measured++;
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (!IsDeferred || Orientation != Orientation.Vertical) return base.ArrangeOverride(arrangeSize);
        double y = 0;
        int i = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (i++ >= measured) break;
            child.Arrange(new Rect(0, y, arrangeSize.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return arrangeSize;
    }
}

/// <summary>A choice of two to five short options side by side: the Mac's segmented picker (Size: Compact, Comfortable,
/// Large), drawn as WinUI's Segmented (SettingsTheme.xaml). A ListBox underneath, so it's one tab stop and a list with
/// selectable items to UI Automation (each item's name is its label); ←/→, Home and End move the selection.</summary>
public class SegmentedControl : ListBox
{
    protected override DependencyObject GetContainerForItemOverride() => new SegmentedItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is SegmentedItem;

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        // Tabbing in lands on the selected option, as in a radio group.
        if (e.NewValue is true && Mouse.LeftButton != MouseButtonState.Pressed && ItemContainerGenerator.ContainerFromIndex(SelectedIndex) is SegmentedItem { IsKeyboardFocused: false } item)
            Dispatcher.BeginInvoke(() => item.Focus());
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Navigate(e.Key)) e.Handled = true;
        else base.OnKeyDown(e);
    }

    /// <summary>←/→/Home/End: selects that option (the next enabled one) and focuses it. False for other keys.</summary>
    internal bool Navigate(Key key)
    {
        int count = Items.Count, to;
        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        switch (key)
        {
            case Key.Left: to = Step(rtl ? 1 : -1); break;
            case Key.Right: to = Step(rtl ? -1 : 1); break;
            case Key.Home: to = Step(1, from: -1); break;
            case Key.End: to = Step(-1, from: count); break;
            default: return false;
        }
        if (to < 0 || to == SelectedIndex) return true;
        SelectedIndex = to;
        if (IsKeyboardFocusWithin) (ItemContainerGenerator.ContainerFromIndex(to) as UIElement)?.Focus();
        return true;

        // The next enabled option that way, or -1.
        int Step(int by, int? from = null)
        {
            for (int i = (from ?? SelectedIndex) + by; i >= 0 && i < count; i += by)
                if ((ItemContainerGenerator.ContainerFromIndex(i) ?? Items[i]) is not UIElement { IsEnabled: false }) return i;
            return -1;
        }
    }
}

/// <summary>One option of a SegmentedControl; its Tag holds the value, as a ComboBoxItem's does.</summary>
public class SegmentedItem : ListBoxItem
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is string label) System.Windows.Automation.AutomationProperties.SetName(this, label);
    }
}

/// <summary>A left-pane entry: a glyph and a label, with the page's sidebar group, subtitle and icon tile
/// (shared/settings-pages.json). An extension's own page has a breadcrumb (`Crumb`, "Raycast Extensions").</summary>
public sealed record NavEntry(string Id, string Title, string Glyph)
{
    /// <summary>The sidebar group's caption ("" for the first group, "Features", "Extensions").</summary>
    public string Group { get; init; } = "";
    public string Subtitle { get; init; } = "";
    /// <summary>The icon tile: the page's two colours, top to bottom (frozen).</summary>
    public Brush Tile { get; init; } = Brushes.Gray;
    /// <summary>Search words for the page itself.</summary>
    public string Keywords { get; init; } = "";
    /// <summary>The parent page's title on a sub-page, shown before the title in the header.</summary>
    public string Crumb { get; init; } = "";
    public Visibility CrumbVisibility => Crumb.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>An extension's page: its own icon instead of a tile (decoded after the sidebar shows).</summary>
    public SettingsPicture? Picture { get; init; }
    public Visibility TileVisibility => Picture == null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PictureVisibility => Picture == null ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>An image that arrives later (an extension's icon, decoded off the UI thread): the sidebar, the page header and
/// the rows bind to it.</summary>
public sealed class SettingsPicture : System.ComponentModel.INotifyPropertyChanged
{
    private ImageSource? image;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public ImageSource? Image
    {
        get => image;
        set { image = value; PropertyChanged?.Invoke(this, new(nameof(Image))); }
    }
}

/// <summary>A settings-search hit: the card's header, its page, and the card to bring into view.</summary>
public sealed record SettingsSearchHit(string Header, string Page, string Glyph, SettingsCard Card)
{
    public override string ToString() => Header;
}
