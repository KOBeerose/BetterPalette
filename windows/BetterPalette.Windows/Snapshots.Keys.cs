// --snapshot states for Quick Look (Ctrl+Y): a text file, a picture and a folder, made in a temp folder that's
// deleted afterwards, browsed in Files. Nothing is pressed for real: the key goes through HandleKey.

using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] QuickLookStates = { "quicklook-text", "quicklook-image", "quicklook-folder" };

    private static async Task RunQuickLook(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        var states = QuickLookStates.Where(n => only == null || only.Split(',').Contains(n)).ToList();
        if (states.Count == 0) return;
        var folder = Path.Combine(Path.GetTempPath(), "bp-quicklook-snap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Invoices"));
        File.WriteAllText(Path.Combine(folder, "Invoices", "march.pdf"), "");
        File.WriteAllText(Path.Combine(folder, "notes.md"),
            "# Trip notes\n\n- Train at 08:12 from Gare de Lyon\n- Hotel: rue des Martyrs, check-in after 15:00\n- Museum tickets in the email from Tuesday\n\n```\nbudget = 420 + 3 * 18\n```\n");
        SelfTestChecks.WriteTestPng(Path.Combine(folder, "sunset.png"), 640, 400);
        try
        {
            foreach (var name in states)
            {
                var target = name switch
                {
                    "quicklook-text" => Path.Combine(folder, "notes.md"),
                    "quicklook-image" => Path.Combine(folder, "sunset.png"),
                    _ => Path.Combine(folder, "Invoices"),
                };
                palette.TestEnter(Mode.Files, folder + "\\");
                palette.TestKeyOn(target, Key.Y, ModifierKeys.Control);
                await Task.Delay(900); // read on its own thread
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Save(palette, Path.Combine(dir, $"palette-{name}.png"));
                palette.TestKeyOn(null, Key.Escape, ModifierKeys.None);
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }
}
