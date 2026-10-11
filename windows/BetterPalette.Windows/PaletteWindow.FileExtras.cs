// File rows' extra actions (ROADMAP 6.18; FileExtras.cs): Open in Terminal, Save as Quicklink, Exclude from Index, and
// while browsing a folder, Sort by Date Modified / Sort by Name, remembered for that folder.

namespace BetterPalette;

public partial class PaletteWindow
{
    private void AddFileExtras(List<PaletteAction> list, Core.Hit hit)
    {
        var path = hit.Action;
        list.Add(new("Open in Terminal", "Ctrl+Alt+T", () =>
        {
            if (FileExtras.OpenTerminal(path) is { } problem) { Hud.Show(problem); return; }
            HidePalette();
        }));
        list.Add(new("Save as Quicklink", "", () => SaveQuicklinkFlow(path, Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path)));
        list.Add(new("Exclude from Index", "", () => ExcludeFromFiles(path)));
        if (Mode == Mode.Files && FileSearch.IsPath(Query) && FileSearch.BrowseFolder(Query) is { } folder)
        {
            bool byDate = Settings.Data.SortsByDate(folder);
            list.Add(new(byDate ? "Sort by Name" : "Sort by Date Modified", "", () => SortFolder(folder, !byDate)));
        }
    }

    /// <summary>Adds the path to windowsFileSearchExcluded (written with ~ for the home folder) and drops it from the rows.</summary>
    private void ExcludeFromFiles(string path)
    {
        var entry = FileSearch.Tilde(path.Length > 3 ? path.TrimEnd('\\') : path);
        var next = Settings.Data.Clone();
        if (!next.ExcludedFromFiles(path)) next.FileSearchExcluded.Add(entry);
        Settings.Update(next);
        fileResults.RemoveAll(p => next.ExcludedFromFiles(p));
        Hud.Show($"Left out of file search: {entry} (Settings → General → Files and fallbacks)");
        Refresh(keepSelection: true);
    }

    private void SortFolder(string folder, bool byDate)
    {
        var next = Settings.Data.Clone();
        FileExtras.SetFolderSort(next, folder, byDate);
        Settings.Update(next);
        Refresh();
        Select(0);
        SelectionChanged();
    }
}
