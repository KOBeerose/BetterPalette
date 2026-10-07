// Settings for Run (Raycast's Windows "Run" page, research/raycast-manual-gap.md §29): custom run commands and whether
// Win+R's own history is offered. The Mac has no Run (it's a Windows page in Raycast too), so the keys start with
// "windows". BetterPalette's own run history is not a setting: it's run-history.json in the local data folder (RunTargets.cs).

using System.Text.Json.Serialization;

namespace BetterPalette;

/// <summary>A command line you named: a root entry ("run:custom:UUID") with its own alias and hotkey like any command.</summary>
public sealed class RunCommand
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>The command line, as typed in Win+R ("ping 1.1.1.1", "%USERPROFILE%\x.cmd", "shell:startup").</summary>
    public string Command { get; set; } = "";
    /// <summary>"" (straight, as Win+R does), "cmd", "powershell" (Windows PowerShell 5.1) or "pwsh" (PowerShell 7).</summary>
    public string Shell { get; set; } = "";
    /// <summary>With a shell: the console stays open when the command ends (cmd /k, -NoExit).</summary>
    public bool KeepOpen { get; set; }

    [JsonIgnore] public string Action => "run:custom:" + Id.ToString().ToUpperInvariant();

    public RunCommand Clone() => new() { Id = Id, Name = Name, Command = Command, Shell = Shell, KeepOpen = KeepOpen };
}

public sealed partial class SettingsData
{
    /// <summary>Custom run commands (Settings → General → Run), root entries in this order.</summary>
    [JsonPropertyName("windowsRunCommands")] public List<RunCommand> RunCommands { get => runCommands; set => runCommands = value ?? new(); }
    private List<RunCommand> runCommands = new();

    /// <summary>Also suggest what you ran from Win+R (HKCU\…\Explorer\RunMRU, read only, never written).</summary>
    [JsonPropertyName("windowsRunReadMru")] public bool RunReadMru { get; set; } = true;
}
