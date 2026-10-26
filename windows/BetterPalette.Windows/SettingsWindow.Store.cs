// Settings → Raycast Extensions → Store: Browse Store (the Store window, StoreWindow.cs) and Check for Updates for the
// installed extensions (Extensions/ExtensionStore.cs CheckUpdate: same commit or same source tree is up to date), the
// Mac's "Browse Store" button and "Check All for Updates" menu (macos/Sources/ExtensionsSettings.swift). Same class as
// SettingsWindow.xaml.cs; the hook in SettingsWindow.Extensions.cs is one line. Network only when you press a button.

using System.Windows;
using System.Windows.Controls;
using BetterPalette.Extensions;

namespace BetterPalette;

public partial class SettingsWindow
{
    private SettingsCard? updatesCard;
    private Dictionary<string, (ExtensionStore.UpdateState State, StoreExtension? Listing, string? Error)>? storeUpdates;
    private bool checkingUpdates;

    /// <summary>The Store group at the top of the Raycast Extensions page.</summary>
    private void AddStoreCards(StackPanel page)
    {
        page.Children.Add(MakeText("Store", "GroupHeader", new Thickness(1, 0, 0, 8)));
        var browse = new Button { Content = "Browse Store", MinWidth = 120 };
        browse.SetResourceReference(StyleProperty, "AccentButton");
        browse.Click += (_, _) => StoreWindow.Open();
        page.Children.Add(new SettingsCard
        {
            Header = "Raycast Store", Icon = "", Keywords = "store browse install raycast extensions search download",
            Description = "Find an extension, see what its source can do, then build it here from GitHub at the listed commit (every file hash-checked, no install scripts). "
                          + "Also in the palette: Extension Store.",
            Content = browse,
        });
        var check = new Button { Content = checkingUpdates ? "Checking…" : "Check for Updates", MinWidth = 140, IsEnabled = !checkingUpdates && ExtensionRegistry.Installed.Count > 0 };
        check.Click += (_, _) => CheckExtensionUpdates();
        updatesCard = new SettingsCard
        {
            Header = "Updates", Icon = "", Keywords = "update check extensions new version store",
            Description = UpdatesText(), Content = check, Body = UpdatesBody(),
        };
        page.Children.Add(updatesCard);
    }

    private string UpdatesText()
    {
        if (checkingUpdates) return "Asking the store about each installed extension…";
        if (storeUpdates is not { } u) return ExtensionRegistry.Installed.Count == 0 ? "Nothing installed yet." : "Compares each installed extension's commit and source tree with the store's.";
        int available = u.Values.Count(x => x.State == ExtensionStore.UpdateState.Available);
        int missing = u.Values.Count(x => x.State == ExtensionStore.UpdateState.NotInStore && x.Error == null);
        var failed = u.Where(x => x.Value.Error != null).Select(x => $"{x.Key}: {x.Value.Error}").ToList();
        return (available == 0 ? "Everything is up to date." : $"{available} update{(available == 1 ? "" : "s")} available.")
               + (missing > 0 ? $" {missing} not in the store." : "")
               + (failed.Count > 0 ? " Couldn't check " + string.Join("; ", failed) : "");
    }

    private FrameworkElement? UpdatesBody()
    {
        if (storeUpdates is not { } u) return null;
        var rows = u.Where(x => x.Value.State == ExtensionStore.UpdateState.Available && x.Value.Listing != null).OrderBy(x => x.Key).ToList();
        if (rows.Count == 0) return null;
        var body = new StackPanel();
        foreach (var (name, (_, listing, _)) in rows)
        {
            var update = new Button { Content = "Update…", MinWidth = 96 };
            update.Click += (_, _) => StoreWindow.Open(name, select: name, install: true);
            body.Children.Add(new Border
            {
                Style = SettingsStyle("ListRow"),
                Child = ManageRow(listing!.Title, $"{listing.Commit[..7]} · updated {listing.Updated.LocalDateTime:d MMM yyyy}", update),
            });
        }
        return body;
    }

    /// <summary>Check for Updates: off the UI thread, then the card shows what it found. `only`: just these (an extension's
    /// own page), added to what earlier checks found.</summary>
    internal void CheckExtensionUpdates(IReadOnlyList<InstalledExtension>? only = null)
    {
        if (checkingUpdates) return;
        if (ExtensionStore.Current == null) { storeUpdates = new() { ["store"] = (ExtensionStore.UpdateState.NotInStore, null, ExtensionStore.Offline) }; FillExtensionsPage(); return; }
        var installed = (only ?? ExtensionRegistry.Installed).ToList();
        var earlier = only != null ? storeUpdates : null;
        checkingUpdates = true;
        FillExtensionsPage();
        Task.Run(() =>
        {
            var results = earlier?.Where(x => x.Key != "store").ToDictionary(x => x.Key, x => x.Value) ?? new Dictionary<string, (ExtensionStore.UpdateState, StoreExtension?, string?)>();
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
                checkingUpdates = false;
                storeUpdates = results;
                if (IsLoaded || PageExtensions != null) { FillExtensionsPage(); ForgetExtensionPages(); } // an extension's page shows what was found too
            });
        });
    }

    /// <summary>Tests: the Updates card's text, and whether a check is running.</summary>
    internal (string Text, bool Checking) TestUpdates => (updatesCard?.Description?.ToString() ?? "", checkingUpdates);
}
