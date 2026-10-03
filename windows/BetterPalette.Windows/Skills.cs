// AI skills and memory (ports of macos/Sources/Skills.swift and Memory+AI.swift).
//
// Skills: folders of SKILL.md files (the Claude / agents convention, also Raycast's): <folder>\<name>\SKILL.md,
// or the folder's own SKILL.md. The Mac's default folders (~/.claude/skills, ~/.config/agents/skills,
// ~/.agents/skills, ~/.config/raycast/skills) are read from %USERPROFILE% here, so one settings.json serves both.
// Ask AI sees each skill's name and description and loads the full text only when it needs it, through a built-in
// `load_skill` tool (no approval needed: it only reads that file).
//
// Memory: an "About you" profile and, when turned on, facts the assistant saves through a built-in `remember`
// tool ("remember that I prefer metric units"). Both go into the system prompt. Facts are in ai-memory.json in the
// local data folder (this PC only, not in settings backups), readable by your account alone; review or delete
// them in Settings → AI.

using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BetterPalette;

internal sealed record Skill(string Name, string Description, string Path)
{
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? Path;
}

internal static class Skills
{
    public static readonly string[] DefaultFolders = { "~/.claude/skills", "~/.config/agents/skills", "~/.agents/skills", "~/.config/raycast/skills" };

    public static readonly Guid ToolServerId = Guid.Parse("5B11E5B1-0000-4000-8000-000000000001");

    /// <summary>"~/.claude/skills" → C:\Users\me\.claude\skills (and %VARS%).</summary>
    public static string Expand(string folder)
    {
        var f = Environment.ExpandEnvironmentVariables(folder.Trim()).Replace('/', '\\');
        if (f.StartsWith('~')) f = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + f[1..];
        return f;
    }

    /// <summary>Every SKILL.md one level down in each folder (or the folder's own SKILL.md), deduplicated by name.</summary>
    public static List<Skill> Scan(IEnumerable<string> folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<Skill>();
        foreach (var folder in folders)
        {
            var root = Expand(folder);
            var candidates = new List<string> { System.IO.Path.Combine(root, "SKILL.md") };
            try
            {
                if (Directory.Exists(root))
                    candidates.AddRange(Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal).Select(d => System.IO.Path.Combine(d, "SKILL.md")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            foreach (var path in candidates.Where(File.Exists))
            {
                if (Parse(path) is not { } skill || !seen.Add(skill.Name)) continue;
                output.Add(skill);
            }
        }
        return output;
    }

    /// <summary>The YAML front matter's `name` and `description` (else the folder's name and the first paragraph).</summary>
    public static Skill? Parse(string path)
    {
        string text;
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[16_384];
            int n = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            text = System.Text.Encoding.UTF8.GetString(buffer, 0, n);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        var name = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)) ?? "";
        var description = "";
        // Windows editors often save with a BOM, which would hide the front matter's first "---".
        var lines = text.TrimStart('﻿').Replace("\r\n", "\n").Split('\n');
        if (lines.Length > 0 && lines[0].Trim() == "---")
        {
            int end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
            for (int i = 1; end > 0 && i < end; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon < 0) continue;
                var key = lines[i][..colon].Trim();
                var value = lines[i][(colon + 1)..].Trim().Trim('"', '\'');
                if (key == "name" && value.Length > 0) name = value;
                if (key == "description") description = value;
            }
        }
        if (description.Length == 0)
        {
            description = lines.FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#') && !l.StartsWith("---", StringComparison.Ordinal))?.Trim() ?? "";
        }
        return new Skill(name, description.Length > 400 ? description[..400] : description, path);
    }

    public static List<Skill> Enabled(SettingsData s)
    {
        var off = s.DisabledSkills.ToHashSet();
        return Scan(s.SkillFolders).Where(k => !off.Contains(k.Name)).ToList();
    }

    public static McpTool Tool(IEnumerable<Skill> skills) => new(ToolServerId, "skills", "load_skill",
        "Load the full instructions of one of the user's skills before doing a task it covers. Available skills: "
            + string.Join(" | ", skills.Select(k => $"{k.Name}: {k.Description}")),
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The skill's name" } },
            ["required"] = new JsonArray("name"),
        });

    public static string Load(string name)
    {
        var skill = Enabled(Settings.Data).FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));
        if (skill == null) return $"No skill named {name}.";
        try
        {
            var text = File.ReadAllText(skill.Path);
            return text.Length > 60_000 ? text[..60_000] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"No skill named {name}."; }
    }
}

