// The hotkey boxes' recording (ROADMAP 5.10): chords as before, plus a chord with a right-side modifier
// ("RightAlt+Space"), a double-tap ("Ctrl Ctrl", "RightAlt RightAlt") and a lone right-side tap ("RightCtrl").
// HotkeyRecorder.cs decides; this wires it to a TextBox's key events and a timer for the lone tap.

using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

public partial class SettingsWindow
{
    private readonly ConditionalWeakTable<TextBox, HotkeyRecorder> recorders = new();

    private HotkeyRecorder RecorderFor(TextBox box) => recorders.GetValue(box, _ => new HotkeyRecorder());

    /// <summary>PreviewKeyDown's part: a chord's text, or null (a modifier going down, or no modifier held).</summary>
    private string? RecordDown(TextBox box, Key key, int timestamp) => RecorderFor(box).Down(key, unchecked((uint)timestamp), HotkeyRecorder.Held());

    /// <summary>Key-ups and a timer: a double-tap, or a lone right-side tap 0.45 s later, reaches `accept`.</summary>
    private void WireTapRecording(TextBox box, Action<string> accept)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            var r = RecorderFor(box);
            if (r.Expire(unchecked((uint)Environment.TickCount)) is { } text) { timer.Stop(); accept(text); }
            else if (r.PendingTap == 0) timer.Stop();
        };
        box.PreviewKeyUp += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (HotkeyRecorder.SideOf(key) == 0) return;
            e.Handled = true; // a lone Alt mustn't move focus to the window's menu
            var r = RecorderFor(box);
            if (r.Up(key, unchecked((uint)e.Timestamp)) is { } text) { timer.Stop(); accept(text); }
            else if (r.PendingTap != 0) { timer.Stop(); timer.Start(); }
        };
        box.GotKeyboardFocus += (_, _) => RecorderFor(box).Reset();
        box.LostKeyboardFocus += (_, _) => { timer.Stop(); RecorderFor(box).Reset(); };
    }
}
