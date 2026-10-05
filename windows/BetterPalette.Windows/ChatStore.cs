// Saved Ask AI conversations (ROADMAP 5.3; Windows first): %LOCALAPPDATA%\BetterPalette\ai-chats\, one JSON file per
// chat plus index.json (the list: titles, dates, a preview), readable by your account only, like ai-memory.json.
// Never in settings backups. Nothing here is read at startup: the index loads the first time the chat list opens
// or a chat is saved, and a chat's messages only when it's opened. Bounded: 200 chats (the oldest unpinned go
// first), 400 messages a chat, 200,000 characters a message. Screenshots aren't kept, only that there was one.
// Dates are seconds since 2001-01-01 and ids upper-case UUIDs, as Swift's JSONEncoder writes them, for the Mac's port.

using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPalette;

/// <summary>One saved chat as the list shows it.</summary>
internal sealed class SavedChat
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    /// <summary>Renamed by hand: the title no longer follows the first question.</summary>
    public bool Renamed { get; set; }
    public bool Pinned { get; set; }
    public double Created { get; set; } = ChatStore.Now();
    public double Updated { get; set; } = ChatStore.Now();
    /// <summary>The chat's own model reference ("" for the default), and its agent's id and name ("" for plain Ask AI).</summary>
    public string Model { get; set; } = "";
    public string Agent { get; set; } = "";
    public string AgentName { get; set; } = "";
    /// <summary>The start of the last answer, for the list and its search.</summary>
    public string Preview { get; set; } = "";
    public int Count { get; set; }

    [JsonIgnore] public DateTime UpdatedUtc => AiMemory.Reference.AddSeconds(Updated);

    public SavedChat Copy() => (SavedChat)MemberwiseClone();
}

internal sealed class SavedMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    /// <summary>Screenshots that went with it (not kept).</summary>
    public int Images { get; set; }
}

/// <summary>A chat's file: the list entry and the conversation.</summary>
internal sealed class SavedChatFile
{
    public SavedChat Chat { get; set; } = new();
    public List<SavedMessage> Messages { get; set; } = new();
}

internal sealed class ChatStore
{
    public const int MaxChats = 200, MaxMessages = 400, MaxMessageLength = 200_000;

    public static ChatStore Shared { get; } = new();

    private readonly object gate = new();
    private List<SavedChat>? index;

    public static string Folder => Path.Combine(Settings.LocalDirectory, "ai-chats");
    private static string IndexFile => Path.Combine(Folder, "index.json");
    internal static string FileFor(Guid id) => Path.Combine(Folder, id.ToString().ToUpperInvariant() + ".json");

    public static double Now() => (DateTime.UtcNow - AiMemory.Reference).TotalSeconds;

    public event Action? Changed;

    /// <summary>Whether the index has been read (never at startup: the self-test checks it).</summary>
    public bool IsLoaded { get { lock (gate) return index != null; } }

    /// <summary>Forgets what was read; the next use reads the folder again (the self-test's "after a restart").</summary>
    public void Unload() { lock (gate) index = null; }

    /// <summary>Pinned first, then the most recently used.</summary>
    public List<SavedChat> List()
    {
        lock (gate) return Sorted(Loaded()).Select(c => c.Copy()).ToList();
    }

    public int Count { get { lock (gate) return Loaded().Count; } }

