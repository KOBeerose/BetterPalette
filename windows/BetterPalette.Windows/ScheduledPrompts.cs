// Scheduled AI prompts (ROADMAP 6.14, Raycast's scheduled AI chats; Windows first): a prompt asked once, every hour or
// every day while the app runs, its answer added to a saved chat of its own ("Daily brief" in AI Chats) with a HUD note
// (never a Windows notification). Settings → AI → Scheduled prompts (`windowsScheduledPrompts`).
//
// - One DispatcherTimer for all of them, and only while at least one is on: none set, nothing runs, no timer. It wakes
//   at the next one due, a quarter of an hour at most (sleep and clock changes are caught then).
// - Each run is a fresh question (the chat's earlier answers aren't sent again), a plain answer: no MCP tools, skills,
//   memory or built-in tools, since nobody is there to approve a tool call. Placeholders that read nothing work
//   ({date}, {time}, {day}…); {clipboard} and {selection} are empty.
// - A run missed while the app was off (or the PC asleep) runs once when it starts, if it was due within the last 24
//   hours; older ones are skipped, and only the latest missed run of a prompt runs, never a backlog. A prompt that's
//   new, or edited, starts counting from then: it never runs at once for a time already past.
// - Nothing runs while AI isn't set up, a managed policy turns AI off or blocks the provider (AiChat's own check), or
//   saving chats is off (there would be nowhere to post); the card says so.
// - What ran when is in %LOCALAPPDATA%\BetterPalette\scheduled-prompts.json (each prompt's last due time, its chat and
//   last result), not in settings.json, so running never touches the settings file or its backups.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace BetterPalette;

/// <summary>One scheduled prompt (`windowsScheduledPrompts`).</summary>
public sealed class ScheduledPrompt
{
    public const string Once = "once", Hourly = "hourly", Daily = "daily";

    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Prompt { get; set; } = "";
    /// <summary>"once" | "hourly" | "daily"; anything else reads as daily.</summary>
    public string Repeat { get => repeat; set => repeat = value is Once or Hourly ? value : Daily; }
    private string repeat = Daily;
    /// <summary>The first run, local time ("2026-10-15T09:00"): the moment for once, the time of day for daily, the
    /// minute past the hour for hourly.</summary>
    public DateTime Start { get; set; } = DateTime.Today.AddDays(1).AddHours(9);
    public bool Enabled { get; set; } = true;

    public ScheduledPrompt Clone() => (ScheduledPrompt)MemberwiseClone();

    [JsonIgnore] public TimeSpan? Period => Repeat switch { Hourly => TimeSpan.FromHours(1), Daily => TimeSpan.FromDays(1), _ => null };
}

public sealed partial class SettingsData
{
    [JsonPropertyName("windowsScheduledPrompts")] public List<ScheduledPrompt> ScheduledPrompts { get => scheduledPrompts; set => scheduledPrompts = value ?? new(); }
    private List<ScheduledPrompt> scheduledPrompts = new();
}

