// Settings → General → Run (built in code, before "Apps"): Win+R's history on or off, BetterPalette's run history
// (Clear), and custom run commands (name, command line, shell, keep the window open, alias), each a root entry.
// RunCommandDialog is the add / edit dialog, in QuicklinkDialog's style.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Native;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel? runGroup, runList;
    private CheckBox? runMruBox;
    private SettingsCard? runHistoryCard;

    /// <summary>Once, from the constructor.</summary>
    private void BuildRunCards()
    {
        runMruBox = Switch((d, on) => d.RunReadMru = on);
        var clear = new Button { Content = "Clear", MinWidth = 80 };
        clear.Click += (_, _) => { RunHistory.Clear(); RefreshRun(); };
        runHistoryCard = new SettingsCard { Header = "Run history", Icon = "", Keywords = "run history clear forget commands win+r", Content = clear };
        var add = new Button { Content = "Add…", MinWidth = 96 };
        add.Click += (_, _) => EditRunCommand(null);
        runList = new StackPanel();
        runGroup = new StackPanel
        {
            Children =
            {
                Header("Run"),
                new SettingsCard
                {
                    Header = "Suggest Win+R's history", Icon = "", Keywords = "run win+r history runmru dialog suggest",
                    Description = "The Run mode (\"run\", or \">\" typed first) also lists what you ran from Win+R. Read only: BetterPalette never writes Win+R's list.",
                    Content = runMruBox,
                },
                runHistoryCard,
                new SettingsCard
                {
                    Header = "Run commands", Icon = "", Keywords = "run commands custom command line shell cmd alias keep window open",
                    Description = "A command line with a name, in root search like any command (with an alias, and a hotkey from Commands & Hotkeys). Ctrl+Shift+↵ runs it as administrator.",
                    Content = add,
                    Body = runList,
                },
            },
        };
        InsertBefore(PageGeneral, "Apps", runGroup);
        RefreshRun();
        Settings.Changed += OnSettingsChangedRun;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedRun;
    }

    private void OnSettingsChangedRun(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshRun);

    private void RefreshRun()
    {
        if (runList == null) return;
        var s = Settings.Data;
        bool was = loading;
        loading = true;
        runMruBox!.IsChecked = s.RunReadMru;
        loading = was;
        int n = RunHistory.Items.Count;
        runHistoryCard!.Description = n == 0 ? "Nothing run from BetterPalette yet." : $"The last {n} command line{(n == 1 ? "" : "s")} you ran from BetterPalette (at most {RunHistory.Cap}), kept on this PC only.";
        runList.Children.Clear();
        foreach (var c in s.RunCommands)
        {
            var id = c.Id;
            var alias = s.Aliases.GetValueOrDefault(c.Action);
            var edit = IconButton("", "Edit", () => EditRunCommand(Settings.Data.RunCommands.FirstOrDefault(x => x.Id == id)));
            var remove = IconButton("", "Remove", () => Change(d => { d.RunCommands.RemoveAll(x => x.Id == id); d.Aliases.Remove(c.Action); }));
            runList.Children.Add(Phase5Row(c.Name, (string.IsNullOrEmpty(alias) ? "" : alias + "  ·  ") + RunTargets.Subtitle(c)[6..] + (c.KeepOpen ? "  ·  stays open" : ""), remove, edit));
        }
    }

    private void EditRunCommand(RunCommand? existing)
    {
        var c = existing?.Clone() ?? new RunCommand();
        var alias = Settings.Data.Aliases.GetValueOrDefault(c.Action) ?? "";
        if (!RunCommandDialog.Edit(this, c, ref alias, existing == null)) return;
        Change(d =>
        {
            int at = d.RunCommands.FindIndex(x => x.Id == c.Id);
            if (at >= 0) d.RunCommands[at] = c; else d.RunCommands.Add(c);
            if (alias.Length > 0) d.Aliases[c.Action] = alias; else d.Aliases.Remove(c.Action);
        });
    }

    /// <summary>For the self-test: the rows as listed ("Name | caption").</summary>
    internal List<string> RunRows()
    {
        RefreshRun();
        return runList!.Children.OfType<Border>().Select(b =>
        {
            var texts = ((DockPanel)b.Child).Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().Select(t => t.Text);
            return string.Join(" | ", texts);
        }).ToList();
    }

    /// <summary>--snapshot-settings: the Run group with a sample command, at full height (settings-run.png).</summary>
    private void SnapshotRun(string dir)
    {
        if (runGroup == null) return;
        var next = Settings.Data.Clone();
        var sample = new RunCommand { Name = "Flush DNS", Command = "ipconfig /flushdns", Shell = "cmd", KeepOpen = true };
        next.RunCommands = new() { sample, new RunCommand { Name = "Startup folder", Command = "shell:startup" } };
        next.Aliases[sample.Action] = "dns";
        Settings.Update(next);
        RefreshRun();
        ShowPage("General");
        UpdateLayout();
        SnapshotPanel(runGroup, Path.Combine(dir, "settings-run.png"));
    }

    private void SnapshotPanel(FrameworkElement panel, string file)
    {
        double w = panel.ActualWidth, h = panel.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(panel), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}

