// Settings cards for the "ops" items, built in code:
//   About → Save diagnostics (Diagnostics.cs);
//   Import & Export → Scheduled export (ScheduledExport.cs).

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private SettingsCard diagnosticsCard = null!;

    private const string DiagnosticsHint = "A .zip for troubleshooting, saved where you choose: version, Windows, your settings without secrets, recent logs, the last self-test and the keyboard hooks' state. Nothing is sent anywhere.";

    /// <summary>Once, from the constructor.</summary>
    private void BuildOpsCards()
    {
        diagnosticsCard = new SettingsCard
        {
            Header = "Diagnostics", Icon = "", Keywords = "diagnostics feedback bug report logs troubleshoot support zip debug hooks",
            Description = DiagnosticsHint,
            Content = MakeButton("Save diagnostics…", SaveDiagnostics),
        };
        var folder = PageAbout.Children.IndexOf(SettingsFolderCard);
        PageAbout.Children.Insert(folder >= 0 ? folder : PageAbout.Children.Count, diagnosticsCard);

        BuildScheduledExportCard();
    }

    // ---- AI → Other providers: one the organization supplies (Managed.cs, AIProviders) -----------------------------

    /// <summary>Read-only: its name, kind, address and models, and where its key comes from. Without a key from the
    /// policy, the person can still save their own for it (kept under the provider's stable id).</summary>
    private UIElement ManagedProviderRow(AiProviderConfig p, ManagedPolicy policy)
    {
        var keyName = p.KeyName;
        var status = Caption(policy.AiKey != null ? "Your organization supplies the key." : SecretStore.Has(keyName) ? "A key is saved (sealed with DPAPI)." : AiProviders.NeedsKey(p.Provider) ? "No key saved yet." : "No key needed.");
        var fields = Vertical(
            new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold }.Styled("Body"),
            Caption($"{AiProviders.Label(p.Provider)} · {(p.BaseUrl.Length > 0 ? p.BaseUrl : AiProviders.DefaultBaseUrl(p.Provider))}"),
            Caption("Models: " + (p.Models.Count > 0 ? string.Join(", ", p.Models) : AiProviders.DefaultModel(p.Provider))),
            Caption(ManagedPolicy.Note + ": it can't be changed or removed here."));
        UIElement keyRow;
        if (policy.AiKey == null)
        {
            var key = new PasswordBox { Width = 220, Margin = new Thickness(0, 2, 0, 6) };
            keyRow = Horizontal(key,
                Plain("Save", () => { if (key.Password.Trim().Length == 0) return; SecretStore.Set(keyName, key.Password.Trim()); key.Clear(); status.Text = "A key is saved (sealed with DPAPI)."; }),
                Plain("Remove", () => { SecretStore.Set(keyName, null); key.Clear(); status.Text = "No key saved."; }),
                CheckButton(() => AiModels.Reference(p, p.Models.FirstOrDefault() ?? ""), text => status.Text = text));
        }
        else keyRow = Horizontal(CheckButton(() => AiModels.Reference(p, p.Models.FirstOrDefault() ?? ""), text => status.Text = text));
        fields.Children.Add(keyRow);
        fields.Children.Add(status);
        return fields;
    }

    // ---- Import & Export → Scheduled export (ScheduledExport.cs) ----------------------------------------------

    private SettingsCard scheduleCard = null!;
    private ComboBox scheduleEvery = null!, scheduleKeep = null!;
    private TextBlock scheduleFolder = null!, scheduleStatus = null!;

    private void BuildScheduledExportCard()
    {
        scheduleEvery = new ComboBox { Width = 150 };
        foreach (var (id, label) in new[] { ("off", "Off"), ("daily", "Every day"), ("weekly", "Every week") }) scheduleEvery.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        scheduleEvery.SelectionChanged += (_, _) => { if (scheduleEvery.SelectedItem is ComboBoxItem item) Change(d => d.ScheduledExport.Every = (string)item.Tag); };
        scheduleKeep = new ComboBox { Width = 90 };
        foreach (var n in new[] { 3, 5, 7, 10, 14, 30, 52 }) scheduleKeep.Items.Add(new ComboBoxItem { Content = n.ToString(System.Globalization.CultureInfo.CurrentCulture), Tag = n });
        scheduleKeep.SelectionChanged += (_, _) => { if (scheduleKeep.SelectedItem is ComboBoxItem item) Change(d => d.ScheduledExport.Keep = (int)item.Tag); };
        scheduleFolder = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Body");
        scheduleStatus = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }.Styled("Caption");

        var folderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var buttons = HStack(MakeButton("Change…", ChangeExportFolder), MakeButton("Open", () => OpenFolder(ScheduledExport.FolderOf(Settings.Data.ScheduledExport))), MakeButton("Export now", ExportNow));
        DockPanel.SetDock(buttons, Dock.Right);
        folderRow.Children.Add(buttons);
        folderRow.Children.Add(scheduleFolder);
        var keepRow = HStack(new TextBlock { Text = "Keep the newest", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }.Styled("Body"), scheduleKeep);
        scheduleCard = new SettingsCard
        {
            Header = "Scheduled export", Icon = "", Keywords = "scheduled export backup daily weekly automatic folder keep settings snippets",
            Description = "Your settings and snippets as one file (as Settings… above writes them: no secrets), every day or every week, while BetterPalette runs. Older ones go to the Recycle Bin.",
            Content = scheduleEvery,
            Body = new StackPanel { Children = { folderRow, keepRow, scheduleStatus } },
        };
        int at = PageImport.Children.IndexOf(exportCard);
        PageImport.Children.Insert(at >= 0 ? at + 1 : PageImport.Children.Count, scheduleCard);
        ScheduledExport.Ran += RefreshSchedule;
        Closed += (_, _) => ScheduledExport.Ran -= RefreshSchedule;
        Settings.Changed += OnScheduleChanged;
        Closed += (_, _) => Settings.Changed -= OnScheduleChanged;
        RefreshSchedule();
    }

    private void OnScheduleChanged(SettingsData old, SettingsData now)
    {
        if (System.Text.Json.JsonSerializer.Serialize(old.ScheduledExport) != System.Text.Json.JsonSerializer.Serialize(now.ScheduledExport)) Dispatcher.BeginInvoke(RefreshSchedule);
    }

    private void RefreshSchedule()
    {
        var s = Settings.Data.ScheduledExport.Clone();
        bool was = loading;
        loading = true;
        scheduleEvery.SelectedItem = scheduleEvery.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.Every) ?? scheduleEvery.Items[0];
        scheduleKeep.SelectedItem = scheduleKeep.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs((int)i.Tag - s.Keep)).First();
        loading = was;
        scheduleFolder.Text = ScheduledExport.FolderOf(s);
        // The status reads the folder (maybe a share): off the UI thread.
        Task.Run(() => ScheduledExport.Status(s, DateTime.Now)).ContinueWith(t => scheduleStatus.Text = t.Result, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ChangeExportFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for scheduled exports", InitialDirectory = ScheduledExport.FolderOf(Settings.Data.ScheduledExport) };
        if (dialog.ShowDialog(this) != true) return;
        Change(d => d.ScheduledExport.Folder = dialog.FolderName);
    }

    /// <summary>"Export now": one more file in the folder, pruned as the schedule would.</summary>
    private void ExportNow()
    {
        var settings = Settings.Data;
        var schedule = settings.ScheduledExport.Clone();
        var snippets = SnippetStore.Shared.All.ToList();
        Task.Run(() => ScheduledExport.Run(settings, snippets, schedule, DateTime.Now)).ContinueWith(_ => RefreshSchedule(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async void SaveDiagnostics()
    {
        var result = await Diagnostics.SaveAsync(this);
        if (result == null) return;
        diagnosticsCard.Description = result.StartsWith('⚠') ? $"{result} {DiagnosticsHint}" : $"✓ Saved {System.IO.Path.GetFileName(result)}. {DiagnosticsHint}";
    }
}
