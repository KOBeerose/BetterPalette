---
title: AI
order: 1
summary: Ask questions, rewrite selected text, run your own agents and give the model tools, using a provider you choose, or none at all.
---

# AI

AI is off until you pick a provider. Everything here goes to that provider and nowhere else.

## Choosing a provider

Open **Settings → AI** and pick a **Provider**:

| Provider | Where it runs | What you set |
|---|---|---|
| Apple Intelligence (on-device) | On this Mac. Free, and nothing leaves the machine | Nothing. The page shows whether it's ready (Apple Intelligence must be on, macOS 26) |
| Ollama (local) | On this Mac, with models you download from ollama.com | Base URL (`http://localhost:11434`) and model (`llama3.2` by default) |
| OpenAI-compatible | OpenAI, or any server with the same API, such as LM Studio | Base URL (`https://api.openai.com/v1`), model (`gpt-4o-mini`) and API key |
| Anthropic | Anthropic's API | Base URL, model and API key |
| Claude Code (your subscription), Windows | Your Claude plan, through the Claude Code CLI installed on the PC | Nothing: sign in once in a terminal with `claude`. Model `default` lets it choose (or `sonnet`, `opus`…) |
| Codex CLI (your subscription), Windows | Your ChatGPT plan, through the Codex CLI installed on the PC | Nothing: sign in once with `codex login`. Model `default` lets it choose |

**Save Key** stores the key in `secrets.json` in BetterPalette's data folder, owner-only and never backed up.

> **Note:** Apple's on-device model is good for quick answers and rewriting. Tools ([MCP](#mcp-servers)), [skills](#skills), [memory](#personalization-and-memory) and [images](#screen-awareness) need Anthropic, an OpenAI-compatible provider or Ollama.

### Your own subscription (Windows)

If your company already pays for Claude or ChatGPT seats, BetterPalette can answer through the **Claude Code** or **Codex** command-line tool you're signed in to, so you don't need an API key. Install the tool, sign in once in a terminal, then pick it in Settings → AI and press **Check**. The page says where it found the tool, or how to get it.

- The tool runs in an empty folder of BetterPalette's own, never in one of your projects, and with its tools switched off: it can't run commands, read or change files, browse the web or use your MCP servers. If it tries anyway, BetterPalette stops it and says so in the chat.
- Esc, a new chat or a new question stops it at once, along with anything it started.
- Each question takes a few seconds longer than with an API key, because the tool starts each time. Earlier turns of the chat are sent along with the question; screenshots aren't sent.
- MCP tools, skills and memory aren't available with these providers.
- An organization can allow or forbid them like the others (`claude-code` and `codex` in the allowed providers). They're refused when the organization forces its own AI endpoint.

![Settings → AI](../images/settings/ai.jpg)

## Ask AI

- Type `ai` or `ask` and a space, or run **Ask AI**.
- Type `ai` and press [[⇥]] (or a space), or pick **Ask AI "your text"** at the bottom of any search. [[⇥]] on other text opens the selected result instead, so a stray Tab never sends your search to AI.

![Ask AI, waiting for a question](../images/ai/ask-ai.png)

| Keys | Action |
|---|---|
| [[↵]] | Send |
| [[⌘↵]] | Copy the answer |
| [[⇧↵]] | Paste the answer into the app you were in |
| [[⌘N]] | New chat |
| [[⌘R]] | Ask again (regenerate the last answer) |
| [[⌘H]] | Your earlier chats |
| [[⌘M]] | Pick the model for this chat |
| [[⌘⇧C]] | Copy a code block |

Answers stream in as they're written. The bottom-left pill shows which provider is answering.

## Saved chats

When an answer ends, the conversation is saved on your computer, readable by you only: in `ai-chats` in BetterPalette's data folder on the Mac (owner-only files), in `%LOCALAPPDATA%\BetterPalette\ai-chats` on Windows. Chats are never in settings backups, and screenshots aren't kept (the chat says one was sent). The files are the same on both, so a chat folder copied from one opens on the other.