/// <summary>Add / edit a custom run command.</summary>
internal static class RunCommandDialog
{
    private static readonly (string Id, string Label)[] Shells = { ("", "None (as Win+R runs it)"), ("cmd", "Command Prompt (cmd)"), ("powershell", "Windows PowerShell"), ("pwsh", "PowerShell 7 (pwsh)") };

    public static bool Edit(Window owner, RunCommand c, ref string alias, bool isNew)
    {
        var name = new TextBox { Text = c.Name };
        var command = new TextBox { Text = c.Command, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        var shell = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, label) in Shells) shell.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        shell.SelectedItem = shell.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == c.Shell) ?? shell.Items[0];
        var keepOpen = new CheckBox { Content = "Keep the window open when it ends", IsChecked = c.KeepOpen };
        var aliasBox = new TextBox { Text = alias, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        var save = new Button { Content = "Save", MinWidth = 100, IsDefault = true };
        save.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };

        var form = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        var title = new TextBlock { Text = isNew ? "Add run command" : "Edit run command", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        form.Children.Add(title);
        form.Children.Add(Field("Name", name, null));
        form.Children.Add(Field("Command line", command, "As in Win+R: a program and its arguments, %VARIABLES%, shell:startup, a .msc or .cpl. With a shell, any line it understands (pipes, &&, $env:X)."));
        form.Children.Add(Field("Shell", shell, null));
        form.Children.Add(Field("", keepOpen, "With a shell: cmd /k or -NoExit, so you can read the output."));
        form.Children.Add(Field("Alias", aliasBox, "Typing it in root search puts this command first. Optional."));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 12, 24, 20) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var footer = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        footer.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(form);

        var window = new Window
        {
            Title = title.Text, Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = owner.FontFamily, FontSize = 14,
            Content = root, ThemeMode = ThemeMode.System,
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        window.SetResourceReference(Window.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        window.SourceInitialized += (_, _) => Dwm.ApplyMica(new WindowInteropHelper(window).Handle, Dwm.AppsUseDarkTheme());
        void UpdateSave() => save.IsEnabled = name.Text.Trim().Length > 0 && command.Text.Trim().Length > 0;
        name.TextChanged += (_, _) => UpdateSave();
        command.TextChanged += (_, _) => UpdateSave();
        UpdateSave();
        save.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { name.Focus(); Keyboard.Focus(name); };
        if (window.ShowDialog() != true) return false;
        c.Name = name.Text.Trim();
        c.Command = command.Text.Trim();
        c.Shell = (shell.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        c.KeepOpen = keepOpen.IsChecked == true;
        alias = aliasBox.Text.Trim().ToLowerInvariant();
        return true;
    }

    private static FrameworkElement Field(string label, FrameworkElement input, string? hint)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        if (label.Length > 0)
        {
            var header = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) };
            header.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            panel.Children.Add(header);
        }
        panel.Children.Add(input);
        if (hint != null)
        {
            var caption = new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            panel.Children.Add(caption);
        }
        return panel;
    }
}