/// <summary>One remembered fact, in the Mac's shape: Swift's JSONEncoder writes a Date as seconds since 2001-01-01.</summary>
internal sealed class AiMemoryFact
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "";
    [JsonPropertyName("date")] public double Seconds { get; set; } = (DateTime.UtcNow - AiMemory.Reference).TotalSeconds;
}

internal sealed class AiMemory
{
    public static AiMemory Shared { get; } = new();
    public static readonly Guid ToolServerId = Guid.Parse("5B11E5B1-0000-4000-8000-000000000002");
    internal static readonly DateTime Reference = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly object gate = new();
    private List<AiMemoryFact>? facts;

    public static string FilePath => Path.Combine(Settings.LocalDirectory, "ai-memory.json");

    public event Action? Changed;

    public List<AiMemoryFact> Facts
    {
        get { lock (gate) return Loaded().ToList(); }
    }

    private List<AiMemoryFact> Loaded()
    {
        if (facts != null) return facts;
        try { facts = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<AiMemoryFact>>(File.ReadAllText(FilePath), Settings.Json) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { facts = new(); }
        return facts;
    }

    public void Add(string text)
    {
        var t = text.Trim();
        lock (gate)
        {
            var all = Loaded();
            if (t.Length == 0 || all.Any(f => string.Equals(f.Text, t, StringComparison.OrdinalIgnoreCase))) return;
            all.Add(new AiMemoryFact { Text = t.Length > 500 ? t[..500] : t });
            if (all.Count > 100) all.RemoveRange(0, all.Count - 100);
            Save(all);
        }
        Changed?.Invoke();
    }

    public void Remove(Guid id)
    {
        lock (gate) { var all = Loaded(); all.RemoveAll(f => f.Id == id); Save(all); }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (gate) { var all = Loaded(); all.Clear(); Save(all); }
        Changed?.Invoke();
    }

    /// <summary>For the self-test: forget what was loaded, so the next read comes from the file.</summary>
    internal void Reload() { lock (gate) facts = null; }

    private static void Save(List<AiMemoryFact> all)
    {
        try
        {
            Directory.CreateDirectory(Settings.LocalDirectory);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(all, Settings.Json));
            OwnerOnly(tmp); // before it takes the real name, so the facts are never readable by others
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The Mac's 0600: inheritance off, full control for this account and nobody else (not even Administrators).
    /// The file still saves if the ACL can't be set (a FAT drive has none).</summary>
    internal static void OwnerOnly(string path)
    {
        try
        {
            var me = WindowsIdentity.GetCurrent().User;
            if (me == null) return;
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or PrivilegeNotHeldException or PlatformNotSupportedException or IOException or InvalidOperationException) { }
    }

    /// <summary>The profile and remembered facts as system-prompt text (bounded).</summary>
    public static string SystemAddition(SettingsData s)
    {
        var output = "";
        var profile = s.AiProfile.Trim();
        if (profile.Length > 0) output += "\n\nAbout the user (from their settings): " + (s.AiProfile.Length > 2000 ? s.AiProfile[..2000] : s.AiProfile);
        if (s.AiMemory)
        {
            var all = Shared.Facts;
            if (all.Count > 0)
            {
                var list = "";
                for (int i = all.Count - 1; i >= 0 && list.Length < 3000; i--) list = $"- {all[i].Text}\n" + list;
                output += "\n\nThings the user asked you to remember:\n" + list;
            }
        }
        return output;
    }

    public static McpTool Tool => new(ToolServerId, "memory", "remember",
        "Save a short fact about the user for future chats, only when they ask you to remember something or state a lasting preference.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["fact"] = new JsonObject { ["type"] = "string", ["description"] = "The fact, one sentence" } },
            ["required"] = new JsonArray("fact"),
        });
}
