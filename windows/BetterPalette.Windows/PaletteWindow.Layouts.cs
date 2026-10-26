// Save Current Layout… (ROADMAP 6.27, WindowLayouts.cs): the windows on this desktop as they are now, read on the thread
// pool while the palette stays open over them (its own windows are never listed), then named in the field. Applying a
// layout is WindowLayouts.Run, from the root action like the other window commands.

namespace BetterPalette;

public partial class PaletteWindow
{
    private void SaveCurrentLayout()
    {
        Task.Run(() => WindowLayouts.CaptureAll(SwitchWindows.Enumerate(), WindowCommands.VisibleFrame, WindowLayouts.Ordered(WindowCommands.WorkAreas())))
            .ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                var placements = t.IsCompletedSuccessfully ? t.Result : new();
                if (placements.Count == 0) { Hud.Show("No windows to save on this desktop"); return; }
                var suggested = $"Layout {Settings.Data.WindowLayouts.Count + 1}";
                Ask($"Name the layout of {placements.Count} window{(placements.Count == 1 ? "" : "s")}", suggested, null, name =>
                {
                    var layout = SaveLayout(name.Trim().Length > 0 ? name.Trim() : suggested, placements);
                    Hud.Show($"Saved “{layout.Name}”: {WindowLayouts.Summary(layout)}");
                });
            }));
    }

    /// <summary>Adds a layout (or replaces the one with that name), saved and indexed at once.</summary>
    internal static AppLayout SaveLayout(string name, List<AppPlacement> placements)
    {
        var next = Settings.Data.Clone();
        var layout = next.WindowLayouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase)) ?? new AppLayout { Name = name };
        layout.Windows = placements;
        if (!next.WindowLayouts.Contains(layout)) next.WindowLayouts.Add(layout);
        Settings.Update(next);
        return layout;
    }
}
