// Settings → AI with a CLI provider picked (AI.Cli.cs): no base URL or key; a card says where the CLI was found
// (or how to get it) and what it may do. "Check the connection" below asks it one tiny question, as for the others.

using System.Windows;

namespace BetterPalette;

public partial class SettingsWindow
{
    private SettingsCard? cliCard;

    /// <summary>Called from UpdateAiHints with the provider picked.</summary>
    private void UpdateCliHints(string provider)
    {
        bool cli = AiCli.IsCli(provider);
        AiBaseUrlCard.Visibility = cli ? Visibility.Collapsed : Visibility.Visible;
        if (cliCard == null)
        {
            cliCard = Card("Your subscription", "", "", "claude code codex cli subscription seat plan login sign in no api key");
            AiDetails.Children.Insert(0, cliCard);
        }
        cliCard.Visibility = cli ? Visibility.Visible : Visibility.Collapsed;
        if (!cli) return;
        var name = AiCli.Name(provider);
        cliCard.Header = provider == AiCli.Claude ? "Claude Code CLI" : "Codex CLI";
        cliCard.Description =
            AiCli.Status(provider) + "\n" +
            $"Questions go through {name} with the plan you signed in with (no API key here). It runs in {AiCli.WorkingDirectory} with its tools off: " +
            "it can't run commands, edit or read files, browse or use MCP servers, and it stops if it tries. Model “default” lets it choose.";
    }

    /// <summary>--snapshot-settings: the AI page with Claude Code picked, as settings-ai-cli.png.</summary>
    private void SnapshotCli(string dir)
    {
        var next = Settings.Data.Clone();
        next.AiProvider = AiCli.Claude;
        next.AiModel = AiCli.DefaultModel;
        Settings.Update(next);
        Load();
        ShowPage("Ai");
        UpdateLayout();
        var root = (FrameworkElement)Content;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, "settings-ai-cli.png"));
        encoder.Save(file);
    }
}
