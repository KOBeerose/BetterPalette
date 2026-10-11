// Settings cards for the productivity extras of 2026-10-11 (keys in Settings.Productivity.cs), built in code so the XAML
// stays as it was:
//   General → Search: Thousands separators (the calculator's answers);
//   Clipboard History: copies at the same moment are one item.

using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? groupingBox, groupCopiesBox;

    /// <summary>Once, from the constructor.</summary>
    private void BuildProductivityCards()
    {
        bool was = loading;
        loading = true;
        groupingBox = Switch((d, on) => d.CalculatorGrouping = on);
        var grouping = new SettingsCard
        {
            Header = "Thousands separators in answers", Icon = "", Keywords = "calculator thousands separators grouping digits region format comma point unformatted",
            Description = "The calculator shows \"1,234,567.5\" the way your region writes numbers (Settings → Time & language → Region), and reads numbers typed that way. Copy Unformatted Answer (Ctrl+Shift+↵) copies it without the separators.",
            Content = groupingBox,
        };
        int at = CardOf(CurrencyBox) is { } currency ? PageGeneral.Children.IndexOf(currency) + 1 : PageGeneral.Children.Count;
        PageGeneral.Children.Insert(at, grouping);

        groupCopiesBox = Switch((d, on) => d.ClipboardGroupCopies = on);
        PageClipboard.Children.Add(new SettingsCard
        {
            Header = "Copies at the same moment are one item", Icon = "", Keywords = "group simultaneous copies burst merge duplicate items clipboard",
            Description = "When an app copies several times within half a second, only the last copy is kept (copied files add up). Off: every copy is its own item.",
            Content = groupCopiesBox,
        });
        RefreshProductivity();
        Settings.Changed += OnSettingsChangedProductivity;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedProductivity;
        loading = was;
    }

    private void OnSettingsChangedProductivity(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshProductivity);

    private void RefreshProductivity()
    {
        if (groupingBox == null) return;
        var s = Settings.Data;
        bool was = loading;
        loading = true;
        groupingBox.IsChecked = s.CalculatorGrouping;
        groupCopiesBox!.IsChecked = s.ClipboardGroupCopies;
        loading = was;
    }
}
