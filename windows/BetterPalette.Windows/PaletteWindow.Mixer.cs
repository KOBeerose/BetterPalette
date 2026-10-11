// The Volume Mixer mode (ROADMAP 6.31, Windows; Native/AudioSessions.cs): every app with an audio session on the
// default speakers, its volume and whether it's muted, as Windows' own mixer lists them. Type to filter; ↵ mutes or
// unmutes; Ctrl+U / Ctrl+D turn it up or down by 10%; type a number (40) and ↵ sets the selected app to it. The list
// is read when the mode opens and after each change (a second old at most), never kept once the palette hides.

using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string MixerPrefix = "mixer:";
    private List<AudioApp>? mixerApps;
    private DateTime mixerRead;
    /// <summary>The self-test's stand-ins: the apps listed, and what a change does (never the real sessions).</summary>
    private List<AudioApp>? mixerForTest;
    private Func<AudioApp, float?, bool?, bool> mixerSet = (app, volume, mute) => AudioSessions.Set(app, volume, mute);

    private void RefreshMixer()
    {
        if (mixerForTest != null) mixerApps = mixerForTest;
        else if (mixerApps == null || DateTime.UtcNow - mixerRead > TimeSpan.FromSeconds(1))
        {
            mixerApps = AudioSessions.Apps(); // a few COM calls, microseconds each
            mixerRead = DateTime.UtcNow;
        }
        var q = Query.Trim();
        bool level = MixerLevel(q) != null; // "40": every app, to pick one to set
        hits = new();
        rows = new();
        foreach (var app in mixerApps)
        {
            if (!level && q.Length > 0 && !app.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            var hit = new Hit(Kind.Command, app.Name, app.Muted ? "Muted" : $"{app.Percent}%", MixerAction(app));
            hits.Add(hit);
            rows.Add(new Row { Title = app.Name, Subtitle = app.IsSystemSounds ? "Windows" : "", Accessory = app.Muted ? $"Muted · {app.Percent}%" : $"{app.Percent}%", Glyph = app.Muted ? "" : "" });
        }
        if (rows.Count == 0) rows.Add(new Row { Title = mixerApps.Count == 0 ? "No app is using the speakers right now" : "No app by that name", Subtitle = "   Apps appear here once they've played sound", Glyph = "" });
    }

    private static string MixerAction(AudioApp app) => $"{MixerPrefix}{app.ProcessId}:{(app.IsSystemSounds ? 1 : 0)}";

    private static int? MixerLevel(string q) => q.TrimEnd('%').Trim() is { Length: > 0 and <= 3 } n && n.All(char.IsAsciiDigit) && int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) is var v and <= 100 ? v : null;

    private AudioApp? SelectedAudioApp => SelectedHit is { } hit && hit.Action.StartsWith(MixerPrefix, StringComparison.Ordinal) ? mixerApps?.FirstOrDefault(a => MixerAction(a) == hit.Action) : null;

    private string MixerFooter() =>
        MixerLevel(Query.Trim()) is { } n && SelectedAudioApp is { } app ? $"↵ sets {app.Name} to {n}%" : "↵ mute · Ctrl+U / Ctrl+D ±10% · type 40 to set";

    private List<PaletteAction> MixerActions()
    {
        if (SelectedAudioApp is not { } app) return new();
        var list = new List<PaletteAction>();
        if (MixerLevel(Query.Trim()) is { } n) list.Add(new($"Set to {n}%", "↵", () => ChangeMixer(app, n / 100f, n > 0 && app.Muted ? false : null)));
        list.Add(new(app.Muted ? "Unmute" : "Mute", list.Count == 0 ? "↵" : "", () => ChangeMixer(app, null, !app.Muted)));
        list.Add(new("Turn Up 10%", "Ctrl+U", () => ChangeMixer(app, Math.Min(1, (app.Percent + 10) / 100f), app.Muted ? false : null)));
        list.Add(new("Turn Down 10%", "Ctrl+D", () => ChangeMixer(app, Math.Max(0, (app.Percent - 10) / 100f), null)));
        foreach (var p in new[] { 0, 25, 50, 75, 100 }) list.Add(new($"Set to {p}%", "", () => ChangeMixer(app, p / 100f, p > 0 && app.Muted ? false : null)));
        return list;
    }

    /// <summary>Applies a change to every session of the app, then reads the list again with the same app selected.</summary>
    private void ChangeMixer(AudioApp app, float? volume, bool? mute)
    {
        if (!mixerSet(app, volume, mute)) { Hud.Show($"{app.Name} has stopped playing"); }
        if (mixerForTest != null)
        {
            int at = mixerForTest.FindIndex(a => MixerAction(a) == MixerAction(app));
            if (at >= 0) mixerForTest[at] = app with { Volume = volume ?? app.Volume, Muted = mute ?? app.Muted };
        }
        mixerApps = null;
        if (MixerLevel(Query.Trim()) != null) SetQuery(""); // the number did its job
        RefreshKeepingSelectedAction();
    }

    /// <summary>Open's hook (a click on a row): its first action, as ↵.</summary>
    private bool OpenMixer(Hit hit)
    {
        if (!hit.Action.StartsWith(MixerPrefix, StringComparison.Ordinal)) return false;
        if (Mode == Mode.Mixer && MixerActions().FirstOrDefault() is { } first) first.Run();
        return true;
    }

    /// <summary>HidePalette's hook.</summary>
    private void MixerHidden() => mixerApps = null;

    internal void UseMixerForTest(List<AudioApp>? apps, Func<AudioApp, float?, bool?, bool>? set)
    {
        mixerForTest = apps;
        mixerSet = set ?? ((app, volume, mute) => AudioSessions.Set(app, volume, mute));
        mixerApps = null;
    }

    /// <summary>Selects `app`'s row (TestEnter's list starts with none selected).</summary>
    private void TestSelectMixer(string app)
    {
        Results.ItemsSource = rows;
        Results.SelectedIndex = hits.FindIndex(h => h.Title == app);
    }

    internal List<string> TestMixerActions(string app) { TestSelectMixer(app); return MixerActions().Select(a => a.Title + (a.Shortcut.Length > 0 ? $" [{a.Shortcut}]" : "")).ToList(); }
    internal string TestMixerFooter(string app) { TestSelectMixer(app); return MixerFooter(); }
    internal void TestRunMixerAction(string app, string title) { TestSelectMixer(app); MixerActions().First(a => a.Title == title).Run(); }
}
