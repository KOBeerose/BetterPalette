// Self-test checks for AI projects (ROADMAP 6.13; AiProjects.cs, PaletteWindow.Projects.cs): the system prompt's part
// (instructions, memory, AGENTS.md and CLAUDE.md capped), the root command, moving a chat in and out of a project,
// AI Chats by project name, the chat window's project box, and "remember" writing to the project's memory, against
// scripts/fixtures/ai_chat_mock.py and ai_tools_mock.py on 127.0.0.1. Files in a temporary folder only.

using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ProjectChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("ai projects: instructions, memory and AGENTS.md / CLAUDE.md in the system prompt, capped", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "bp-project-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var project = new AiProject { Name = "Rocket", Instructions = "INSTR-MARK", Directory = dir };
            try
            {
                File.WriteAllText(Path.Combine(dir, "AGENTS.md"), "﻿Agents file AGENTS-MARK");
                File.WriteAllText(Path.Combine(dir, "CLAUDE.md"), "CLAUDE-START " + new string('x', 25_000));
                ProjectMemory.Set(project.Id, "- MEM-MARK");
                var text = AiProjects.SystemAddition(project);
                if (!text.Contains("project “Rocket”", StringComparison.Ordinal) || !text.Contains("INSTR-MARK", StringComparison.Ordinal) || !text.Contains("MEM-MARK", StringComparison.Ordinal)) return "name, instructions or memory";
                if (!text.Contains("From AGENTS.md in the project's working directory (" + dir + "):\nAgents file AGENTS-MARK", StringComparison.Ordinal)) return "AGENTS.md: " + text[..Math.Min(400, text.Length)];
                if (!text.Contains("From CLAUDE.md in the project's working directory (" + dir + "), the start only:\nCLAUDE-START", StringComparison.Ordinal)) return "CLAUDE.md not marked as cut";
                if (text.Length > AiProjects.MaxFiles + 1000 || text.Count(c => c == 'x') > AiProjects.MaxFile) return "not capped: " + text.Length;
                if (string.Join(",", AiProjects.FoundFiles(project)) != "AGENTS.md,CLAUDE.md") return "found files";
                if (!File.ReadAllText(ProjectMemory.FilePath).Contains("MEM-MARK", StringComparison.Ordinal)) return "memory file";
                ProjectMemory.Append(project.Id, "likes tea");
                ProjectMemory.Append(project.Id, "likes tea");
                if (ProjectMemory.Get(project.Id) != "- MEM-MARK\n- likes tea") return "append: " + ProjectMemory.Get(project.Id);
                var none = AiProjects.SystemAddition(new AiProject { Name = "Bare" });
                if (none != "\n\nThis chat belongs to the project “Bare”.") return "bare: " + none;
                return null;
            }
            finally
            {
                ProjectMemory.Forget(project.Id);
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        });

        Check("ai projects: root command, move a chat in and out, AI Chats by project, chat window, remember into the project (against the mocks)", () => ProjectsAgainstMocks(palette));
    }

    private static string? ProjectsAgainstMocks(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var tools = StartMock("ai_tools_mock.py");
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var timeout = TimeSpan.FromSeconds(40);
        var dir = Path.Combine(Path.GetTempPath(), "bp-project-" + Guid.NewGuid().ToString("N"));
        var project = new AiProject { Name = "Rocket", Instructions = "Be brief.", Directory = dir };
        ChatWindow? window = null;
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "AGENTS.md"), "Use MCP-INSTR-MARK in answers.");
            store.DeleteAll(keepPinned: false);
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.AiChatHistory = true;
            next.EscapeCloses = false;
            next.Agents = new();
            next.WindowsAiTools = new();
            next.WindowsMcpInstructions = new();
            next.WindowsAiProjects = new() { project };
            Settings.Update(next);
            palette.TestLeaveAi();

            // The root command opens a new chat in the project; its AGENTS.md goes with the question.
            var index = new CoreIndex();
            AiCatalog.Add(index, Settings.Data);
            index.FinishLoading();
            var hit = index.Query("rocket", 3).FirstOrDefault();
            if (hit?.Action != project.Action || hit.Subtitle != "AI Project") return "root command: " + hit?.Title;
            if (!palette.TestOpenAiProject(hit.Action) || palette.TestChat.Project?.Id != project.Id || palette.TestModeChip != "Rocket") return "opened: " + palette.TestModeChip;
            var chat = palette.TestChat;
            palette.TestSend("first");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 2 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("system-mark=yes", StringComparison.Ordinal)) return "project answer: " + chat.LastAnswer;
            var id = chat.Saved!.Id;
            if (store.Find(id) is not { ProjectName: "Rocket" } saved || saved.Project != project.Key) return "not saved with the project";
            if (store.Search("rocket").SingleOrDefault()?.Id != id) return "AI Chats by project name";
            // Ctrl+N keeps the project; then move the first chat out of it.
            palette.TestKey(Key.N, ModifierKeys.Control);
            if (chat.Project?.Id != project.Id) return "Ctrl+N left the project";
            if (!palette.OpenSavedChat(id) || chat.Project?.Id != project.Id) return "reopened without its project";
            if (!palette.TestRunAction("Project… (Rocket)") || palette.TestAiView != "Projects") return "picker: " + string.Join(", ", palette.TestAiActions());
            var rows = palette.TestAiRows();
            if (rows.Count != 2 || !rows[0].StartsWith("No project", StringComparison.Ordinal) || !rows[1].EndsWith("| Current", StringComparison.Ordinal)) return "rows: " + string.Join(" ; ", rows);
            palette.TestSelect(0);
            palette.TestKey(Key.Enter);
            if (chat.Project != null || store.Find(id)?.ProjectName != "" || palette.TestAiView != "Chat") return "taken out";
            palette.TestSend("second");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 4 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("system-mark=no", StringComparison.Ordinal)) return "after: " + chat.LastAnswer;

            // The chat window's project box.
            palette.TestLeaveAi();
            window = ChatWindow.Open(chatId: id, show: false);
            window.SetProject(project);
            if (window.Chat.Project?.Id != project.Id || store.Find(id)?.ProjectName != "Rocket") return "window: project not set or saved";
            window.Close();
            window = null;

            // "remember" in a project's chat goes to the project's memory, and only its chats see it.
            if (tools is { } t)
            {
                next = Settings.Data.Clone();
                next.AiBaseUrl = $"http://127.0.0.1:{t.Port}/v1";
                next.AiModel = "mock";
                next.AiMemory = true;
                next.McpConfirm = false;
                Settings.Update(next);
                int globalBefore = AiMemory.Shared.Facts.Count;
                var inProject = new AiChat { Project = project };
                if (!Pump(inProject.Send("remember that I like tea", () => { }), timeout) || !inProject.LastAnswer.Contains("Remembered for Rocket: BP likes tea", StringComparison.Ordinal)) return "remember: " + inProject.LastAnswer;
                if (!ProjectMemory.Get(project.Id).Contains("BP likes tea", StringComparison.Ordinal) || AiMemory.Shared.Facts.Count != globalBefore) return "the fact went to the wrong memory";
                var ask = new AiChat { Project = project };
                if (!Pump(ask.Send("what do I like?", () => { }), timeout) || !ask.LastAnswer.Contains("fact=True", StringComparison.Ordinal)) return "the project's chat: " + ask.LastAnswer;
                var outside = new AiChat();
                bool globalHasIt = AiMemory.Shared.Facts.Any(f => f.Text.Contains("BP likes tea", StringComparison.Ordinal)); // an earlier test's fact would blur it
                if (!globalHasIt && (!Pump(outside.Send("what do I like?", () => { }), timeout) || !outside.LastAnswer.Contains("fact=False", StringComparison.Ordinal))) return "another chat saw it: " + outside.LastAnswer;
            }
            Notes["projects"] = "AGENTS.md / CLAUDE.md capped, move in and out, project memory";
            return null;
        }
        finally
        {
            window?.Close();
            palette.TestLeaveAi();
            store.DeleteAll(keepPinned: false);
            ProjectMemory.Forget(project.Id);
            Settings.Update(before);
            StopMock(mock);
            if (tools is { } t2) StopMock(t2.Process);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}