- **AI Chats**, or [[⌘H]] in a chat (Ctrl+H on Windows), lists them, pinned first, then Today, Yesterday and Earlier, with the selected chat beside the list. Type to search titles, answers and agents.

| Keys (Mac) | Windows | Action |
|---|---|---|
| [[↵]] | ↵ | Open the chat and carry on |
| [[⌘R]] | Ctrl+R | Rename |
| [[⌘P]] | Ctrl+P | Pin or unpin |
| [[⌃X]] | Ctrl+D | Delete |
| [[⌘N]] | Ctrl+N | New chat |
| [[Esc]] | Esc | Back to the chat you came from |

- At most 200 chats are kept, the oldest unpinned first, and 400 messages a chat. Turn saving off with **Settings → AI → Keep chat history**; **Delete All Chats…** is there too. Deleted chats go to the Trash.
- **Ask again.** [[⌘R]] in a chat (Ctrl+R) regenerates the last answer.
- **Copy code.** Code blocks are numbered ("code 1 · python"). [[⌘⇧C]] (Ctrl+Shift+C) copies the block, or lists them when there are several.
- **Save Question as AI Command…** in [[⌘K]] turns the chat's first question into an [AI command](#ai-commands-on-selected-text).

On Windows, chats also have:

- **Edit and ask again.** Ctrl+E puts your last question back in the field; change it and press ↵: that question and everything after it are replaced by the new answer. Ctrl+K → **Edit or Branch a Question…** lists every question: ↵ edits one, Ctrl+B starts a new chat from it (the original stays as it was). **Duplicate Chat** copies the whole conversation.
- **Find in a chat.** Ctrl+F: matches are highlighted as you type; ↵ or F3 goes to the next one, Shift+↵ to the previous one, Esc goes back to the chat.
- **Creativity and reasoning.** Ctrl+K → **Creativity…** and **Reasoning Effort…** set them for this chat, and they're saved with it. They're sent only where the provider takes them: an OpenAI-compatible provider gets `temperature` and `reasoning_effort`; Anthropic gets adaptive thinking at that effort (a thinking budget on older Claude models), and a temperature only on models that accept one and never together with thinking; Ollama gets the temperature only.
- **Archive and Recently Deleted.** In AI Chats, Ctrl+E archives a chat and Tab goes through the chats, **Archived** and **Recently Deleted**. Deleting a chat moves it to Recently Deleted, where it stays 30 days: ↵ restores it, Ctrl+D deletes it for good, Ctrl+Shift+D empties the list.
- **A model per feature.** Settings → AI → **Default models** sets the model Quick AI (Ask AI in the palette), the AI Chat window, AI commands and the Translator start with. A chat's own pick, an agent's model or an AI command's model still wins.
- **The AI Chat window.** Ctrl+J in a chat (**Move to Chat Window**) moves the conversation into a window of its own, even while an answer is being written; the **AI Chat** command opens it on a new chat. It lists your chats on the left (the same ones as AI Chats), has the model, creativity and reasoning at the top, a pin for **Always on top**, Edit and Branch on each question, Copy on each answer, Ctrl+F to find and Ctrl+N for a new chat. Enter sends; Shift+Enter adds a line. Closing it frees its memory; nothing of it is loaded until you open it.
- **Ask again with another model.** Ctrl+Shift+R (**Regenerate with Model…**) opens the model list; the one you pick writes the last answer again, replacing it, and stays the chat's model. In the chat window, the button next to Regenerate does the same.
- **Previous and next chat.** Ctrl+[ and Ctrl+] open the chat above or below this one in AI Chats (newest first; an archived chat steps through the archived ones), in a chat and in the chat window. From a new chat, Ctrl+] opens your newest one.
- **Headings and lists.** Answers show `#` headings in bold, `-`, `*` and `+` list items as bullets (indented by level) and `---` as a line. Numbered lists, tables and links stay as written.
- **Context.** **Send to AI Chat** (Ctrl+Shift+A) on a clipboard item or a file (in root search, Search Files or Search Screenshots) opens the chat with it waiting as a chip under the conversation: a text file's text (the first 60,000 characters), or a picture. In the chat window, **Attach…** does the same. Nothing is sent until you ask your question, ⌫ on an empty field (or Ctrl+K → Remove) takes a chip off, and only the chips' names are saved with the chat.