    /// <summary>Every word of `query` in the title, the agent's name or the preview.</summary>
    public List<SavedChat> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var all = List();
        if (words.Length == 0) return all;
        return all.Where(c => words.All(w => c.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || c.Preview.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                                             || c.AgentName.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
    }

    public SavedChat? Find(Guid id)
    {
        lock (gate) return Loaded().FirstOrDefault(c => c.Id == id)?.Copy();
    }

    /// <summary>A chat's messages, read from its file.</summary>
    public SavedChatFile? Load(Guid id)
    {
        lock (gate)
        {
            try
            {
                var file = FileFor(id);
                return File.Exists(file) ? JsonSerializer.Deserialize<SavedChatFile>(File.ReadAllText(file), Settings.Json) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
    }

    /// <summary>"What's the capital of France?\nAnd…" → the first line, at most 60 characters.</summary>
    public static string TitleFor(string firstQuestion)
    {
        var line = firstQuestion.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "New Chat";
        return line.Length > 60 ? line[..59].TrimEnd() + "…" : line;
    }

    /// <summary>Writes the conversation (new, or over its earlier version) and returns its list entry.</summary>
    public SavedChat Save(SavedChat chat, IReadOnlyList<ChatMessage> messages)
    {
        var entry = chat.Copy();
        var kept = messages.Skip(Math.Max(0, messages.Count - MaxMessages)).Select(m => new SavedMessage
        {
            Role = m.Role,
            Content = m.Content.Length > MaxMessageLength ? m.Content[..MaxMessageLength] : m.Content,
            Images = m.Images.Count + m.MissingImages,
        }).ToList();
        if (!entry.Renamed || entry.Title.Trim().Length == 0) entry.Title = TitleFor(kept.FirstOrDefault(m => m.Role == "user")?.Content ?? "");
        var last = kept.LastOrDefault(m => m.Role == "assistant" && m.Content.Trim().Length > 0)?.Content.Trim() ?? "";
        entry.Preview = (last.Length > 160 ? last[..160] : last).ReplaceLineEndings(" ");
        entry.Count = kept.Count;
        entry.Updated = Now();
        lock (gate)
        {
            var all = Loaded();
            all.RemoveAll(c => c.Id == entry.Id);
            all.Add(entry);
            WriteFile(FileFor(entry.Id), new SavedChatFile { Chat = entry, Messages = kept });
            Prune(all);
            WriteFile(IndexFile, all);
        }
        Changed?.Invoke();
        return entry.Copy();
    }

    public void Rename(Guid id, string title) => Edit(id, c => { c.Title = title.Trim(); c.Renamed = c.Title.Length > 0; });

    public void SetPinned(Guid id, bool pinned) => Edit(id, c => c.Pinned = pinned);

    /// <summary>For --snapshot: a chat as if last used `days` ago.</summary>
    internal void AgeForSnapshot(Guid id, double days) => Edit(id, c => c.Updated -= days * 86400);

    /// <summary>Changes a list entry, in the index and in the chat's own file (so a rebuilt index agrees).</summary>
    private void Edit(Guid id, Action<SavedChat> change)
    {
        lock (gate)
        {
            var all = Loaded();
            if (all.FirstOrDefault(c => c.Id == id) is not { } entry) return;
            change(entry);
            if (entry.Title.Length == 0 && Load(id) is { } own) entry.Title = TitleFor(own.Messages.FirstOrDefault(m => m.Role == "user")?.Content ?? "");
            if (Load(id) is { } file)
            {
                file.Chat = entry;
                WriteFile(FileFor(id), file);
            }
            WriteFile(IndexFile, all);
        }
        Changed?.Invoke();
    }

    public void Delete(Guid id)
    {
        lock (gate)
        {
            var all = Loaded();
            all.RemoveAll(c => c.Id == id);
            Remove(FileFor(id));
            WriteFile(IndexFile, all);
        }
        Changed?.Invoke();
    }

    /// <summary>Deletes every chat, or (keepPinned) all but the pinned ones. Returns how many went.</summary>
    public int DeleteAll(bool keepPinned)
    {
        int removed;
        lock (gate)
        {
            var all = Loaded();
            var gone = all.Where(c => !keepPinned || !c.Pinned).ToList();
            foreach (var c in gone) Remove(FileFor(c.Id));
            all.RemoveAll(gone.Contains);
            removed = gone.Count;
            WriteFile(IndexFile, all);
        }
        Changed?.Invoke();
        return removed;
    }

    // ---- Files -------------------------------------------------------------------------------------------

    private static IEnumerable<SavedChat> Sorted(IEnumerable<SavedChat> all) => all.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated);

    /// <summary>Over the limit: the least recently used unpinned chats go (pinned ones only when nothing else is left).</summary>
    private static void Prune(List<SavedChat> all)
    {
        while (all.Count > MaxChats)
        {
            var oldest = all.OrderBy(c => c.Pinned).ThenBy(c => c.Updated).First();
            all.Remove(oldest);
            Remove(FileFor(oldest.Id));
        }
    }

    private List<SavedChat> Loaded()
    {
        if (index != null) return index;
        try
        {
            if (File.Exists(IndexFile)) return index = JsonSerializer.Deserialize<List<SavedChat>>(File.ReadAllText(IndexFile), Settings.Json) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        // No index, or one that doesn't parse: rebuilt from the chats' own files.
        var rebuilt = new List<SavedChat>();
        try
        {
            if (Directory.Exists(Folder))
            {
                foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
                {
                    if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) continue;
                    try
                    {
                        if (JsonSerializer.Deserialize<SavedChatFile>(File.ReadAllText(file), Settings.Json) is { } saved && saved.Chat.Id == id) rebuilt.Add(saved.Chat);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return index = rebuilt;
    }

    private static void WriteFile<T>(string path, T value)
    {
        try
        {
            EnsureFolder();
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Settings.Json));
            AiMemory.OwnerOnly(tmp); // before it takes the real name, so a chat is never readable by others
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Remove(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The folder, for this account only (inheritance off; what's created inside inherits that).</summary>
    private static void EnsureFolder()
    {
        if (Directory.Exists(Folder)) return;
        Directory.CreateDirectory(Folder);
        try
        {
            var me = WindowsIdentity.GetCurrent().User;
            if (me == null) return;
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(Folder).SetAccessControl(security);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or PrivilegeNotHeldException or PlatformNotSupportedException or IOException or InvalidOperationException) { }
    }
}
