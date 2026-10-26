// Settings cards for ROADMAP 5.8, 5.15 and 5.21, built in code so the XAML stays as it was:
//   Clipboard History – "Unlimited" in Keep items for, what ↵ does on an item, text in images (when idle / off);
//   Import            – Export (snippets, quicklinks, settings without secrets) and what "Import a File…" also reads;
//   Keywords & Aliases – more script-command folders.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    /// <summary>The "Unlimited" choice's tag: far above every number of days, so the nearest-value pick never lands on it
    /// by accident and a managed cap disables it like any longer choice.</summary>
    internal const double UnlimitedTag = 100000;

    private ComboBox primaryActionBox = null!;
    private ComboBox clipboardOcrBox = null!;
    private SettingsCard scriptFoldersCard = null!;
    private StackPanel scriptFoldersList = null!;

    /// <summary>Called after Load and Wire, before the managed locks (they disable what a policy forbids, "Unlimited" included).</summary>
    private void BuildExtras()
    {
        loading = true;
        BuildClipboardExtras();
        BuildExchangeCards();
        BuildScriptFolders();
        loading = false;
    }

    // ---- Clipboard History ------------------------------------------------------------------------------------

    private void BuildClipboardExtras()
    {
        var s = Settings.Data;
        RetentionBox.Items.Add(new ComboBoxItem { Content = "Unlimited", Tag = UnlimitedTag.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (s.ClipboardKeepForever) RetentionBox.SelectedIndex = RetentionBox.Items.Count - 1;
        if (CardOf(RetentionBox) is { } keep) keep.Description = "Older unpinned items are deleted, at most 1,000 kept; Unlimited never deletes by age.";

        primaryActionBox = Choice(190, (SettingsData.PrimaryPaste, "Paste"), (SettingsData.PrimaryCopy, "Copy"));
        Pick(primaryActionBox, s.ClipboardPrimaryAction);
        primaryActionBox.SelectionChanged += (_, _) => Change(d => d.ClipboardPrimaryAction = (string)((ComboBoxItem)primaryActionBox.SelectedItem).Tag);
        var primary = new SettingsCard
        {
            Header = "Primary action", Icon = "", Keywords = "enter return paste copy primary action default clipboard",
            Description = "What ↵ does on an item, formatting kept; Ctrl+↵ does the other, Shift+↵ pastes plain text.",
            Content = primaryActionBox,
        };

        clipboardOcrBox = Choice(190, (SettingsData.OcrIdle, "When idle"), (SettingsData.OcrOff, "Off"));
        Pick(clipboardOcrBox, s.ClipboardOcr);
        clipboardOcrBox.SelectionChanged += (_, _) =>
        {
            Change(d => d.ClipboardOcr = (string)((ComboBoxItem)clipboardOcrBox.SelectedItem).Tag);
            ClipboardHistory.Shared.RecognizeWhenIdle(); // images copied while it was off
        };
        var ocr = new SettingsCard
        {
            Header = "Text in images", Icon = "", Keywords = "ocr text recognition images screenshots search read",
            Description = "Reads the text in copied images on this PC, so you can search for a screenshot by what it says. Off: only when you ask (Copy Text (OCR)).",
            Content = clipboardOcrBox,
        };

        int at = CardOf(RetentionBox) is { } card ? PageClipboard.Children.IndexOf(card) + 1 : PageClipboard.Children.Count;
        PageClipboard.Children.Insert(at, ocr);
        PageClipboard.Children.Insert(at, primary);
    }

    /// <summary>The retention box's choice: a number of days, or "Unlimited" (clipboardKeepForever; the days stay as they were,
    /// for the Mac, which doesn't know the key yet).</summary>
    internal static void SetRetention(SettingsData s, double tag)
    {
        if (tag >= UnlimitedTag) { s.ClipboardKeepForever = true; return; }
        s.ClipboardKeepForever = false;
        s.ClipboardRetentionDays = (int)tag;
    }

    private static ComboBox Choice(double width, params (string Tag, string Label)[] items)
    {
        var box = new ComboBox { Width = width };
        foreach (var (tag, label) in items) box.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
        return box;
    }

    /// <summary>Two to five short choices side by side, where the Mac has a segmented picker (Size). `name` is what a screen
    /// reader announces, the row's label.</summary>
    internal static SegmentedControl Segmented(string name, params (string Tag, string Label)[] items)
    {
        var box = new SegmentedControl();
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        foreach (var (tag, label) in items) box.Items.Add(new SegmentedItem { Content = label, Tag = tag });
        return box;
    }

    // ---- Script folders (5.21)-----------------------------------------------------------------------------

    private void BuildScriptFolders()
    {
        scriptFoldersList = new StackPanel();
        scriptFoldersCard = new SettingsCard
        {
            Header = "More script folders", Icon = "", Keywords = "script scripts folders directories several raycast",
            Description = "Scripts in these folders become commands too. New and changed scripts show up on their own.",
            Content = MakeButton("Add folder…", AddScriptFolder),
            Body = scriptFoldersList,
        };
        int at = PageKeywords.Children.IndexOf(scriptsCard);
        PageKeywords.Children.Insert(at < 0 ? PageKeywords.Children.Count : at + 1, scriptFoldersCard);
        ShowScriptFolders();
    }

    private void AddScriptFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Another folder with script commands" };
        if (dialog.ShowDialog(this) != true) return;
        var folder = dialog.FolderName;
        Change(s => { if (!ScriptCommands.DirectoriesFor(s).Contains(folder, StringComparer.OrdinalIgnoreCase)) s.ScriptsDirectories.Add(folder); });
        ShowScriptFolders();
    }

    private void ShowScriptFolders()
    {
        scriptFoldersList.Children.Clear();
        foreach (var folder in Settings.Data.ScriptsDirectories)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = MakeButton("Remove", () => { Change(s => s.ScriptsDirectories.RemoveAll(f => f == folder)); ShowScriptFolders(); });
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = folder, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Body"));
            scriptFoldersList.Children.Add(row);
        }
        scriptFoldersCard.Body = Settings.Data.ScriptsDirectories.Count > 0 ? scriptFoldersList : null;
    }

    // ---- Export and import (5.15) -------------------------------------------------------------------------------

    private void BuildExchangeCards()
    {
        Exchange.Catalog = catalog; // Raycast aliases and hotkeys are matched to this PC's commands and apps
        var result = new SettingsCard
        {
            Header = "Export", Icon = "", Keywords = "export backup save json snippets quicklinks settings file share",
            Description = Exchange.ExportHint,
            Content = HStack(
                MakeButton("Snippets…", () => Export(Exchange.Kind.Snippets)),
                MakeButton("Quicklinks…", () => Export(Exchange.Kind.Quicklinks)),
                MakeButton("Settings…", () => Export(Exchange.Kind.Settings))),
        };
        exportCard = result;
        PageImport.Children.Add(new TextBlock { Text = "Export" }.Styled("GroupHeader"));
        PageImport.Children.Add(result);
    }

    private SettingsCard exportCard = null!;

    private void Export(Exchange.Kind kind)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export from BetterPalette", Filter = "JSON (*.json)|*.json", AddExtension = true, DefaultExt = ".json",
            FileName = Exchange.DefaultFileName(kind, DateTime.Now),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Exchange.Export(kind, Settings.Data, SnippetStore.Shared.All));
            exportCard.Description = $"✓ Saved {Path.GetFileName(dialog.FileName)}. {Exchange.ExportHint}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            exportCard.Description = $"⚠ Couldn't save: {e.Message}";
        }
    }
}
