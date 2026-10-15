// Settings cards for the features of 2026-10-14 (keys next to each feature), built in code with the existing card
// helpers so the XAML stays as it was:
//   Quicklinks: Prefer existing tab (ExistingTab.cs).

using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? preferTabBox;

    /// <summary>Once, from the constructor.</summary>
    private void BuildFeatureCards()
    {
        bool was = loading;
        loading = true;
        preferTabBox = Switch((d, on) => d.QuicklinkPreferExistingTab = on);
        PageQuicklinks.Children.Add(new SettingsCard
        {
            Header = "Prefer an open tab", Icon = "", Keywords = "prefer existing tab switch browser window already open quicklink reuse",
            Description = "Opening a web quicklink first looks for a browser window already showing that page (Edge, Chrome, Brave, Vivaldi, Arc or Firefox) and brings it to the front instead of opening a new tab. Only the tab each window shows counts, private windows are never read, and if none matches within a moment the link opens as usual.",
            Content = preferTabBox,
        });
        RefreshFeatureCards();
        Settings.Changed += OnSettingsChangedFeatures;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedFeatures;
        loading = was;
    }

    private void OnSettingsChangedFeatures(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshFeatureCards);

    private void RefreshFeatureCards()
    {
        if (preferTabBox == null) return;
        bool was = loading;
        loading = true;
        preferTabBox.IsChecked = Settings.Data.QuicklinkPreferExistingTab;
        loading = was;
    }
}