internal static class ScheduledPrompts
{
    /// <summary>A missed run still runs when it was due this recently.</summary>
    internal static readonly TimeSpan CatchUp = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);

    /// <summary>One prompt's record in scheduled-prompts.json.</summary>
    internal sealed class Record
    {
        /// <summary>The last due time handled (run or skipped), local.</summary>
        public DateTime? Due { get; set; }
        /// <summary>The prompt as it was then ("repeat|start"): an edit starts the count again.</summary>
        public string Shape { get; set; } = "";
        public Guid? Chat { get; set; }
        /// <summary>"Answered 2026-10-15 09:00", or why it didn't run.</summary>
        public string Result { get; set; } = "";
    }

    private static DispatcherTimer? timer;
    private static Dispatcher? ui;
    private static readonly HashSet<Guid> running = new();

    /// <summary>Whether the timer exists (the self-test: none while no prompt is on).</summary>
    internal static bool IsArmed => timer != null;

    /// <summary>Raised on the UI thread after a run (Settings refreshes its card).</summary>
    public static event Action? Ran;

    internal static string StateFile => Path.Combine(Settings.LocalDirectory, "scheduled-prompts.json");

    // ---- When (pure: the self-test covers it) -------------------------------------------------------------------

    /// <summary>The latest time `p` was due at or before `now`; null before its start.</summary>
    internal static DateTime? LastDue(ScheduledPrompt p, DateTime now)
    {
        if (now < p.Start) return null;
        if (p.Period is not { } period) return p.Start;
        long n = (now - p.Start).Ticks / period.Ticks;
        return p.Start + TimeSpan.FromTicks(n * period.Ticks);
    }

    /// <summary>The next time `p` is due after `now`; null when it never is again.</summary>
    internal static DateTime? NextDue(ScheduledPrompt p, DateTime now)
    {
        if (now < p.Start) return p.Start;
        return p.Period is { } period ? LastDue(p, now)!.Value + period : null;
    }

    private static string ShapeOf(ScheduledPrompt p) => p.Repeat + "|" + p.Start.ToString("s", CultureInfo.InvariantCulture);

    /// <summary>What to do with `p` at `now` given its record: run (for that due time), mark that due time handled
    /// without running (a new or edited prompt, or a run missed too long ago), or nothing.</summary>
    internal static (bool Run, DateTime? Mark) Decide(ScheduledPrompt p, Record? record, DateTime now)
    {
        var last = LastDue(p, now);
        if (record == null || record.Shape != ShapeOf(p))
        {
            // New or edited: counted from now on. Once in the future, or an hourly/daily starting later: nothing due yet.
            return (false, last);
        }
        if (last is not { } due || (record.Due is { } handled && due <= handled)) return (false, null);
        return now - due <= CatchUp ? (true, due) : (false, due);
    }

    // ---- The timer ---------------------------------------------------------------------------------------------

    /// <summary>App start and every change of the prompts (UI thread): a timer while one is on, none otherwise.</summary>
    public static void Configure(SettingsData s, Dispatcher dispatcher)
    {
        ui = dispatcher;
        if (!s.ScheduledPrompts.Any(p => p.Enabled && p.Prompt.Trim().Length > 0))
        {
            timer?.Stop();
            timer = null;
            return;
        }
        if (timer == null)
        {
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            timer.Tick += (_, _) => Tick();
        }
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(Settings.IsTestRun ? 3600 : 20); // the first look: soon, not at the very start; the self-test calls Tick itself
        timer.Start();
    }

    /// <summary>Runs what's due, records what's handled, and sets the timer for the next one.</summary>
    internal static void Tick(DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var s = Settings.Data;
        var state = Load();
        bool changed = false;
        foreach (var p in s.ScheduledPrompts.Where(p => p.Enabled && p.Prompt.Trim().Length > 0))
        {
            var key = p.Id.ToString().ToUpperInvariant();
            var record = state.GetValueOrDefault(key);
            var (run, mark) = Decide(p, record, now);
            bool fresh = record == null || record.Shape != ShapeOf(p);
            if (!fresh && mark == null) continue;
            record ??= new Record();
            if (fresh) record.Result = "";
            record.Shape = ShapeOf(p);
            if (mark != null) record.Due = mark;
            state[key] = record;
            changed = true;
            if (!run)
            {
                if (!fresh && mark is { } old) record.Result = $"Missed {old.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} (more than a day ago)";
                continue;
            }
            if (running.Contains(p.Id)) continue;
            if (WhyNot(s) is { } why) { record.Result = $"Skipped {mark!.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}: {why}"; continue; }
            _ = RunAsync(p.Clone());
        }
        foreach (var gone in state.Keys.Where(k => !s.ScheduledPrompts.Any(p => p.Id.ToString().ToUpperInvariant() == k)).ToList()) { state.Remove(gone); changed = true; }
        if (changed) Save(state);
        Rearm(s, now);
    }

    private static void Rearm(SettingsData s, DateTime now)
    {
        if (timer == null) return;
        var next = s.ScheduledPrompts.Where(p => p.Enabled && p.Prompt.Trim().Length > 0).Select(p => NextDue(p, now)).Where(d => d != null).Select(d => d!.Value).DefaultIfEmpty(now + MaxWait).Min();
        var wait = next - now + TimeSpan.FromSeconds(1);
        timer.Stop();
        timer.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > MaxWait ? MaxWait : wait;
        timer.Start();
    }

    /// <summary>Why nothing may run now: AI not set up or blocked (a managed policy), or no saved chats to post into.</summary>
    internal static string? WhyNot(SettingsData s)
    {
        if (!s.AiChatHistory) return "Keep chat history is off (Settings → AI)";
        return new AiChat { Plain = true }.BlockedReason(s);
    }

    /// <summary>Asks the prompt and adds the question and answer to its chat (UI thread; the request is awaited).</summary>
    internal static async Task RunAsync(ScheduledPrompt p)
    {
        running.Add(p.Id);
        try
        {
            var prompt = Placeholders.Expand(p.Prompt, new Placeholders.Context()).Text.Trim(); // {date} and such; nothing is read
            var chat = new AiChat { Plain = true, FeatureModel = AiFeatures.ModelFor(AiFeatures.QuickAi, Settings.Data) };
            await chat.Send(prompt, () => { });
            var answer = chat.LastAnswer;
            if (answer.Trim().Length == 0) answer = "⚠ No answer";
            var state = Load();
            var key = p.Id.ToString().ToUpperInvariant();
            var record = state.GetValueOrDefault(key) ?? new Record { Shape = ShapeOf(p) };
            var file = record.Chat is { } id ? ChatStore.Shared.Load(id) : null;
            if (file?.Chat.IsDeleted == true) file = null; // deleted: a new chat from now on
            var messages = file?.Messages.Select(m => new ChatMessage(m.Role == "assistant" ? "assistant" : "user", m.Content) { MissingImages = m.Images, MissingContext = m.Context ?? new List<string>() }).ToList() ?? new();
            messages.Add(new ChatMessage("user", prompt));
            messages.Add(new ChatMessage("assistant", answer));
            var name = p.Name.Trim().Length > 0 ? p.Name.Trim() : ChatStore.TitleFor(p.Prompt);
            var saved = ChatStore.Shared.Save(file?.Chat ?? new SavedChat { Title = name, Renamed = true }, messages);
            record.Chat = saved.Id;
            record.Result = (answer.StartsWith('⚠') ? "Failed " : "Answered ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            state[key] = record;
            Save(state);
            if (!Settings.IsTestRun) Hud.Show(answer.StartsWith('⚠') ? $"Scheduled prompt “{name}” failed: see AI Chats" : $"“{name}” answered: it's in AI Chats");
        }
        finally
        {
            running.Remove(p.Id);
            Ran?.Invoke();
        }
    }

    /// <summary>Settings' line for a prompt: its last result and when it's next due.</summary>
    internal static string Status(ScheduledPrompt p, DateTime now)
    {
        var record = Load().GetValueOrDefault(p.Id.ToString().ToUpperInvariant());
        var next = p.Enabled ? NextDue(p, now) : null;
        var parts = new List<string>();
        if (record?.Result is { Length: > 0 } result) parts.Add(result);
        parts.Add(!p.Enabled ? "Off" : next is { } at ? "Next " + at.ToString("ddd d MMM HH:mm", CultureInfo.CurrentCulture) : "Done");
        return string.Join(" · ", parts);
    }

    // ---- scheduled-prompts.json -----------------------------------------------------------------------------------

    internal static Dictionary<string, Record> Load()
    {
        try { return File.Exists(StateFile) ? JsonSerializer.Deserialize<Dictionary<string, Record>>(File.ReadAllText(StateFile), Settings.Json) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private static void Save(Dictionary<string, Record> state)
    {
        try
        {
            Directory.CreateDirectory(Settings.LocalDirectory);
            var tmp = StateFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, Settings.Json));
            File.Move(tmp, StateFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed partial class AiChat
{
    /// <summary>Why a request would go nowhere: AI not set up, or the provider blocked by a managed policy (null: it may go).</summary>
    internal string? BlockedReason(SettingsData s)
    {
        var e = Resolve(s);
        return e.Provider == "none" ? "AI isn't set up" : e.Blocked;
    }
}
