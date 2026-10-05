// Extension Store in the palette (cmd:store, Mode.Store): Raycast's store listed and searched in the custom-drawn
// results list, and an update check for installed extensions. ↵ on an extension opens its install flow in the Store
// window (StoreWindow.cs: the source is downloaded, hash-checked and scanned, and you see what it can do before it's
// built); Ctrl+↵ opens its store page. The Mac's "Extension Store" command opens its Settings sheet; here the browsing
// happens where you typed. Same class as PaletteWindow.xaml.cs; the hooks there are one line each.
//
// Network only while this mode is open (the listing, a search 300 ms after you stop typing, icons for rows on screen),
// never at startup; the last listing is kept for the next visit (shown at once while a fresh one loads).

using System.Text.Json.Nodes;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Extensions;

namespace BetterPalette;

public partial class PaletteWindow
{
    private sealed class StoreBrowse
    {
        public string? Query;           // what the shown results answer
        public string? Asked;           // what was last asked for
        public List<StoreExtension> Results = new();
        public string? Error;
        public bool Loading;
        public int Generation;
        public DateTime LoadedAt;
        /// <summary>Installed extensions' update state after Check for Updates: name → (state, listing).</summary>
        public Dictionary<string, (ExtensionStore.UpdateState State, StoreExtension? Listing, string? Error)>? Updates;
        public bool Checking;
    }

    private readonly StoreBrowse store = new();
    private DispatcherTimer? storeTimer;
    private readonly Dictionary<string, ExtensionIcons.Plan> storeIcons = new();
    private static readonly InstalledExtension StoreIconOwner = new() { Name = "store", Title = "Extension Store", Dir = Path.GetTempPath(), Commands = Array.Empty<ExtensionCommand>() };

    /// <summary>Tests: what ↵ would open in the Store window (the name), instead of opening it.</summary>
    internal Action<string, bool>? StoreOpenOverride { get; set; }

    private void RefreshStore()
    {
        var q = Query.Trim();
        // A new search 300 ms after the last keystroke; the empty search lists the store's front page at once (again if it's
        // more than five minutes old).
        if (q != store.Asked || q.Length == 0 && !store.Loading && DateTime.UtcNow - store.LoadedAt > TimeSpan.FromMinutes(5))
        {
            store.Asked = q;
            storeTimer?.Stop();
            if (q.Length == 0) LoadStore(q);
            else
            {
                storeTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
                storeTimer.Tick -= StoreTick;
                storeTimer.Tick += StoreTick;
                storeTimer.Start();
                store.Loading = true;
            }
        }
        var found = new List<Hit>();
        var shown = new List<Row>();
        // Updates first, once checked: the installed extensions with a newer version in the store.
        if (store.Updates is { } updates)
        {
            bool first = true;
            foreach (var (name, u) in updates.OrderBy(u => u.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (u.State != ExtensionStore.UpdateState.Available || u.Listing is not { } listing) continue;
                if (q.Length > 0 && !Matches(listing, q)) continue;
                found.Add(new Hit(Kind.Command, listing.Title, "Update available", "store:" + name));
                shown.Add(StoreRow(listing, "Update", first ? "Updates" : null));
                first = false;
            }
        }
        bool firstResult = true;
        foreach (var ext in store.Results)
        {
            if (found.Any(h => h.Action == "store:" + ext.Name)) continue;
            found.Add(new Hit(Kind.Command, ext.Title, ext.Description, "store:" + ext.Name));
            shown.Add(StoreRow(ext, ExtensionStore.InstalledTag(ext) ?? $"{StoreExtension.Count(ext.Downloads)} installs", firstResult ? (store.Query is { Length: > 0 } ? "Results" : "Popular") : null));
            firstResult = false;
        }
        if (shown.Count == 0)
        {
            var text = ExtensionStore.Current == null ? ExtensionStore.Offline
                : store.Error ?? (store.Loading ? "Loading the store…" : q.Length > 0 ? $"No extension in the store matches “{q}”" : "The store listed nothing");
            shown.Add(new Row { Title = text, Glyph = store.Error != null ? "" : GlyphSearch });
            found.Add(new Hit(Kind.Command, text, "", "store:"));
        }
        hits = found;
        rows = shown;
    }

    private static bool Matches(StoreExtension e, string q) =>
        q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => e.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || e.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || e.Description.Contains(w, StringComparison.OrdinalIgnoreCase));

    private void StoreTick(object? sender, EventArgs e)
    {
        storeTimer?.Stop();
        LoadStore(store.Asked ?? "");
    }

