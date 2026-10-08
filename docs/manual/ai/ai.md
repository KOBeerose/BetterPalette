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
- From any search, press [[⇥]], or pick **Ask AI "your text"** at the bottom of the list.

![Ask AI, waiting for a question](../images/ai/ask-ai.png)

| Keys | Action |
|---|---|
| [[↵]] | Send |
| [[⌘↵]] | Copy the answer |
| [[⇧↵]] | Paste the answer into the app you were in |
| [[⌘N]] | New chat |

Answers stream in as they're written. The bottom-left pill shows which provider is answering.

## Saved chats, models and the translator (Windows)

These are on Windows first; the Mac will follow.

- **Chats are kept.** When an answer ends, the conversation is saved on the PC, for your account only (`%LOCALAPPDATA%\BetterPalette\ai-chats`, never in settings backups; screenshots aren't kept). **AI Chats**, or Ctrl+H in a chat, lists them: type to search, ↵ opens one, Ctrl+R renames, Ctrl+P pins, Ctrl+D deletes, Ctrl+N starts a new chat. At most 200 are kept; the oldest unpinned go first. Turn it off in Settings → AI → Keep chat history.
- **Ask again and copy code.** Ctrl+R regenerates the last answer. Code blocks are numbered ("code 1 · python"); Ctrl+Shift+C copies the block, or lets you choose when there are several.
- **Pick a model.** Ctrl+M in a chat lists the default model, the other models you named in Settings → AI → More models, and the models of your other providers (Settings → AI → Other providers: each has its own address, models and key). You can also type any model name. In an agent's or an AI command's Model box, write a model of another provider as `model@Name`.
- **Check the connection.** Settings → AI → Check sends one tiny request and says whether the address, the model and the key work, or shows the provider's error.
- **Translate.** The **Translate** command opens a translator: type or paste text and its translation appears when you pause. ↵ copies it, Ctrl+↵ pastes it into the app you were in, Tab goes through your languages, Ctrl+L lists every language, and ↵ on an empty field translates the clipboard. **Translate Selection** opens it on the text you selected. The text goes to your AI provider. Under each text you see how many words and characters it has. The language you translate from is detected unless you pick one with Ctrl+P. **Swap Languages** (Ctrl+S) puts the translation in the field and translates it back the other way.

## AI commands on selected text

Select text in any app, open the palette and type the command's name. The answer streams in, and [[⇧↵]] replaces your selection with it.

The defaults are Fix Spelling and Grammar, Improve Writing, Make Shorter, Make More Professional, Summarize, Explain, Translate to English and Translate to French. Edit their instructions, remove them or add your own under **Settings → AI → AI Commands on selected text**. Each one is a command, so it can have an alias and a hotkey.

Instructions can use [snippet placeholders](../core-features/snippets.md#placeholders) such as `{clipboard}` or `{date}`. Put `{selection}` where the selected text should go (`Reply to this email: {selection}`); without it, the text is added after the instructions.

On Windows, `{argument name=tone options="formal, casual"}` asks you in the palette before the command runs, each command can have its own model (its **Model** box in Settings), an instruction that reads `{clipboard}` and not `{selection}` runs without a selection, and **Create AI Command** adds a command from the palette: a name, then the instruction.

## Agents

An agent is an AI command with its own standing instructions. Add one under **Settings → AI → Agents**:

- **Name**, which is also the command you type;
- **Instructions**;
- **Model**, if it should use a different model from the provider's default;
- **Can load skills** and **Can use MCP tools**.

Run it like any command, or give it an alias or hotkey in **Settings → Commands & Hotkeys**.

## Skills

Skills are folders with a `SKILL.md` file whose front matter has a `name` and a `description`, the convention Claude and other agents use. BetterPalette looks in:

- `~/.claude/skills`
- `~/.config/agents/skills`
- `~/.agents/skills`
- any folder you add in **Settings → AI → Skills**

Ask AI sees each skill's name and description, and loads the full file only when it needs it, through a built-in `load_skill` tool. That tool only reads the skill's file, so it doesn't ask for approval. Switch individual skills off in the same section.

## MCP servers

MCP servers give Ask AI tools: reading files, querying a service, and so on. BetterPalette supports local (stdio) servers.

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

> **Note:** Servers asking the client for things such as sampling aren't supported. On the Mac, neither are remote (HTTP) servers.

### Remote servers (Windows)

**Add remote server** takes a URL instead of a command. BetterPalette speaks streamable HTTP and falls back to the older HTTP+SSE transport when the server only has that. Add the headers the server wants (`Authorization` and its value, for instance) under the URL: they're kept in `secrets.dat`, shown by name only, and sent to that server alone. **Connect** shows whether it answered, over which transport, and its tools.

#### Signing in (OAuth)

Some servers ask you to sign in instead of taking a token in a header. When one does, its card says **Needs sign-in**. Click **Sign in**: your browser opens on the server's sign-in page, and once you approve, Windows hands the answer back to BetterPalette (allow it to open). The card then says **Signed in**, and the status line "Connected · … · signed in".

- BetterPalette registers itself with the server, so there's nothing to set up. A server that doesn't allow that needs a client ID you registered yourself: type it (and its secret, if it has one) under **OAuth client ID** on the card. Register the redirect `betterpalette://oauth/mcp`, or `http://127.0.0.1/callback` and tick **127.0.0.1 redirect**.
- The sign-in is renewed by itself. If the server stops accepting it, the card says **Needs sign-in** again.
- **Sign out** forgets the sign-in on this PC and tells the server to cancel it.
- Tokens are kept in `secrets.dat`, encrypted for your Windows account. They're never in `settings.json`, in an export or in a settings backup, and they're sent only to that server's address.
- If your organization limits which MCP servers you can use, a server that isn't allowed can't be signed in to.

## Screen awareness

Three commands send a picture of your screen with your question:

- **Ask AI About Screen Area**: drag out an area;
- **Ask AI About Front Window**;
- **Ask AI About Screen**: the whole screen.

The picture goes only to your provider, which needs a vision-capable model. The first capture asks for Screen Recording permission.

## Personalization and memory

Under **Settings → AI → Personalization**:

- **About you**: a few lines the AI always knows, such as your job, your city or how brief you like answers.
- **Let AI remember things you tell it**: off by default. When it's on, saying "remember that I prefer metric units" in Ask AI saves that fact. Facts are kept in `ai-memory.json` (owner-only, not backed up), listed in Settings, and can be deleted there.

## Elsewhere in the app

Your provider also answers [translation cards](../core-features/calculator.md#translation) when on-device translation isn't available, **Ask AI for emoji** in the [emoji grid](../core-features/emoji-and-icons.md#emoji), and Raycast extensions that use AI ([Raycast Extensions](../extensions/extensions.md#ai-selection-and-the-menu-bar)).

> **Privacy:** Keep work secrets away from personal API keys. With Apple Intelligence or Ollama, nothing leaves the Mac.
