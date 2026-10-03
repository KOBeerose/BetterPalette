// The first-run welcome tour (the Mac's Onboarding.swift, redrawn for Windows 11 rather than copied): a Mica window on
// WPF's Fluent theme, laid out like Windows' own setup pages: a large title, one task per page, cards in the Settings
// style, page pips and Back / Next at the bottom.
//   1. Welcome: what BetterPalette is, three highlight cards.
//   2. Your shortcut: the hotkey as keycaps, a few presets or your own, launch at login.
//   3. AI: Off, Ollama (local), OpenAI-compatible or Anthropic, as a managed policy allows.
//   4. Bring your stuff: the import cards (Import.cs).
//   5. Ready: the hotkey glowing in the accent colour. Pressing it finishes the tour and opens the palette (the Mac's
//      glowing keyboard).
// Shown once (onboardingDone), never in a test run or with BP_HOME; "Welcome Tour" in the tray, root search and
// Settings → About opens it again. `--snapshot-onboarding <dir>` renders every page off-screen.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class OnboardingWindow : Window
{
    public const int Steps = 5;
    public static readonly string[] HotkeyPresets = { "Ctrl+Space", "Alt+Space", "Ctrl+Shift+Space", "Ctrl+Alt+Space" };

    private readonly ContentControl body = new() { Focusable = false };
    private readonly StackPanel pips = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button back = new() { Content = "Back", MinWidth = 100 };
    private readonly Button next = new() { Content = "Next", MinWidth = 140, IsDefault = true };
    private bool finished;

    public int Step { get; private set; }
    /// <summary>Releases the global hotkeys while a new one is being recorded (as Settings does).</summary>
    public Action<bool>? SuspendHotkeys { get; set; }
    /// <summary>The tour ended with "Start using BetterPalette" or the hotkey: the app opens the palette.</summary>
    public event Action? Finished;

    /// <summary>Whether the tour should open by itself: the first run of a real (not test, not BP_HOME) instance.</summary>
    public static bool ShouldShow(SettingsData s) =>
        !s.OnboardingDone && !Settings.IsTestRun && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BP_HOME"));

    public OnboardingWindow()
    {
        Title = "Welcome to BetterPalette";
        Width = 860;
        Height = 640;
        MinWidth = 720;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        ThemeMode = ThemeMode.System;
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/BetterPalette.ico"));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (Dwm.ApplyMica(hwnd, Dwm.AppsUseDarkTheme()))
            {
                Background = Brushes.Transparent;
                if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
            }
        };

        back.Click += (_, _) => ShowStep(Step - 1);
        next.Click += (_, _) => { if (Step < Steps - 1) ShowStep(Step + 1); else Finish(); };
        next.SetResourceReference(StyleProperty, "AccentButton");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        back.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(back);
        buttons.Children.Add(next);
        var bar = new DockPanel { Margin = new Thickness(32, 16, 32, 16), LastChildFill = false };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(pips);
        var footer = new Border { Child = bar, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        footer.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        body.Margin = new Thickness(56, 44, 56, 24); // the Fluent ScrollViewer template ignores Padding
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(scroll);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox) { Close(); e.Handled = true; }
        };
        Closed += (_, _) => { MarkDone(); SuspendHotkeys?.Invoke(false); };
        ShowStep(0);
    }

    // ---- Steps ----------------------------------------------------------------------------------------------

    public void ShowStep(int index)
    {
        Step = Math.Clamp(index, 0, Steps - 1);
        body.Content = Step switch
        {
            0 => Welcome(),
            1 => HotkeyPage(),
            2 => AiPage(),
            3 => ImportPage(),
            _ => ReadyPage(),
        };
        back.Visibility = Step > 0 && Step < Steps - 1 ? Visibility.Visible : Visibility.Collapsed;
        next.Content = Step == 0 ? "Get started" : Step < Steps - 1 ? "Next" : "Start using BetterPalette";
        pips.Children.Clear();
        for (int i = 0; i < Steps; i++)
        {
            var pip = new Border { Height = 6, Width = i == Step ? 20 : 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
            pip.SetResourceReference(Border.BackgroundProperty, i == Step ? "AccentFillColorDefaultBrush" : "ControlStrongFillColorDisabledBrush");
            pips.Children.Add(pip);
        }
    }

    private static TextBlock Text(string text, string style, double? size = null, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0) };
        t.SetResourceReference(StyleProperty, style);
        if (size is { } s) t.FontSize = s;
        return t;
    }

    private static StackPanel Header(string title, string subtitle)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 28) };
        var t = Text(title, "PageTitle", 32, new Thickness(0, 0, 0, 6));
        panel.Children.Add(t);
        panel.Children.Add(Text(subtitle, "Caption", 15));
        return panel;
    }

    private UIElement Welcome()
    {
        var page = new StackPanel();
        // The .ico's largest frame (a BitmapImage would take the first, 16 px, and blur it up).
        var frames = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/BetterPalette.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        var icon = new Image { Source = frames.OrderByDescending(f => f.PixelWidth).First(), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 20) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        page.Children.Add(icon);
        page.Children.Add(Header("Welcome to BetterPalette", "A fast, private launcher for apps, files, settings, your clipboard, snippets, scripts, !bangs, maths and AI. One shortcut away, from anywhere."));
        var grid = new UniformGrid { Columns = 3 };
        grid.Children.Add(Highlight("", "Everything, one keystroke", "Apps, Windows Settings, files, clipboard history, snippets, 13,000 offline !bangs, units and currencies."));
        grid.Children.Add(Highlight("", "Private by design", "No telemetry and no updater. Clipboard history is encrypted for your account. Icons come only from the site itself."));
        grid.Children.Add(Highlight("", "Yours to shape", "Quicklinks, snippets that expand as you type, Raycast-style script commands, and AI with the provider you choose."));
        page.Children.Add(grid);
        return page;
    }

    /// <summary>A Fluent card: an accent glyph, a title and a line or two.</summary>
    private static Border Highlight(string glyph, string title, string detail)
    {
        var stack = new StackPanel();
        var g = new TextBlock { Text = glyph, FontSize = 24, Margin = new Thickness(0, 0, 0, 12) };
        g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        g.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        stack.Children.Add(g);
        var t = Text(title, "Body", 15, new Thickness(0, 0, 0, 6));
        t.FontWeight = FontWeights.SemiBold;
        stack.Children.Add(t);
        stack.Children.Add(Text(detail, "Caption", 13));
        var card = new Border { Child = stack, Padding = new Thickness(18), Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), MinHeight = 170 };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    /// <summary>The shortcut as keycaps: "Ctrl+Space" → [Ctrl] [Space]. Accent-filled when `lit` (the last page), with a slow glow.</summary>
    internal static StackPanel Keycaps(string hotkey, double size, bool lit)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var part in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var label = new TextBlock { Text = part, FontSize = size * 0.34, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, lit ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush");
            var cap = new Border
            {
                Child = label, Height = size, MinWidth = part.Equals("Space", StringComparison.OrdinalIgnoreCase) ? size * 3.2 : size,
                Padding = new Thickness(size * 0.3, 0, size * 0.3, 0), Margin = new Thickness(0, 0, size * 0.16, 0),
                CornerRadius = new CornerRadius(size * 0.16), BorderThickness = new Thickness(1, 1, 1, Math.Max(2, size * 0.06)),
            };
            cap.SetResourceReference(Border.BackgroundProperty, lit ? "AccentFillColorDefaultBrush" : "ControlFillColorDefaultBrush");
            cap.SetResourceReference(Border.BorderBrushProperty, lit ? "AccentFillColorSecondaryBrush" : "ControlStrongStrokeColorDefaultBrush");
            if (lit)
            {
                var glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = size * 0.5, Opacity = 0.35, Color = SystemParameters.WindowGlassColor };
                glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.25, 0.8, TimeSpan.FromSeconds(1.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                cap.Effect = glow;
            }
            row.Children.Add(cap);
        }
        return row;
    }

    private UIElement HotkeyPage()
    {
        var page = new StackPanel();
        page.Children.Add(Header("Your shortcut", "The one key combination you'll press all day. Press it twice to jump straight to Clipboard History."));
        var caps = new ContentControl { Content = Keycaps(Settings.Data.Hotkey, 64, lit: false), Margin = new Thickness(0, 0, 0, 28), Focusable = false };
        page.Children.Add(caps);

        var presets = new WrapPanel();
        foreach (var preset in HotkeyPresets)
        {
            var b = new ToggleButton { Content = preset, MinWidth = 120, Margin = new Thickness(0, 0, 8, 8), IsChecked = Settings.Data.Hotkey == preset };
            b.Click += (_, _) => SetHotkey(preset);
            presets.Children.Add(b);
        }
        var record = new TextBox { Width = 200, IsReadOnly = true, IsReadOnlyCaretVisible = false, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 8, 8), Text = "Or press your own…" };
        record.GotKeyboardFocus += (_, _) => { record.Text = "Press a shortcut…"; SuspendHotkeys?.Invoke(true); };
        record.LostKeyboardFocus += (_, _) => { record.Text = "Or press your own…"; SuspendHotkeys?.Invoke(false); };
        record.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key == Key.Escape) { Keyboard.ClearFocus(); return; }
            uint mods = 0;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= Win32.MOD_CONTROL;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= Win32.MOD_ALT;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= Win32.MOD_SHIFT;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Win32.MOD_WIN;
            if (mods == 0) return; // a global hotkey needs a modifier
            var text = Hotkey.Format(mods, key);
            if (Hotkey.Parse(text) == null) return;
            Keyboard.ClearFocus();
            SetHotkey(text);
        };
        presets.Children.Add(record);
        page.Children.Add(presets);

        var login = new CheckBox { IsChecked = SafeLaunchAtLogin() };
        login.SetResourceReference(StyleProperty, "ToggleSwitch");
        login.Click += (_, _) => { try { App.LaunchAtLogin = login.IsChecked == true; } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { } };
        page.Children.Add(new SettingsCard { Header = "Launch at login", Icon = "", Description = "Start BetterPalette when you sign in to Windows, so the shortcut always works.", Content = login, Margin = new Thickness(0, 16, 0, 0) });
        return page;
    }

    private static bool SafeLaunchAtLogin()
    {
        try { return App.LaunchAtLogin; }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return false; }
    }

    private void SetHotkey(string hotkey)
    {
        var next = Settings.Data.Clone();
        next.Hotkey = hotkey;
        Settings.Update(next); // the app re-registers it (App.Apply)
        ShowStep(Step);
    }

    private UIElement AiPage()
    {
        var page = new StackPanel();
        page.Children.Add(Header("Quick answers with AI", "Optional. Type ai and a space, or press Tab after any search. You can change this later in Settings → AI."));
        var policy = ManagedPolicy.Current;
        var current = AiProviders.Normalize(Settings.Data.AiProvider);
        foreach (var (id, title, detail, glyph) in new[]
        {
            ("none", "Off", "No AI. Nothing is sent anywhere.", ""),
            ("ollama", "Ollama (local)", "Runs models on this PC with Ollama (ollama.com). Nothing leaves it.", ""),
            ("openai", "OpenAI-compatible", "OpenAI or any compatible endpoint. Add your API key in Settings → AI; questions go to that provider.", ""),
            ("anthropic", "Anthropic", "Claude. Add your API key in Settings → AI; questions go to Anthropic.", ""),
        })
        {
            var radio = new RadioButton { GroupName = "ai", IsChecked = current == id, IsEnabled = policy.AllowsProvider(id) && !policy.LocksAiProvider, VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0, Padding = new Thickness(0) }; // Fluent's 120 px minimum would leave the dot short of the card's edge
            radio.Checked += (_, _) =>
            {
                var next = Settings.Data.Clone();
                next.AiProvider = id;
                Settings.Update(next);
            };
            var card = new SettingsCard { Header = title, Icon = glyph, Description = detail, Content = radio };
            card.MouseLeftButtonUp += (_, _) => { if (radio.IsEnabled) radio.IsChecked = true; };
            page.Children.Add(card);
        }
        if (policy.AiEnabled == false || policy.LocksAiProvider || policy.AiAllowedProviders != null)
        {
            page.Children.Add(Text($"{ManagedPolicy.Note}: " + (policy.AiEnabled == false ? "AI is turned off." : policy.LocksAiProvider ? "the provider is set." : "only some providers are allowed."), "Caption", 13, new Thickness(2, 8, 0, 0)));
        }
        return page;
    }

    private UIElement ImportPage()
    {
        var page = new StackPanel();
        page.Children.Add(Header("Bring your stuff", "Quicklinks and snippets from apps on this PC. Nothing is changed in them. Settings → Import has this too."));
        page.Children.Add(Importers.BuildList(this));
        return page;
    }

    private UIElement ReadyPage()
    {
        var page = new StackPanel();
        page.Children.Add(Header("You're all set", $"Press {Settings.Data.Hotkey} to open BetterPalette, from anywhere. Try it now."));
        var caps = Keycaps(Settings.Data.Hotkey, 76, lit: true);
        caps.Margin = new Thickness(0, 8, 0, 40);
        page.Children.Add(caps);
        // Three to a row, so six tips make two even rows at any width.
        var tips = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (keys, what) in new[] { ("cb", "clipboard"), ("!yt lofi", "13k bangs"), ("100 usd", "convert"), ("Ctrl+K", "every action"), ("Tab", "ask AI"), ("sn", "snippets") })
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            var cap = new Border { Child = new TextBlock { Text = keys, FontSize = 12, FontWeight = FontWeights.SemiBold } };
            cap.SetResourceReference(StyleProperty, "Keycap");
            chip.Children.Add(cap);
            chip.Children.Add(Text(what, "Caption", 13, new Thickness(4, 0, 0, 0)));
            ((TextBlock)chip.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            chip.Margin = new Thickness(0, 0, 32, 12);
            tips.Children.Add(chip);
        }
        page.Children.Add(tips);
        return page;
    }

    // ---- Ending -----------------------------------------------------------------------------------------------

    /// <summary>The global hotkey while the tour is open: on the last page that's the "try it" moment, so the tour closes and
    /// the palette opens. Elsewhere it does nothing special.</summary>
    public bool HotkeyPressed()
    {
        if (!IsVisible || Step != Steps - 1) return false;
        Finish();
        return true;
    }

    private void Finish()
    {
        if (finished) return;
        finished = true;
        MarkDone();
        Close();
        Finished?.Invoke();
    }

    private static void MarkDone()
    {
        if (Settings.Data.OnboardingDone || Settings.IsTestRun) return;
        var next = Settings.Data.Clone();
        next.OnboardingDone = true;
        Settings.Update(next);
    }

    // ---- Snapshots ---------------------------------------------------------------------------------------------

    /// <summary>Every page as dir\onboarding-<n>.png, on the theme's solid base colour (nothing shows on screen).</summary>
    public void Snapshot(string dir)
    {
        Directory.CreateDirectory(dir);
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        for (int i = 0; i < Steps; i++)
        {
            ShowStep(i);
            UpdateLayout();
            var root = (FrameworkElement)Content;
            var dpi = VisualTreeHelper.GetDpi(this);
            var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                // An absolute viewbox: by default a VisualBrush crops to what's drawn, which would drop the empty top margin.
                var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
            }
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(dir, $"onboarding-{i}.png"));
            encoder.Save(file);
        }
    }

    /// <summary>For the self-test: each page's title and the controls that matter, built without showing the window.</summary>
    internal List<string> Describe()
    {
        var output = new List<string>();
        for (int i = 0; i < Steps; i++)
        {
            ShowStep(i);
            var page = (Panel)body.Content;
            var title = page.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<TextBlock>()).FirstOrDefault()?.Text ?? "?";
            var extra = i switch
            {
                1 => string.Join(" ", page.Children.OfType<ContentControl>().Select(c => c.Content).OfType<StackPanel>().SelectMany(s => s.Children.OfType<Border>()).Select(b => ((TextBlock)b.Child).Text)),
                2 => string.Join(",", page.Children.OfType<SettingsCard>().Select(c => c.Header)),
                4 => string.Join(" ", page.Children.OfType<StackPanel>().Skip(1).FirstOrDefault()?.Children.OfType<Border>().Select(b => ((TextBlock)b.Child).Text) ?? Array.Empty<string>()),
                _ => "",
            };
            output.Add($"{title}{(extra.Length > 0 ? " [" + extra + "]" : "")} next:{next.Content}");
        }
        return output;
    }
}
