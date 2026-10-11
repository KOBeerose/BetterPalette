// The Files mode (the Mac's .files): Windows Search by name or contents, path browsing, a preview with the
// shell's thumbnail and an Information table, and file actions. Search results arrive asynchronously
// (FileSearch.cs); browsing a path is one directory read, done as you type.

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private FileSearch? fileSearch;
    private int fileGeneration;
    private string fileQuery = "";
    private List<string> fileResults = new();
    private string? fileError;
    private bool fileByContent;
    private int thumbGeneration;

    private FileSearch Files
    {
        get
        {
            if (fileSearch != null) return fileSearch;
            fileSearch = new FileSearch(Dispatcher);
            fileSearch.Results += (g, paths, error) =>
            {
                if (g != fileGeneration) return;
                fileResults = paths;
                fileError = error;
                if (Mode == Mode.Files && !FileSearch.IsPath(Query)) Refresh();
            };
            return fileSearch;
        }
    }

    private void RefreshFiles()
    {
        if (RefreshDropped()) return;
        var text = Query;
        ModeChipText.Text = FileSearch.IsPath(text) ? "Files" : fileByContent ? "Files · Contents" : "Files · Name";
        if (FileSearch.IsPath(text))
        {
            hits = FileSearch.Browse(text).Select(FileHit).ToList();
            rows = hits.Select(FileRow).ToList();
            AddPathRunRow(text); // \\server\share, C:\…\app.exe [arguments] (PaletteWindow.Run.cs)
            if (rows.Count == 0) rows.Add(new Row { Title = Directory.Exists(FileSearch.Expand(text)) ? "Empty folder" : "No such folder", Glyph = GlyphFile });
            return;
        }
        var trimmed = text.Trim();
        if (trimmed.Length < 2)
        {
            hits = new();
            rows = new() { new Row { Title = fileByContent ? "Type a word to find inside files" : "Type part of a file name", Subtitle = "   ~\\ or C:\\ browses folders · Tab: name or contents", Glyph = GlyphFile } };
            Files.Warm();
            return;
        }
        if (trimmed != fileQuery)
        {
            fileQuery = trimmed;
            fileGeneration = Files.Search(trimmed, fileByContent);
            fileError = null;
            // Keep showing the last results until the new ones land (no flicker while typing).
        }
        hits = fileResults.Select(FileHit).ToList();
        rows = hits.Select(FileRow).ToList();
        if (fileError != null) rows = new() { new Row { Title = fileError, Glyph = GlyphFile } };
        else if (rows.Count == 0) rows.Add(new Row { Title = $"Searching for “{trimmed}”…", Glyph = GlyphSearch });
    }

    private static Hit FileHit(string path) =>
        new(Kind.File, Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path, FileSearch.Tilde(Path.GetDirectoryName(path) ?? ""), path);

    private Row FileRow(Hit hit) => new()
    {
        Title = hit.Title,
        Subtitle = hit.Subtitle,
        Glyph = GlyphFile,
        LazyIcon = r => icons?.Request(hit.Action, r),
    };

    /// <summary>Tab in Files: into the selected folder while browsing, otherwise switch name ↔ contents.</summary>
    private void FilesTab()
    {
        if (FileSearch.IsPath(Query))
        {
            if (SelectedHit is { Kind: Kind.File } hit)
            {
                SetQuery(FileSearch.Tilde(hit.Action) + (Directory.Exists(hit.Action) ? "\\" : ""));
                SearchBox.CaretIndex = Query.Length;
                Refresh();
            }
            return;
        }
        fileByContent = !fileByContent;
        fileQuery = "";
        fileResults = new();
        Refresh();
    }

    /// <summary>The preview: the shell's thumbnail (or icon), then Kind, Size, Modified, Where.</summary>
    private void ShowFileDetail(string? path)
    {
        DetailText.Visibility = Visibility.Collapsed;
        DetailImage.Source = null;
        if (path == null) { PreviewFrame.Visibility = Visibility.Collapsed; InfoPanel.Visibility = Visibility.Collapsed; return; }
        PreviewFrame.Visibility = Visibility.Visible;
        var meta = new List<InfoRow>();
        try
        {
            if (Directory.Exists(path))
            {
                int count = new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).Take(10000).Count();
                meta.Add(new("Kind", "Folder"));
                meta.Add(new("Contains", $"{count:N0} item{(count == 1 ? "" : "s")}"));
                meta.Add(new("Modified", Directory.GetLastWriteTime(path).ToString("g", CultureInfo.CurrentCulture)));
            }
            else if (File.Exists(path))
            {
                var info = new FileInfo(path);
                meta.Add(new("Kind", Shell.TypeName(path) ?? info.Extension.TrimStart('.').ToUpperInvariant() + " file"));
                meta.Add(new("Size", Bytes(info.Length)));
                meta.Add(new("Modified", info.LastWriteTime.ToString("g", CultureInfo.CurrentCulture)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        meta.Add(new("Where", FileSearch.Tilde(Path.GetDirectoryName(path) ?? path)));
        InfoRows.ItemsSource = meta;
        InfoPanel.Visibility = Visibility.Visible;

        // The thumbnail is made on its own STA thread (thumbnail handlers can be slow); the newest selection wins.
        int g = ++thumbGeneration;
        int px = (int)Math.Round(240 * scale * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var thread = new Thread(() =>
        {
            var image = Shell.Thumbnail(path, px);
            Dispatcher.BeginInvoke(() => { if (g == thumbGeneration && Mode is Mode.Files or Mode.Screenshots) DetailImage.Source = image; });
        })
        { IsBackground = true, Name = "BetterPalette thumbnail" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static string Bytes(long n)
    {
        string[] units = { "bytes", "KB", "MB", "GB", "TB" };
        double v = n;
        int u = 0;
        while (v >= 1000 && u < units.Length - 1) { v /= 1000; u++; }
        return u == 0 ? $"{n:N0} bytes" : $"{v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture)} {units[u]}";
    }

    /// <summary>Open, Show in Explorer, Copy Path, Copy Name, Open With…, Copy File (to paste in Explorer).</summary>
    private List<PaletteAction> FileActions(Hit hit)
    {
        var path = hit.Action;
        var list = new List<PaletteAction>
        {
            new("Open", "↵", () => { Remember(hit); HidePalette(); ShellOpen(path); }),
            new("Show in Explorer", "Ctrl+↵", () => { HidePalette(); ShowInExplorer(path); }),
            new("Copy Path", "Shift+↵", () => Copy(path)),
            new("Copy Name", "Ctrl+Shift+C", () => Copy(hit.Title)),
            new("Copy File", "Ctrl+Shift+Y", () =>
            {
                ClipboardHistory.CopyFiles(new[] { path });
                HidePalette();
                Hud.Show("Copied: paste it in Explorer");
            }),
            new("Open With…", "Ctrl+Shift+O", () => { HidePalette(); Shell.OpenWith(path); }),
        };
        AddFileExtras(list, hit); // Open in Terminal, Save as Quicklink, Exclude from Index, the folder's sort (PaletteWindow.FileExtras.cs)
        return list;
    }
}
