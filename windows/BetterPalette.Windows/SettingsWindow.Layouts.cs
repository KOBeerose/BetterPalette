// Settings → Window commands → App layouts (ROADMAP 6.27, WindowLayouts.cs), built in code with the existing card helpers
// below Custom layouts: each saved layout with its name (renamed when the box loses the focus), its apps and Remove, and
// Save Current Windows. Layouts saved from the palette (Save Current Layout…) show up here as they're made.

using System.Text.Json;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel? appLayoutList;
    private string shownLayouts = "";

    /// <summary>Once, from BuildFeatureCards.</summary>
    private void BuildLayoutCard()
    {
        appLayoutList = new StackPanel();
        var card = Card("App layouts", "",
            "Several apps in their places at once: run a layout by its name in search and each app's window goes where it was saved, launching the apps that aren't open. Save Current Layout… in search (or the button here) records the windows on this desktop, front to back.",
            "app layouts workspace arrange windows apps save current layout restore multi monitor",
            Plain("Save Current Windows", () => SaveCurrentWindows()), appLayoutList);
        WindowDetails.Children.Add(card); // after Custom layouts, enabled with the window commands
        ShowAppLayouts();
    }

    private void SaveCurrentWindows()
    {
        var placements = WindowLayouts.CaptureAll(SwitchWindows.Enumerate(), WindowCommands.VisibleFrame, WindowLayouts.Ordered(WindowCommands.WorkAreas()));
        if (placements.Count == 0) return;
        PaletteWindow.SaveLayout($"Layout {Settings.Data.WindowLayouts.Count + 1}", placements);
        ShowAppLayouts();
    }

    /// <summary>The layouts as saved now; rebuilt only when they changed (RefreshFeatureCards).</summary>
    private void ShowAppLayouts()
    {
        if (appLayoutList == null) return;
        var json = JsonSerializer.Serialize(Settings.Data.WindowLayouts);
        if (json == shownLayouts) return;
        shownLayouts = json;
        appLayoutList.Children.Clear();
        foreach (var layout in Settings.Data.WindowLayouts)
        {
            var id = layout.Id;
            var name = Box(layout.Name, text => Change(d => { if (d.WindowLayouts.FirstOrDefault(l => l.Id == id) is { } l && text.Trim().Length > 0) l.Name = text.Trim(); }));
            var apps = string.Join(" · ", layout.Windows.Select(w => $"{(w.Name.Length > 0 ? w.Name : Path.GetFileNameWithoutExtension(w.App))} {Share(w.Width)}×{Share(w.Height)}{(w.Display > 0 ? $" on display {w.Display + 1}" : "")}"));
            var remove = Glyph("", "Remove", () => { Change(d => d.WindowLayouts.RemoveAll(l => l.Id == id)); ShowAppLayouts(); });
            appLayoutList.Children.Add(Row(Vertical(name, Caption(apps)), remove));
        }
        if (Settings.Data.WindowLayouts.Count == 0) appLayoutList.Children.Add(Caption("No layouts yet."));
    }

    private static string Share(double fraction) => $"{Math.Round(fraction * 100):0}%";
}
