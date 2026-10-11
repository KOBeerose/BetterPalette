// Settings → AI → Projects (Windows first; AiProjects.cs): each project's name, instructions, working directory (its
// AGENTS.md and CLAUDE.md are read when a question is sent) and memory. The memory box writes ai-project-memory.json
// (owner-only, never backed up), not settings.json.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private SettingsCard ProjectsCard(SettingsData s)
    {
        var list = new StackPanel();
        foreach (var p in s.WindowsAiProjects)
        {
            var id = p.Id;
            void Edit(Action<AiProject> f) => Change(n => { if (n.WindowsAiProjects.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var found = AiProjects.FoundFiles(p);
            var directory = Box(p.Directory, t => ChangeAndRebuild(n => { if (n.WindowsAiProjects.FirstOrDefault(x => x.Id == id) is { } x) x.Directory = t.Trim(); }), mono: true);
            directory.Width = 420;
            var browse = Plain("Browse…", () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "The project's working directory" };
                if (dialog.ShowDialog(this) != true) return;
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var chosen = dialog.FolderName.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + dialog.FolderName[home.Length..] : dialog.FolderName;
                ChangeAndRebuild(n => { if (n.WindowsAiProjects.FirstOrDefault(x => x.Id == id) is { } x) x.Directory = chosen; });
            });
            browse.VerticalAlignment = VerticalAlignment.Top;
            var fields = Vertical(
                Caption("Name (also a command in root search: a new chat in the project)"), Box(p.Name, t => Edit(x => x.Name = t.Trim())),
                Caption("Instructions"), Box(p.Instructions, t => Edit(x => x.Instructions = t.Trim()), multiline: true),
                Caption("Working directory: its AGENTS.md and CLAUDE.md go with each question (at most 20,000 characters a file)"),
                Horizontal(directory, browse),
                Caption(p.Directory.Trim().Length == 0 ? "No working directory." : found.Count == 0 ? "No AGENTS.md or CLAUDE.md there." : "Found: " + string.Join(", ", found)),
                Caption("Memory (notes for this project; “remember …” in its chats adds here). Kept on this PC only, never in backups."),
                Box(ProjectMemory.Get(id), t => ProjectMemory.Set(id, t.Trim()), multiline: true));
            list.Children.Add(Row(fields, Glyph("", "Delete (its chats stay, without a project)", () =>
            {
                ProjectMemory.Forget(id);
                ChangeAndRebuild(n => n.WindowsAiProjects.RemoveAll(x => x.Id == id));
            })));
        }
        if (s.WindowsAiProjects.Count == 0) list.Children.Add(Caption("No projects yet."));
        return Card("Projects", "",
            "Chats grouped under a project with its own instructions, memory and working directory. Run the project's name to start a chat in it, or Ctrl+K → Project… in a chat to move it there.",
            "projects project chats group instructions memory working directory agents.md claude.md",
            Accent("Add project", () => ChangeAndRebuild(n => n.WindowsAiProjects.Add(new AiProject { Name = "New Project" }))),
            list);
    }
}