    private void LoadStore(string query)
    {
        if (ExtensionStore.Current == null) { store.Error = null; store.Loading = false; return; }
        int gen = ++store.Generation;
        store.Loading = true;
        Task.Run(() =>
        {
            List<StoreExtension>? found = null;
            string? problem = null;
            try { found = ExtensionStore.List(query); }
            catch (Exception e) when (e is StoreException or System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { problem = e is TaskCanceledException ? "The store didn't answer in time" : e.Message; }
            Dispatcher.BeginInvoke(() =>
            {
                if (gen != store.Generation) return;
                store.Loading = false;
                store.Error = problem;
                if (found != null) { store.Results = found; store.Query = query; store.LoadedAt = DateTime.UtcNow; }
                if (Mode == Mode.Store) Refresh(keepSelection: true);
            });
        });
    }

    private Row StoreRow(StoreExtension ext, string accessory, string? section)
    {
        ExtensionIcons.Plan? plan = null;
        if (ext.IconUrl is { } url && !storeIcons.TryGetValue(url, out plan))
        {
            if (storeIcons.Count > 200) storeIcons.Clear();
            storeIcons[url] = plan = ExtensionIcons.For(JsonValue.Create(url), StoreIconOwner, IconPixels(), Dispatcher);
        }
        var row = new Row { Title = ext.Title, Subtitle = ext.Description, Accessory = accessory, Section = section, Glyph = "", LazyIcon = plan?.Lazy };
        if (plan?.Image != null) row.Icon = plan.Image;
        return row;
    }

    private StoreExtension? SelectedStoreExtension()
    {
        if (SelectedHit?.Action is not { Length: > 6 } action || !action.StartsWith("store:", StringComparison.Ordinal)) return null;
        var name = action[6..];
        return store.Updates?.GetValueOrDefault(name).Listing is { } update ? update : store.Results.FirstOrDefault(e => e.Name == name);
    }

    private List<PaletteAction> StoreActions()
    {
        var list = new List<PaletteAction>();
        if (SelectedStoreExtension() is { } ext)
        {
            var tag = store.Updates?.GetValueOrDefault(ext.Name).State == ExtensionStore.UpdateState.Available ? "Update" : ExtensionStore.InstalledTag(ext);
            var (title, install) = tag switch { "Installed" => ("Show in Store Window", false), "Update" => ("Update…", true), _ => ("Install…", true) };
            list.Add(new(title, "↵", () => OpenStoreWindow(ext.Name, install)));
            if (ext.StoreUrl is { } page) list.Add(new("Open Store Page", "Ctrl+↵", () => OpenStoreLink(page)));
            if (ext.SourceUrl is { } source) list.Add(new("View Source on GitHub", "", () => OpenStoreLink(source)));
        }
        list.Add(new(store.Checking ? "Checking for Updates…" : "Check Installed Extensions for Updates", "Ctrl+R", CheckStoreUpdates));
        list.Add(new("Open Store Window", "Ctrl+O", () => OpenStoreWindow(null, false)));
        return list;
    }

    private void OpenStoreWindow(string? name, bool install)
    {
        if (StoreOpenOverride is { } test) { test(name ?? "", install); return; }
        HidePalette();
        StoreWindow.Open(name ?? Query.Trim(), select: name, install: install);
    }

    private void OpenStoreLink(string url)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal)) return;
        HidePalette();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Asks the store about every installed extension (one listing call each, plus a tree call when the commit
    /// changed), off the UI thread; the ones with a newer version come first in the list.</summary>
    internal void CheckStoreUpdates()
    {
        if (store.Checking) return;
        if (ExtensionStore.Current == null) { store.Error = ExtensionStore.Offline; Refresh(keepSelection: true); return; }
        var installed = ExtensionRegistry.Installed.ToList();
        store.Checking = true;
        UpdateFooter();
        Task.Run(() =>
        {
            var results = new Dictionary<string, (ExtensionStore.UpdateState, StoreExtension?, string?)>();
            foreach (var ext in installed)
            {
                try
                {
                    var (state, listing) = ExtensionStore.CheckUpdate(ext, ExtensionRegistry.LockEntry(ext.Name));
                    results[ext.Name] = (state, listing, null);
                }
                catch (Exception e) when (e is StoreException or System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { results[ext.Name] = (ExtensionStore.UpdateState.NotInStore, null, e.Message); }
            }
            Dispatcher.BeginInvoke(() =>
            {
                store.Checking = false;
                store.Updates = results;
                if (Mode == Mode.Store) Refresh(keepSelection: false); else UpdateFooter();
            });
        });
    }

    private string StoreFooter()
    {
        if (store.Checking) return "Checking installed extensions for updates…";
        if (store.Updates is { } u)
        {
            int available = u.Values.Count(x => x.State == ExtensionStore.UpdateState.Available);
            int failed = u.Values.Count(x => x.Error != null);
            return (available == 0 ? $"All {u.Count} installed extension{(u.Count == 1 ? " is" : "s are")} up to date" : $"{available} update{(available == 1 ? "" : "s")} available")
                   + (failed > 0 ? $" · {failed} couldn't be checked" : "");
        }
        if (store.Loading) return "Loading the store…";
        return "Raycast's store · built here from source · Ctrl+R checks for updates";
    }

    // ---- Tests ----------------------------------------------------------------------------------------------------------

    internal void TestEnterStore() => Enter(Mode.Store);
    internal void TestForgetStore() { store.Results = new(); store.Query = store.Asked = null; store.Updates = null; store.Error = null; storeIcons.Clear(); }
    internal bool TestStoreIdle => !store.Loading && !store.Checking && (storeTimer == null || !storeTimer.IsEnabled);
}