## Models and providers

- **Pick a model.** [[⌘M]] in a chat (Ctrl+M) lists the default model, the other models you named in **Settings → AI → More models**, Apple Intelligence when the Mac has it, and the models of your other providers. Type any other name to use it. The model you pick stays for the next chat.
- **Other providers.** **Settings → AI → Add Provider**: each has a name, a kind (Ollama, OpenAI-compatible or Anthropic), its own address, its models and its own key, kept in `secrets.json`. A local Ollama next to a hosted one, or a work and a personal account.
- In an agent's or an AI command's **Model** box, write a model of another provider as `model@Name` (`claude-sonnet-5-5@Work`), or `apple` for Apple's on-device model (Mac only).
- **Check** sends one tiny request and says whether the address, the model and the key work, or shows the provider's error. Each other provider has its own **Check**.
- **Ollama models** (Windows): with Ollama as the provider, or as one of the others, **Settings → AI → Ollama models** lists the models that Ollama has, with their size and quantization. Type a name from ollama.com/library (`llama3.2`, `qwen2.5-coder:7b`) and **Pull** to download it, with its progress (**Cancel** stops it). The trash button deletes a model from disk. It all goes through your Ollama's own API; Ollama does the download.

If your organization sets the provider, the endpoint or the model, the picker offers only what it allows ([Managed settings](../reference/managed-settings.md)).

## Translator

The **Translate** command opens a translator: type or paste text and its translation appears when you pause. **Translate Selection** opens it on the text you selected. On the Mac, Apple's on-device translation answers first (languages from System Settings → General → Language & Region → Translation Languages), then your AI provider; on Windows, your AI provider.

| Keys (Mac) | Windows | Action |
|---|---|---|
| [[↵]] | ↵ | Copy the translation; on an empty field, translate the clipboard |
| [[⌘↵]] | Ctrl+↵ | Paste it into the app you were in |
| [[⇥]] | Tab | Next of your languages |
| [[⌘L]] | Ctrl+L | Every language; the one you pick comes first next time |
| [[⌘⇧V]] | Ctrl+Shift+V | Translate the clipboard |
| [[⌘⇧C]] | Ctrl+Shift+C | Copy the original and the translation |
| — | Ctrl+P | The language to translate from (Detect by default; Windows) |
| — | Ctrl+S | Swap Languages: translate the translation back (Windows) |
| — | Ctrl+Shift+A | Continue in AI Chat: a new chat with the original and the translation as context (Windows) |

Your languages are `translatorLanguages` in the settings file, shared by both apps. On Windows the translator also shows how many words and characters each text has.

## AI commands on selected text

Select text in any app, open the palette and type the command's name. The answer streams in, and [[⇧↵]] replaces your selection with it.

The defaults are Fix Spelling and Grammar, Improve Writing, Make Shorter, Make More Professional, Summarize, Explain, Translate to English and Translate to French. Edit their instructions, remove them or add your own under **Settings → AI → AI Commands on selected text**. Each one is a command, so it can have an alias and a hotkey.

