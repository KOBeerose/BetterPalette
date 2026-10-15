// The inline hotkey recorder (ROADMAP 6.24): Ctrl+K → Record Hotkey… on a command, quicklink or snippet in root search
// turns the search field into a recorder, as Raycast's ⌘K → Record Hotkey does. The next chord typed (or a double-tap,
// or a lone right-side tap: HotkeyRecorder.cs, the same rules as Settings' boxes) is checked against every other
// hotkey (HotkeyClashes.cs: the palette's, Clipboard History's, other commands', overlaps included) and saved to
// windowsCommandHotkeys; a clash names its owner and keeps recording. Esc cancels; Backspace or Delete alone removes the
// hotkey. While recording, none of BetterPalette's own hotkeys go off (App.SuspendAllHotkeys), so pressing one is
// recorded and refused rather than run; hiding the palette ends the recording.

using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>App.SuspendAllHotkeys: our hotkeys off while a hotkey is being recorded here.</summary>
    public Action<bool>? SuspendHotkeys { get; set; }

    private sealed class HotkeyRecording
    {
        public required string Action, Title;
        public string Message = "";
        public readonly HotkeyRecorder Recorder = new();
        public DispatcherTimer? TapTimer;
    }

    private HotkeyRecording? recording;

    /// <summary>Ctrl+K's entry: Record Hotkey… (Change Hotkey (…)… when it has one).</summary>
    private PaletteAction RecordHotkeyAction(Hit hit, string? current) =>
        new(current == null ? "Record Hotkey…" : $"Change Hotkey ({current})…", "", () => StartRecordingHotkey(hit.Action, hit.Title));

    private void StartRecordingHotkey(string action, string title)
    {
        StopRecordingHotkey();
        Ask($"Hotkey for {title}", "", null, _ => { });
        recording = new HotkeyRecording { Action = action, Title = title, Message = "Press the keys · Esc cancels · ⌫ removes the hotkey" };
        Placeholder.Text = "Press the keys…";
        SuspendHotkeys?.Invoke(true);
        IsVisibleChanged += EndRecordingWhenHidden;
        Refresh();
    }

    private void EndRecordingWhenHidden(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) StopRecordingHotkey();
    }

    private void StopRecordingHotkey()
    {
        if (recording == null) return;
        recording.TapTimer?.Stop();
        recording = null;
        IsVisibleChanged -= EndRecordingWhenHidden;
        SuspendHotkeys?.Invoke(false);
    }

    /// <summary>The prompt row while recording (RefreshPrompt).</summary>
    private Hit? RecordingRow() => recording is { } r ? new Hit(Kind.Command, $"Hotkey for {r.Title}", r.Message, "prompt:hotkey") : null;

    /// <summary>PreviewKeyDown while recording: every key is the recorder's. True when it was handled.</summary>
    private bool RecordHotkeyKeyDown(Key key, bool repeat, int timestamp)
    {
        if (recording is not { } r) return false;
        if (Mode != Mode.Prompt) { StopRecordingHotkey(); return false; } // left some other way
        if (repeat) return true;
        var mods = Keyboard.Modifiers;
        if (key == Key.Escape && mods == ModifierKeys.None) { StopRecordingHotkey(); pendingPrompt = null; Enter(Mode.Root); Refresh(); return true; }
        if (mods == ModifierKeys.None && key is Key.Back or Key.Delete) { AcceptRecordedHotkey(""); return true; }
        if (r.Recorder.Down(key, unchecked((uint)timestamp), HotkeyRecorder.Held()) is { } text) AcceptRecordedHotkey(text);
        return true;
    }

    /// <summary>PreviewKeyUp while recording: a double-tap, or a lone right-side tap a moment later.</summary>
    private bool RecordHotkeyKeyUp(Key key, int timestamp)
    {
        if (recording is not { } r) return false;
        if (HotkeyRecorder.SideOf(key) == 0) return true;
        if (r.Recorder.Up(key, unchecked((uint)timestamp)) is { } text) { r.TapTimer?.Stop(); AcceptRecordedHotkey(text); return true; }
        if (r.Recorder.PendingTap != 0)
        {
            if (r.TapTimer == null)
            {
                r.TapTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(450) };
                r.TapTimer.Tick += (_, _) =>
                {
                    if (recording != r) { r.TapTimer.Stop(); return; }
                    if (r.Recorder.Expire(unchecked((uint)Environment.TickCount)) is { } lone) { r.TapTimer.Stop(); AcceptRecordedHotkey(lone); }
                    else if (r.Recorder.PendingTap == 0) r.TapTimer.Stop();
                };
            }
            r.TapTimer.Stop();
            r.TapTimer.Start();
        }
        return true;
    }

    /// <summary>Saves `text` (empty: removes the hotkey) unless another command has those keys; then back to root search.</summary>
    private void AcceptRecordedHotkey(string text)
    {
        if (recording is not { } r) return;
        if (RecordedHotkeyProblem(Settings.Data, r.Action, text, a => root.Find(a)?.Title) is { } problem)
        {
            r.Message = problem + " · try other keys, or Esc";
            r.Recorder.Reset();
            Refresh();
            return;
        }
        StopRecordingHotkey(); // our hotkeys back first: saving registers the new one with them
        var next = Settings.Data.Clone();
        if (text.Length == 0) next.CommandHotkeys.Remove(r.Action); else next.CommandHotkeys[r.Action] = text;
        Settings.Update(next);
        pendingPrompt = null;
        Enter(Mode.Root);
        Refresh();
        bool refused = Hotkey.Parse(text) is { } plain && HotkeyClashes.IsRefused(plain);
        Hud.Show(text.Length == 0 ? $"Hotkey removed from {r.Title}"
            : refused ? $"{text} is saved for {r.Title}, but Windows refused it: another app has it"
            : $"{text} now opens {r.Title}");
    }

    /// <summary>Why `keys` can't go to `action`: another command's (or the palette's) hotkey, by name. Null when free.</summary>
    internal static string? RecordedHotkeyProblem(SettingsData s, string action, string keys, Func<string, string?> titleOf) =>
        keys.Length > 0 && HotkeyClashes.Owner(s, keys, action, titleOf) is { } owner ? $"{keys} is {owner}'s hotkey" : null;

    // ---- Self-test --------------------------------------------------------------------------------------

    /// <summary>For the self-test: starts recording for `action` as Ctrl+K's Record Hotkey… does.</summary>
    internal void TestStartRecording(string action, string title) => StartRecordingHotkey(action, title);

    /// <summary>For the self-test: what the recorder does with a recorded chord; the row shown after, and whether it still records.</summary>
    internal (string Row, bool Recording) TestRecordChord(string text)
    {
        AcceptRecordedHotkey(text);
        return ($"{RecordingRow()?.Title} · {RecordingRow()?.Subtitle}", recording != null);
    }

    internal void TestStopRecording() { StopRecordingHotkey(); pendingPrompt = null; Enter(Mode.Root); }
}
