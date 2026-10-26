// Settings cards for the "ops" items, built in code:
//   About → Save diagnostics (Diagnostics.cs);
//   Import & Export → Scheduled export (ScheduledExport.cs);
//   AI → Other providers: the organization's, read-only (Managed.cs);
//   AI → Ollama models: installed, pull with progress, delete (OllamaLibrary.cs);
//   General → Steam and Epic games (Games.cs).

using System.Net.Http;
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

        // General → Apps: games (PaletteWindow.Games.cs).
        var games = Switch((d, on) => d.Games = on);
        games.IsChecked = Settings.Data.Games;
        InsertBefore(PageGeneral, "Screenshots", new SettingsCard
        {
            Header = "Steam and Epic games in search", Icon = "", Keywords = "games steam epic launcher play library gaming",
            Description = "Installed games from your Steam libraries and the Epic Games Launcher show in root search and start through their launcher. The libraries are read when you search and forgotten when the palette closes.",
            Content = games,
        });
    }

    // ---- AI → Ollama models (OllamaLibrary.cs) --------------------------------------------------------------------

    private CancellationTokenSource? ollamaPull;
    private string ollamaPullText = "";
    private TextBlock? ollamaStatus;
    private StackPanel? ollamaList;
    private const string OllamaReading = "Reading the installed models…";

    /// <summary>BuildAiSections' hook, after the models: the installed models with Delete, and Pull.</summary>
    private IEnumerable<SettingsCard> OllamaCards(SettingsData s)
    {
        if (!OllamaLibrary.Applies(s)) yield break;
        var baseUrl = OllamaLibrary.BaseUrl(s);
        ollamaList = new StackPanel();
        ollamaStatus = Caption(ollamaPullText.Length > 0 ? ollamaPullText : OllamaReading);
        var name = new TextBox { Width = 220, Margin = new Thickness(0, 2, 0, 6), ToolTip = "llama3.2, qwen2.5-coder:7b…" };
        var pull = Plain(ollamaPull != null ? "Cancel" : "Pull", () =>
        {
            if (ollamaPull != null) { ollamaPull.Cancel(); return; }
            _ = PullOllama(baseUrl, name.Text.Trim());
        });
        var body = Vertical(ollamaList, Caption("Pull a model by name (ollama.com/library)"), Horizontal(name, pull), ollamaStatus);
        yield return Card("Ollama models", "", $"The models in the Ollama at {baseUrl}. Pull downloads one through Ollama; Delete removes it from disk.",
            "ollama models pull download delete remove library local llama", body: body);
        _ = ListOllama(baseUrl);
    }

    private async Task ListOllama(string baseUrl)
    {
        var list = ollamaList;
        try
        {
            var models = await OllamaLibrary.ListAsync(baseUrl, CancellationToken.None);
            if (list != ollamaList || list == null) return; // rebuilt meanwhile
            list.Children.Clear();
            foreach (var m in models)
            {
                var model = m;
                list.Children.Add(Row(Vertical(new TextBlock { Text = model.Name }.Styled("Body"), Caption(model.Details)),
                    Glyph("", "Delete", () => _ = DeleteOllama(baseUrl, model.Name))));
            }
            if (models.Count == 0) list.Children.Add(Caption("No models yet. Pull one below."));
            if (ollamaPull == null && ollamaStatus?.Text == OllamaReading) ollamaStatus.Text = ""; // a pull's outcome stays
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            if (list == ollamaList && ollamaStatus != null) ollamaStatus.Text = $"Ollama doesn't answer at {baseUrl}: is it running? ({e.Message})";
        }
    }

    private async Task PullOllama(string baseUrl, string model)
    {
        if (!OllamaLibrary.IsModelName(model)) { if (ollamaStatus != null) ollamaStatus.Text = "Type a model name, such as llama3.2 or qwen2.5-coder:7b."; return; }
        ollamaPull = new CancellationTokenSource();
        var token = ollamaPull.Token;
        void Show(string text) { ollamaPullText = text; if (ollamaStatus != null) ollamaStatus.Text = text; }
        BuildAiSections(); // Pull becomes Cancel
        DateTime last = default;
        try
        {
            await OllamaLibrary.PullAsync(baseUrl, model, p =>
            {
                // At most ten redraws a second; the stream sends many more lines.
                if (p.Status != "success" && DateTime.UtcNow - last < TimeSpan.FromMilliseconds(100)) return;
                last = DateTime.UtcNow;
                Dispatcher.BeginInvoke(() => Show($"{model}: {p.Text}"));
            }, token);
            Show($"✓ Pulled {model}.");
        }
        catch (OperationCanceledException) { Show($"Stopped pulling {model}."); }
        catch (Exception e) when (e is HttpRequestException or IOException) { Show($"⚠ Couldn't pull {model}: {e.Message}"); }
        finally
        {
            ollamaPull = null;
            var text = ollamaPullText;
            BuildAiSections();
            ollamaPullText = "";
            if (ollamaStatus != null) ollamaStatus.Text = text;
        }
    }

    private async Task DeleteOllama(string baseUrl, string model)
    {
        if (!Settings.IsTestRun && MessageBox.Show(this, $"Delete {model} from Ollama? It's removed from disk; pull it again to get it back.", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try
        {
            await OllamaLibrary.DeleteAsync(baseUrl, model, CancellationToken.None);
            await ListOllama(baseUrl);
            if (ollamaStatus != null) ollamaStatus.Text = $"Deleted {model}.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            if (ollamaStatus != null) ollamaStatus.Text = $"⚠ Couldn't delete {model}: {e.Message}";
        }
    }

    internal Task TestPullOllama(string baseUrl, string model) => PullOllama(baseUrl, model);
    internal Task TestDeleteOllama(string baseUrl, string model) => DeleteOllama(baseUrl, model);
    internal Task TestListOllama(string baseUrl) => ListOllama(baseUrl);
    internal string TestOllamaStatus => ollamaStatus?.Text ?? "";
    internal List<string> TestOllamaRows => ollamaList?.Children.OfType<FrameworkElement>().Select(Texts).Where(t => t.Length > 0).ToList() ?? new();

    private static string Texts(DependencyObject d)
    {
        if (d is TextBlock t) return t.Text;
        var parts = new List<string>();
        foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) if (Texts(child) is { Length: > 0 } s) parts.Add(s);
        return string.Join(" | ", parts);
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
        scheduleStatus = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed }.Styled("Caption");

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
        Task.Run(() => ScheduledExport.Status(s, DateTime.Now)).ContinueWith(t => { scheduleStatus.Text = t.Result; scheduleStatus.Visibility = t.Result.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }, TaskScheduler.FromCurrentSynchronizationContext());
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