Instructions can use [snippet placeholders](../core-features/snippets.md#placeholders) such as `{clipboard}` or `{date}`. Put `{selection}` where the selected text should go (`Reply to this email: {selection}`); without it, the text is added after the instructions.

- `{argument name=tone options="formal, casual"}` asks you in the palette before the command runs (and before the selection is read): options are rows, a `default=` is filled in.
- Each command can have its own model: its **Model** box in Settings, empty for the default, `model@Name` for [another provider](#models-and-providers).
- An instruction that reads `{clipboard}` and not `{selection}` runs without a selection (`Summarize {clipboard}`).
- **Create AI Command** adds a command from the palette: a name, then the instruction.

On Windows, each command in Settings also has:

- **Quick Fix in place**: the answer replaces your selection straight away, without the palette opening. A note says the command is working; when the answer arrives it's pasted over the selection and your clipboard is put back. Ctrl+Z in the app undoes it. If the provider fails, nothing is pasted and the note says why.
- **Creativity** and **Reasoning**, as for a chat, used every time the command runs.

The answer of a command that opens the palette shows what it changed in your selection: removed words struck through in red, added words in green, and a count underneath. Ctrl+Shift+H switches between that and the answer as it is (remembered; also **Settings → AI → Show what changed**). Copy and Replace Selection always use the answer as it is.

## Agents

An agent is an AI command with its own standing instructions. Add one under **Settings → AI → Agents**:

- **Name**, which is also the command you type;
- **Instructions**;
- **Model**, if it should use a different model from the provider's default;
- **Can load skills** and **Can use MCP tools**.

Run it like any command, or give it an alias or hotkey in **Settings → Commands & Hotkeys**.

On Windows, an agent also has:

- **Reasoning**: its reasoning effort, used when the chat hasn't picked one.
- **Only some MCP tools**: tick it to choose which servers the agent may use, each with all its tools or only the ones you tick. A server's tools are listed once it has run (**List tools** starts it). A server you don't tick is never offered to the agent.
- **Switch agent in a chat**: Ctrl+G in a chat lists **No agent** and your agents; the one you pick answers from your next question, and the conversation stays. The AI Chat window has the same choice at the top.
- **Always offered**: built-in tools (`@clipboard`, `@files`, `@snippets`, `@quicklinks`) the agent gets in every chat, as if you'd mentioned them.

### Built-in agents (Windows)

Three agents come with the app and are listed with yours once AI is set up:

| Agent | What it's for | Tools |
|---|---|---|
| **Writer** | Drafts, rewrites, emails: your tone, plain words, the improved text first | `@snippets`, `@clipboard`, skills; no MCP tools |
| **Coder** | Working code first, then a short explanation; points out bugs and edge cases | `@files`, `@clipboard`, skills and MCP tools; medium reasoning |
| **Researcher** | Breaks a question down, looks things up, says where each fact came from | `@files`, `@quicklinks`, `@clipboard`, skills and MCP tools; high reasoning |

They can't be changed. **Settings → AI → Built-in agents → Edit a Copy** makes an agent of your own with the same instructions and tools, which you can then change; while one of your agents has a built-in agent's name, yours is listed instead. Your own agents are never changed or replaced. The switch on that card hides all three.

## Projects (Windows)

A project groups chats that share instructions, a memory and a working directory. Add one under **Settings → AI → Projects**:

- **Name**, which is also a command in root search: it starts a new chat in the project;
- **Instructions**, told to the AI in each of its chats;
- **Working directory**: its `AGENTS.md` and `CLAUDE.md`, the files coding agents read, go with each question (the first 20,000 characters of each, 30,000 in all). They're read when you send a question, so edits count straight away;
- **Memory**: notes for the project. In a project's chat, "remember …" adds to it rather than to your own memory, and only that project's chats see it. It's kept on this computer only, never in settings backups.

In a chat, [[⌘K]] → **Project…** (Ctrl+K on Windows) moves it into a project or out of one; Ctrl+N keeps you in the project. AI Chats shows each chat's project and finds chats by its name; the AI Chat window has a project box at the top.

## Scheduled prompts (Windows)

A scheduled prompt is a question BetterPalette asks for you, **once**, **every hour** or **every day**, while it's running. Add one under **Settings → AI → Scheduled prompts**: a name, the prompt, how often, and the first time (as `2026-10-15 09:00`; every day keeps that time, every hour that minute). `{date}`, `{time}` and the other date placeholders work in the prompt; `{clipboard}` and `{selection}` stay empty, since nobody is there.

Each answer is added to the prompt's own chat, named after it, in **AI Chats**, and a short note shows at the bottom of the screen (not a Windows notification). Each run is a fresh question: the chat's earlier answers aren't sent again. Answers are plain: no MCP tools, skills, memory or built-in tools, because nobody is there to approve a tool call.

If BetterPalette wasn't running (or the PC was asleep) when a prompt was due, it runs once when BetterPalette starts, as long as that was within the last day; it never catches up on a backlog. A prompt you've just added or changed waits for its next time. Nothing runs while AI isn't set up, while your organization's policy turns AI off or blocks the provider, or while **Keep chat history** is off. **Run Now** asks it straight away. With no scheduled prompts, nothing runs in the background at all.

## Skills

Skills are folders with a `SKILL.md` file whose front matter has a `name` and a `description`, the convention Claude and other agents use. BetterPalette looks in:

- `~/.claude/skills`
- `~/.config/agents/skills`
- `~/.agents/skills`
- any folder you add in **Settings → AI → Skills**

Ask AI sees each skill's name and description, and loads the full file only when it needs it, through a built-in `load_skill` tool. That tool only reads the skill's file, so it doesn't ask for approval. Switch individual skills off in the same section.

## MCP servers

MCP servers give Ask AI tools: reading files, querying a service, and so on. BetterPalette supports local (stdio) servers and [remote ones](#remote-servers).

- **Add Server**, then set its command (`npx`, `uvx`, `node` or a path), arguments and environment, and switch it on.
- **Import from Claude Desktop** copies the servers from Claude Desktop's config.

A server starts the first time Ask AI needs it and stays up until you quit. Servers run as you, unsandboxed, because they're your own commands. Environment values, which often hold tokens, are kept in `secrets.json`, not in the settings file.

Before each tool call, the palette asks:

| Keys | Answer |
|---|---|
| [[↵]] | Allow this call |
| [[⌘↵]] | Always allow this tool |
| [[Esc]] | Deny |

**Ask before each tool call** can be switched off, and **Reset** clears the tools you always allowed.

> **Note:** Servers asking the client for things such as sampling aren't supported.

### The catalog, instructions and Ask commands (Windows)

- **Add from catalog…** lists popular servers (GitHub, Linear, Notion, Sentry, Atlassian, Stripe, Filesystem, Fetch, Playwright and more). Picking one adds it filled in and switched off, and says what it still needs: a header, an environment variable or a sign-in. The list ships with BetterPalette; nothing is downloaded to show it.
- **Instructions** on a server's card are added to what the AI is told, only when that server's tools are offered ("Use the docs server for anything about our API").
- Each server you switch on gets an **Ask <server>** command in root search: a chat that only has that server's tools.
- **Stop** on a server's card ends it now (a local server's process, or a remote server's connection), and Ask AI doesn't start it again until you press **Restart** or **Connect**, or start BetterPalette again. **Restart** ends it and starts it afresh with its current settings. The line under the server's name says which: Running, Connected, or Stopped.

### Remote servers

**Add Remote Server** (Windows: **Add remote server**) takes a URL instead of a command. BetterPalette speaks streamable HTTP and falls back to the older HTTP+SSE transport when the server only has that. Redirects aren't followed. Add the headers the server wants (`Authorization` and its value, for instance) under the URL: they're kept in `secrets.json` on the Mac and `secrets.dat` on Windows, shown by name only, and sent to that server alone. **Connect** shows whether it answered, over which transport, and a line for each tool.

#### Signing in (OAuth)

Some servers ask you to sign in instead of taking a token in a header. When one does, its row says **Needs sign-in**. Click **Sign In**: your browser opens on the server's sign-in page, and once you approve, the browser hands the answer back to BetterPalette (allow it to open). The row then says **Signed in**, and the status line "Connected · … · signed in".

- BetterPalette registers itself with the server, so there's nothing to set up. A server that doesn't allow that needs a client ID you registered yourself: type it (and its secret, if it has one) in **Client ID** on the row. Register the redirect `betterpalette://oauth/mcp`, or `http://127.0.0.1/callback` (any port) and tick **127.0.0.1 redirect**.
- The sign-in is renewed by itself. If the server stops accepting it, the row says **Needs sign-in** again.
- **Sign Out** forgets the sign-in on this computer and tells the server to cancel it.
- Tokens are kept in the secret store: `secrets.json` (owner-only) on the Mac, `secrets.dat` (encrypted for your account) on Windows. They're never in `settings.json`, in an export or in a settings backup, and they're sent only to that server's address.
- If your organization limits which MCP servers you can use (`AllowedMCPServers`, matched against a remote server's URL), a server that isn't allowed can't connect or be signed in to.

## Screen awareness

Three commands send a picture of your screen with your question:

- **Ask AI About Screen Area**: drag out an area;
- **Ask AI About Front Window**;
- **Ask AI About Screen**: the whole screen.

The picture goes only to your provider, which needs a vision-capable model. The first capture asks for Screen Recording permission.

On Windows, **Ask AI About Front Window** and **Ask AI About Screen** also read the window you were in, and show what they read as chips you can remove before you ask: the window's own text (through the accessibility interface; never a password field, a password manager or BetterPalette itself), or, when it's a browser (Edge, Chrome, Brave, Vivaldi, Arc, Firefox), the address and text of the tab you're on. Private windows (InPrivate, Incognito, Private Browsing) are never read. When it's File Explorer, the chip lists the files and folders you've selected there (their paths, sizes and dates, not what's in them; up to 200), or the folder it shows when nothing is selected. To send a file's contents, use **Send to AI Chat** on it.

## Built-in tools: @clipboard, @files, @snippets and @quicklinks (Windows)

Type **@clipboard** in a question to let the AI search what you copied ("@clipboard what was the flight number I copied this morning?"), **@files** to let it find files through Windows Search ("@files where's my 2026 budget?"), **@snippets** to let it read your snippets ("@snippets rewrite my email signature to be shorter") or **@quicklinks** to let it look through your quicklinks ("@quicklinks which one opens our wiki?"). They're offered only to the chat you mention them in, unless you switch them on for every chat in **Settings → AI → Built-in tools**. Each search asks first, like an MCP tool, while **Ask before each tool call** is on. The clipboard tool never sees items from password managers or apps you've told clipboard history to ignore, and isn't offered while clipboard history is off. The file tool sees names, folders, sizes and dates, not what's in the files. The snippets tool sees each snippet's name, keyword, tags and text as you saved it (placeholders such as `{clipboard}` aren't filled in, so it never reads your clipboard through them); the quicklinks tool sees names, keywords, tags and links. Each search returns at most 20 entries.

## Personalization and memory

Under **Settings → AI → Personalization**:

- **About you**: a few lines the AI always knows, such as your job, your city or how brief you like answers.
- **Let AI remember things you tell it**: off by default. When it's on, saying "remember that I prefer metric units" in Ask AI saves that fact. Facts are kept in `ai-memory.json` (owner-only, not backed up), listed in Settings, and can be deleted there.

## Elsewhere in the app

Your provider also answers [translation cards](../core-features/calculator.md#translation) when on-device translation isn't available, **Ask AI for emoji** in the [emoji grid](../core-features/emoji-and-icons.md#emoji), and Raycast extensions that use AI ([Raycast Extensions](../extensions/extensions.md#ai-selection-and-the-menu-bar)).

> **Privacy:** Keep work secrets away from personal API keys. With Apple Intelligence or Ollama, nothing leaves the Mac.
