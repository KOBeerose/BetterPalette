// AI projects (ROADMAP 6.13; Windows first, Raycast's AI Projects and Claude's projects): chats grouped under a project
// that has instructions, a memory and a working directory. A project's chat tells the model the project's name and
// instructions, its memory, and the AGENTS.md and CLAUDE.md of the working directory (read when a question is sent,
// on a worker thread; at most 20,000 characters a file and 30,000 in all, said so when cut). In a project's chat the
// remember tool writes to the project's memory instead of yours.
//
// Projects are `windowsAiProjects` in settings.json (name, instructions, directory: nothing secret). The memory is
// in ai-project-memory.json next to ai-memory.json (owner-only, never in settings backups). A chat's project is
// `project` / `projectName` in its chat file (ChatStore).

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed class AiProject
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Instructions { get; set; } = "";
    /// <summary>The working directory whose AGENTS.md / CLAUDE.md are read ("~" is the user folder); "" for none.</summary>
    public string Directory { get; set; } = "";

    [JsonIgnore] public string Action => AiProjects.Prefix + Id.ToString().ToUpperInvariant();
    [JsonIgnore] public string Key => Id.ToString().ToUpperInvariant();
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: AI projects (chats grouped with instructions, memory and a working directory).</summary>
    public List<AiProject> WindowsAiProjects { get => aiProjects; set => aiProjects = value ?? new(); }
    private List<AiProject> aiProjects = new();
}

internal static class AiProjects
{
    public const string Prefix = "aiproject:";
    public static readonly string[] ContextFiles = { "AGENTS.md", "CLAUDE.md" };
    public const int MaxFile = 20_000, MaxFiles = 30_000, MaxText = 4_000;

    public static AiProject? Find(string? key, SettingsData s) =>
        string.IsNullOrEmpty(key) ? null : s.WindowsAiProjects.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    public static string Expand(string directory) => Skills.Expand(directory.Trim());

    /// <summary>The working directory's context files that exist (for Settings' caption).</summary>
    public static List<string> FoundFiles(AiProject p)
    {
        var dir = Expand(p.Directory);
        if (p.Directory.Trim().Length == 0) return new();
        try { return ContextFiles.Where(f => File.Exists(Path.Combine(dir, f))).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return new(); }
    }

    /// <summary>A text file's start: at most `max` characters (and 4 bytes a character read), and whether it was cut.</summary>
    private static (string Text, bool Cut) ReadStart(string path, int max)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[(int)Math.Min(stream.Length, (long)max * 4)];
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var text = Encoding.UTF8.GetString(buffer, 0, read).TrimStart('﻿');
        bool cut = stream.Length > read || text.Length > max;
        return (text.Length > max ? text[..max] : text, cut);
    }

    /// <summary>The system prompt's part for a chat in `p`: its name, instructions, memory and context files, bounded.
    /// Worker thread (it reads files).</summary>
    public static string SystemAddition(AiProject p)
    {
        static string Cap(string t) => t.Length > MaxText ? t[..MaxText] + " …(cut)" : t;
        var sb = new StringBuilder($"\n\nThis chat belongs to the project “{p.Name.Trim()}”.");
        if (p.Instructions.Trim().Length > 0) sb.Append("\nThe project's instructions:\n").Append(Cap(p.Instructions.Trim()));
        if (ProjectMemory.Get(p.Id).Trim() is { Length: > 0 } memory) sb.Append("\nThe project's memory (notes kept for it):\n").Append(Cap(memory));
        if (p.Directory.Trim().Length == 0) return sb.ToString();
        var dir = Expand(p.Directory);
        int budget = MaxFiles;
        foreach (var name in ContextFiles)
        {
            if (budget <= 0) break;
            var path = Path.Combine(dir, name);
            try
            {
                if (!File.Exists(path)) continue;
                var (text, cut) = ReadStart(path, Math.Min(MaxFile, budget));
                budget -= text.Length;
                sb.Append($"\n\nFrom {name} in the project's working directory ({dir}){(cut ? ", the start only" : "")}:\n").Append(text.TrimEnd());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return sb.ToString();
    }
}

/// <summary>Each project's memory: ai-project-memory.json (project id → text), owner-only like ai-memory.json.</summary>
internal static class ProjectMemory
{
    private static readonly object Gate = new();
    private static Dictionary<string, string>? all;

    public static string FilePath => Path.Combine(Settings.LocalDirectory, "ai-project-memory.json");

    public static event Action? Changed;

    private static Dictionary<string, string> Loaded()
    {
        if (all != null) return all;
        try { all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { all = new(); }
        return all;
    }

    public static string Get(Guid project) { lock (Gate) return Loaded().GetValueOrDefault(project.ToString().ToUpperInvariant()) ?? ""; }

    public static void Set(Guid project, string text)
    {
        lock (Gate)
        {
            var key = project.ToString().ToUpperInvariant();
            var map = Loaded();
            if (text.Trim().Length == 0) { if (!map.Remove(key)) return; }
            else if (map.GetValueOrDefault(key) == text) return;
            else map[key] = text.Length > 20_000 ? text[..20_000] : text;
            Save(map);
        }
        Changed?.Invoke();
    }

    /// <summary>The remember tool in a project's chat: one line more.</summary>
    public static void Append(Guid project, string fact)
    {
        var f = fact.Trim();
        if (f.Length == 0) return;
        var current = Get(project);
        if (current.Contains(f, StringComparison.OrdinalIgnoreCase)) return;
        Set(project, (current.TrimEnd().Length > 0 ? current.TrimEnd() + "\n" : "") + "- " + (f.Length > 500 ? f[..500] : f));
    }

    public static void Forget(Guid project) => Set(project, "");

    internal static void Reload() { lock (Gate) all = null; }

    private static void Save(Dictionary<string, string> map)
    {
        try
        {
            Directory.CreateDirectory(Settings.LocalDirectory);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(map, Settings.Json));
            AiMemory.OwnerOnly(tmp);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed partial class AiChat
{
    /// <summary>The project this chat belongs to, or null.</summary>
    public AiProject? Project { get; set; }

    /// <summary>This chat's model, agent, tuning and project onto its list entry (before ChatStore.Save).</summary>
    internal SavedChat Stamp(SavedChat entry)
    {
        entry.Model = Model.Trim();
        entry.Agent = Agent?.Id.ToString().ToUpperInvariant() ?? "";
        entry.AgentName = Agent?.Name ?? "";
        entry.Creativity = Creativity;
        entry.Reasoning = Reasoning;
        entry.Project = Project?.Key ?? "";
        entry.ProjectName = Project?.Name ?? "";
        return entry;
    }
}
