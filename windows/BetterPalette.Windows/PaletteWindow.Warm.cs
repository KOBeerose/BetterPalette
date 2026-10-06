// The first keystroke of each kind (a letter, a "!", a colour, a sum) used to cost 20-50 ms: cold code paths, first
// row layouts, first answer cards. After the indexes load, the cloaked window types a few of each to itself, one per
// idle moment, so the first real keystroke costs what the hundredth does (see "keystroke:slowest" in --perf).

using System.Windows.Threading;

namespace BetterPalette;

public partial class PaletteWindow
{
    private bool typingWarmed;
    /// <summary>True while the warm-up's own text is in the search field: showing the palette clears it first.</summary>
    private bool warming;

    public async void WarmTyping()
    {
        if (typingWarmed) return;
        typingWarmed = true;
        foreach (var text in new[] { "n", "no", "!", "!y", "#ff8", "2+2", "10 km", "days until 1 jan", "" })
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            // Opened meanwhile (ShowPalette cleared our text), or not in root search any more: the user's from here on.
            if (shown || Mode != Mode.Root || (!warming && Query.Length > 0)) { warming = false; return; }
            warming = text.Length > 0;
            SetQuery(text);
            Refresh();
        }
        warming = false;
        // Startup's garbage (index loads, the warm-up itself) goes back to Windows as a hide's does: the app starts
        // hidden, so without this the first trim waited for the first hide.
        TrimWhenIdle();
    }

    /// <summary>From ShowPalette: the warm-up's text never shows, and never counts as a query to keep.</summary>
    private void EndWarmup()
    {
        if (!warming) return;
        warming = false;
        SetQuery("");
    }
}
