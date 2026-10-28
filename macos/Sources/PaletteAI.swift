// Ask AI in the palette (ROADMAP 5.3, 5.6, 5.12, 5.18; ported from the Windows build's PaletteWindow.Chats.cs,
// PaletteWindow.Ai.cs and PaletteWindow.Translate.cs). The other views live inside Mode.ai rather than as modes of
// their own, so the rest of the palette only knows a few hooks (enter resets the view, refresh asks refreshAI for
// rows, layoutContent shows the list or the conversation, handleKey asks handleAIKey first):
//   chat       the conversation in the detail pane, saved to the chat list (ChatStore.swift) when an answer ends;
//   history    "AI Chats": the saved conversations, searched as you type, the selected one previewed beside the
//              list. ↵ opens, ⌘R renames, ⌘P pins, ⌃X deletes, ⌘N starts a new chat. ⌘H from a chat;
//   models     the model for this chat (⌘M): the default, the main provider's other models, Apple's on-device model,
//              the other providers' models, or any name you type;
//   translate  the Translator: type or paste text and it's translated when you pause (Translator.swift: Apple's
//              on-device translation first, else your AI provider). ↵ copies, ⌘↵ pastes, ⇥ goes through your
//              languages, ⌘L lists every language, ↵ on an empty field (or ⌘⇧V) translates the clipboard;
//   languages  the translator's target, the one picked put first in `translatorLanguages`.
// The lists are rows in the custom-drawn results list, like every other list. Also here: Regenerate (⌘R), numbered
// code blocks with Copy Code Block (⌘⇧C), AI commands with {argument}s and their own model, Create AI Command and
// Save Question as AI Command…. Keys are Windows' with ⌘ for Ctrl, except Delete: ⌃X, as everywhere on the Mac.

import AppKit
import Carbon.HIToolbox

enum AIView {
    case chat, history, models, translate, languages
    var isList: Bool { self == .history || self == .models || self == .languages }
}

extension Palette {
    // MARK: Views

    /// The conversation, from wherever the palette is (another mode, or one of Ask AI's other views).
    func enterChat() {
        if mode != .ai { enter(.ai) } else if aiView != .chat { showAIView(.chat) }
    }

    /// Switches Ask AI to one of its views. `back`: where Esc returns (with the text that was typed there).
    func showAIView(_ view: AIView, back: AIView? = nil, query text: String? = nil) {
        let draft = mode == .ai ? query : ""
        if mode != .ai { enter(.ai) }
        aiView = view
        aiViewBack = back
        if back != nil { aiDraft = draft }
        closeActions()
        switch view {
        case .history: modeChip.stringValue = "AI Chats"; field.placeholderString = "Search chats…"
        case .models: modeChip.stringValue = "Model"; field.placeholderString = "Pick a model, or type its name…"
        case .translate: modeChip.stringValue = "Translate"; field.placeholderString = translatePlaceholder
        case .languages: modeChip.stringValue = "Translate into"; field.placeholderString = "Search languages…"
        case .chat: modeChip.stringValue = chat.agent?.name ?? Mode.ai.title; field.placeholderString = Mode.ai.placeholder
        }
        field.stringValue = text ?? ""
        field.currentEditor()?.moveToEndOfDocument(nil)
        layoutContent()
        refresh()
        // The picker opens on the model in use.
        if view == .models, let current = results.rows.firstIndex(where: { $0.accessory == "Current" }), current > 0 {
            results.selected = current
            selectionChanged()
        }
    }

    /// Esc (or ⌫ on an empty field) in a list opened from a chat or the translator: back there, with what was typed.
    func leaveAIList() {
        let back = aiViewBack ?? .chat
        showAIView(back, query: aiDraft)
        if back == .translate { translateNow() }
    }

    /// Rows for the current view (Palette.refresh's `.ai` case).
    func refreshAI() {
        hits = []
        switch aiView {
        case .chat: results.rows = []; renderChat()
        case .history: refreshChatHistory()
        case .models: refreshModels()
        case .languages: refreshLanguages()
        case .translate: results.rows = []; translateTyped(); renderTranslator()
        }
    }

    /// Keys in Ask AI's views: nil for the palette's usual handling, true when done here.
    func handleAIKey(_ key: Int, _ flags: NSEvent.ModifierFlags) -> Bool? {
        guard mode == .ai else { return nil }
        switch aiView {
        case .chat:
            if flags == .command, key == kVK_ANSI_M { if !Settings.shared.policy.locksAIModel { showAIView(.models, back: .chat) }; return true }
            return nil
        case .translate:
            if key == kVK_Tab, flags.isEmpty || flags == .shift { cycleLanguage(flags == .shift ? -1 : 1); return true }
            if flags == .command, key == kVK_ANSI_N || key == kVK_ANSI_M { return true } // New Chat belongs to the conversation
            return nil
        case .history, .models, .languages:
            if aiViewBack != nil, !Settings.shared.data.escapeCloses, key == kVK_Escape || (key == kVK_Delete && query.isEmpty && flags.isEmpty) {
                leaveAIList()
                return true
            }
            if flags == .command, key == kVK_ANSI_N, aiView == .history { startNewChat(); return true }
            if flags == .command, key == kVK_ANSI_M { return true }
            return nil
        }
    }

    /// What the footer's left pill says in Ask AI.
    var aiFooter: String {
        switch aiView {
        case .history: return hits.isEmpty ? "AI Chats" : "\(hits.count) chat\(hits.count == 1 ? "" : "s")"
        case .models: return "The model for this chat"
        case .languages: return "\(hits.count) language\(hits.count == 1 ? "" : "s")"
        case .translate: return translateFooter
        case .chat:
            if chat.pendingApproval != nil { return "AI · waiting for your OK to run a tool" }
            if chat.isStreaming { return "AI · answering…" }
            let s = Settings.shared.data
            return chat.model.trimmingCharacters(in: .whitespaces).isEmpty ? "AI · \(s.aiProvider.label)" : "AI · " + AIModels.describe(chat.model, s)
        }
    }

    /// The root commands this file adds; false when `action` isn't one.
    func openAIExtra(_ action: String) -> Bool {
        switch action {
        case "cmd:ai-chats": showAIView(.history)
        case "cmd:translate": openTranslator()
        case "cmd:translate-selection": translateSelection()
        case "cmd:aicmd-create": createAICommand()
        default: return false
        }
        return true
    }

    // MARK: Actions

    /// Actions in Ask AI. In the chat, index 0 runs on ↵, 1 on ⌘↵, 2 on ⇧↵ as everywhere.
    func aiActions() -> [PaletteAction] {
        switch aiView {
        case .history: return chatHistoryActions()
        case .models: return modelActions()
        case .languages: return languageActions()
        case .translate: return translateActions()
        case .chat: break
        }
        let answer = chat.lastAnswer
        var list = [
            PaletteAction(title: "Send", shortcut: "↵") { [unowned self] in self.sendAI(self.query) },
            PaletteAction(title: "Copy Answer", shortcut: "⌘↵") { [unowned self] in if !answer.isEmpty { self.copy(answer) } },
            PaletteAction(title: aiReplacesSelection ? "Replace Selection" : "Paste Answer", shortcut: "⇧↵") { [unowned self] in if !answer.isEmpty { self.paste(answer) } },
            PaletteAction(title: "New Chat", shortcut: "⌘N") { [unowned self] in self.newChat() },
        ]
        if !chat.isStreaming, chat.messages.contains(where: { $0.role == "user" }) {
            list.append(PaletteAction(title: "Regenerate Answer", shortcut: "⌘R") { [unowned self] in self.regenerateAnswer() })
        }
        let blocks = AIChat.codeBlocks(answer)
        if blocks.count == 1 {
            list.append(PaletteAction(title: "Copy Code Block", shortcut: "⌘⇧C") { [unowned self] in self.copy(blocks[0].text, label: "Copied the code") })
        } else if blocks.count > 1 {
            // Several: ⌘⇧C opens this list on them, numbered as in the answer.
            list.append(PaletteAction(title: "Copy Code…", shortcut: "⌘⇧C") { [unowned self] in
                self.openActions()
                self.actionPanel.filter = "code block"
            })
            for (i, block) in blocks.enumerated() {
                list.append(PaletteAction(title: "Copy Code Block \(i + 1)" + (block.language.isEmpty ? "" : " · " + block.language), shortcut: "") { [unowned self] in
                    self.copy(block.text, label: "Copied the code")
                })
            }
        }
        list.append(PaletteAction(title: "Chat History", shortcut: "⌘H") { [unowned self] in self.showAIView(.history, back: .chat) })
        if !Settings.shared.policy.locksAIModel {
            list.append(PaletteAction(title: "Change Model… (\(chat.modelLabel(Settings.shared.data)))", shortcut: "⌘M") { [unowned self] in self.showAIView(.models, back: .chat) })
        }
        if let saved = chat.saved {
            list.append(PaletteAction(title: "Rename Chat…", shortcut: "") { [unowned self] in self.renameChat(saved, after: .chat) })
            list.append(PaletteAction(title: saved.pinned ? "Unpin Chat" : "Pin Chat", shortcut: "") { [unowned self] in
                ChatStore.shared.setPinned(saved.id, !saved.pinned)
                self.syncSaved(saved.id)
                self.showStatus(saved.pinned ? "Unpinned" : "Pinned in AI Chats", .success)
            })
            list.append(PaletteAction(title: "Delete Chat", shortcut: "") { [unowned self] in self.deleteChat(saved.id); self.renderChat() })
        }
        if !aiReplacesSelection, let first = chat.messages.first(where: { $0.role == "user" }) {
            list.append(PaletteAction(title: "Save Question as AI Command…", shortcut: "") { [unowned self] in self.createAICommand(prompt: first.content) })
        }
        return list
    }

    // MARK: The conversation

    func sendAI(_ text: String) {
        let prompt = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !prompt.isEmpty else { return }
        guard Settings.shared.data.aiProvider != .none || !chat.model.isEmpty || !(chat.agent?.model.isEmpty ?? true) else { hide(); onOpenSettings(); return }
        enterChat()
        field.stringValue = ""
        chat.send(prompt) { [weak self] in self?.chatUpdate() }
        renderChat()
    }

    /// Each streamed chunk, tool step and the end: redraw, and save the conversation once the answer is in.
    func chatUpdate() {
        if mode == .ai { renderChat() } else { updateFooter() }
        saveChatIfDone()
    }

    /// New Chat (⌘N): the model you picked stays for the next chat, and so does the agent.
    func newChat() {
        let model = chat.model
        chat.reset()
        chat.model = model
        aiReplacesSelection = false
        renderChat()
    }

    /// New Chat from the chat list: plain Ask AI.
    func startNewChat() {
        if chat.agent != nil { chat.reset(); chat.agent = nil } else { newChat() }
        aiReplacesSelection = false
        showAIView(.chat)
    }

    /// Plain Ask AI after an agent chat: drop the agent (and its conversation).
    func leaveAgent() {
        guard chat.agent != nil else { return }
        chat.reset()
        chat.agent = nil
    }

    func regenerateAnswer() {
        chat.regenerate { [weak self] in self?.chatUpdate() }
        renderChat()
    }

    /// Redraws the conversation (on each streamed chunk, at most ~30 times a second, never per keystroke).
    func renderChat() {
        guard aiView == .chat else {
            if aiView == .translate { renderTranslator() } else { updateFooter() }
            return
        }
        let out = NSMutableAttributedString()
        let body = NSFont.systemFont(ofSize: 13)
        if chat.messages.isEmpty {
            let s = Settings.shared.data
            let on = s.aiProvider != .none || !chat.model.isEmpty
            var hint = on ? "Ask anything with \(s.aiProvider == .none ? chat.modelLabel(s) : s.aiProvider.label). ↵ sends · ⌘↵ copies the answer · ⇧↵ pastes it · ⌘N starts over.\n⌘H opens your earlier chats · ⌘M picks the model · ⌘R asks again."
                : "AI is off. Pick a provider in Settings → AI (Ollama keeps everything on this Mac)."
            if let agent = chat.agent {
                let model = chat.model.isEmpty ? agent.model : AIModels.describe(chat.model, s)
                hint = "\(agent.name)\(model.isEmpty ? "" : " · " + model)\n\(agent.instructions.prefix(300))\n\n" + hint
            }
            if !chat.attachments.isEmpty { hint = "📎 Screenshot attached. Ask your question about it.\n\n" + hint }
            out.append(NSAttributedString(string: hint, attributes: [.font: body, .foregroundColor: NSColor.secondaryLabelColor]))
        }
        out.append(Self.transcript(chat.messages))
        if let ask = chat.pendingApproval {
            out.append(NSAttributedString(string: "Allow \(ask.title)?\n", attributes: [.font: NSFont.systemFont(ofSize: 13, weight: .semibold), .foregroundColor: NSColor.systemOrange]))
            out.append(NSAttributedString(string: ask.detail + "\n", attributes: [.font: NSFont.monospacedSystemFont(ofSize: 11, weight: .regular), .foregroundColor: NSColor.secondaryLabelColor]))
            out.append(NSAttributedString(string: "↵ Allow · ⌘↵ Always allow this tool · Esc Deny", attributes: [.font: body, .foregroundColor: NSColor.labelColor]))
        }
        detail.showAttributed(out, scrollToEnd: chat.isStreaming || chat.pendingApproval != nil)
        updateFooter()
    }

    /// Messages as the chat draws them: "You" / "AI" over each, Markdown inline, an answer's ``` blocks in the
    /// code font under "code n · language" (the number Copy Code Block uses).
    static func transcript(_ messages: [ChatMessage]) -> NSAttributedString {
        let out = NSMutableAttributedString()
        let body = NSFont.systemFont(ofSize: 13)
        let para = NSMutableParagraphStyle()
        para.paragraphSpacing = 6
        let captionStyle = NSMutableParagraphStyle()
        captionStyle.paragraphSpacingBefore = 4
        let secondary: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 11, weight: .medium), .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: captionStyle]
        func markdown(_ text: String) -> NSAttributedString {
            let md = (try? AttributedString(markdown: text, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace))).map { NSMutableAttributedString($0) }
                ?? NSMutableAttributedString(string: text)
            md.addAttributes([.foregroundColor: NSColor.labelColor, .paragraphStyle: para], range: NSRange(location: 0, length: md.length))
            md.enumerateAttribute(.font, in: NSRange(location: 0, length: md.length)) { value, range, _ in
                if value == nil { md.addAttribute(.font, value: body, range: range) }
            }
            return md
        }
        let code = NSMutableParagraphStyle()
        code.headIndent = 10
        code.firstLineHeadIndent = 10
        code.paragraphSpacing = 2
        for m in messages {
            let who = m.role == "user" ? "You" : "AI"
            let pictures = !m.images.isEmpty ? " · 📎 screenshot" : m.missingImages > 0 ? " · 📎 screenshot (not kept)" : ""
            out.append(NSAttributedString(string: who + pictures + "\n", attributes: [.font: NSFont.systemFont(ofSize: 12, weight: .semibold), .foregroundColor: NSColor.secondaryLabelColor]))
            let text = m.content.isEmpty && m.role == "assistant" ? "…" : m.content
            if m.role == "assistant", text.contains("```") {
                var n = 0
                let segments = AIChat.segments(text)
                for (i, segment) in segments.enumerated() {
                    if !segment.isCode {
                        out.append(markdown(segment.text.trimmingCharacters(in: CharacterSet(charactersIn: "\n"))))
                    } else if !segment.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        n += 1
                        out.append(NSAttributedString(string: "code \(n)" + (segment.language.isEmpty ? "" : " · " + segment.language) + "  ", attributes: secondary))
                        // "Copy": a link the detail pane copies instead of opening (DetailView.copyLinkPrefix); no view per block.
                        var copy = secondary
                        copy[.link] = DetailView.copyLinkPrefix + segment.text
                        out.append(NSAttributedString(string: "Copy", attributes: copy))
                        out.append(NSAttributedString(string: "\n", attributes: secondary))
                        out.append(NSAttributedString(string: segment.text, attributes: [.font: NSFont.monospacedSystemFont(ofSize: 12, weight: .regular), .foregroundColor: NSColor.labelColor,
                                                                                         .backgroundColor: NSColor.labelColor.withAlphaComponent(0.06), .paragraphStyle: code]))
                    } else { continue }
                    if i < segments.count - 1 { out.append(NSAttributedString(string: "\n")) }
                }
            } else {
                out.append(markdown(text))
            }
            out.append(NSAttributedString(string: "\n\n"))
        }
        return out
    }

    // MARK: Saving

    /// When an answer has ended: the conversation goes to the chat list (again, over its earlier version). Not
    /// while it streams or waits for a tool approval, not for an AI command's one-off answer, not with history off.
    func saveChatIfDone() {
        guard !chat.isStreaming, chat.pendingApproval == nil, !aiReplacesSelection, Settings.shared.data.aiChatHistory else { return }
        guard chat.messages.count >= 2, let last = chat.messages.last, last.role == "assistant", !last.content.isEmpty else { return }
        var entry = chat.saved ?? SavedChat()
        entry.model = chat.model.trimmingCharacters(in: .whitespaces)
        entry.agent = chat.agent?.id.uuidString ?? ""
        entry.agentName = chat.agent?.name ?? ""
        chat.saved = ChatStore.shared.save(entry, messages: chat.messages)
    }

    /// A saved chat back on screen: its messages (screenshots weren't kept), its model, and its agent if that still exists.
    @discardableResult
    func openSavedChat(_ id: UUID) -> Bool {
        guard let file = ChatStore.shared.load(id) else { showStatus("That chat's file is gone", .failure); return false }
        chat.load(file.messages.map { ChatMessage(role: $0.role == "assistant" ? "assistant" : "user", content: $0.content, missingImages: $0.images) })
        chat.attachments = []
        chat.agent = Settings.shared.data.agents.first { $0.id.uuidString == file.chat.agent.uppercased() }
        chat.model = file.chat.model
        chat.saved = ChatStore.shared.find(id) ?? file.chat
        aiReplacesSelection = false
        showAIView(.chat)
        return true
    }

    /// The chat on screen follows a rename or pin made in the list.
    private func syncSaved(_ id: UUID) {
        if chat.saved?.id == id { chat.saved = ChatStore.shared.find(id) }
    }

    private func deleteChat(_ id: UUID) {
        ChatStore.shared.delete(id)
        chatPreview = nil
        guard chat.saved?.id == id else { return }
        let agent = chat.agent
        chat.reset() // the deleted conversation doesn't stay on screen (it would be saved again)
        chat.agent = agent
    }

    /// The inline prompt, prefilled with the title; an empty name goes back to the first question's.
    private func renameChat(_ c: SavedChat, after: AIView) {
        ask("Chat name", initial: c.title) { [weak self] name in
            ChatStore.shared.rename(c.id, name)
            self?.syncSaved(c.id)
            self?.showAIView(after)
        }
    }

    // MARK: The chat list

    private var selectedSavedChat: SavedChat? {
        guard let hit = selectedHit, hit.action.hasPrefix("chat:"), let id = UUID(uuidString: String(hit.action.dropFirst(5))) else { return nil }
        return ChatStore.shared.find(id)
    }

    private func refreshChatHistory() {
        let found = ChatStore.shared.search(query.trimmingCharacters(in: .whitespaces))
        let cal = Calendar.current
        var rows: [Row] = []
        var last: String?
        for c in found {
            let section = c.pinned ? "Pinned" : cal.isDateInToday(c.updated) ? "Today" : cal.isDateInYesterday(c.updated) ? "Yesterday" : "Earlier"
            let about = c.agentName.isEmpty ? c.preview : c.preview.isEmpty ? c.agentName : "\(c.agentName) · \(c.preview)"
            hits.append(Hit(kind: .command, title: c.title, subtitle: about, action: "chat:" + c.id.uuidString))
            var row = Row(title: c.title, subtitle: about, accessory: relative(c.updated), icon: Icons.symbol(c.pinned ? "pin" : "bubble.left.and.bubble.right"))
            if section != last { row.section = section; last = section }
            rows.append(row)
        }
        if rows.isEmpty {
            let empty = !query.trimmingCharacters(in: .whitespaces).isEmpty ? "No chats match"
                : !Settings.shared.data.aiChatHistory ? "Chat history is off (Settings → AI)"
                : "No chats yet: what you ask in Ask AI is kept here"
            rows = [Row(title: empty, subtitle: "", icon: Icons.symbol("bubble.left.and.bubble.right"))]
        }
        results.rows = rows
    }

    /// The selected chat beside the list (read from its file the first time it's selected).
    func showChatPreview() {
        guard let c = selectedSavedChat else {
            detail.showAttributed(NSAttributedString(string: hits.isEmpty ? "Ask anything in Ask AI: the conversation is kept here, for you only, on this Mac." : "",
                                                     attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.secondaryLabelColor]), scrollToEnd: false)
            return
        }
        if chatPreview?.id != c.id || chatPreview?.updated != c.updated {
            let messages = (ChatStore.shared.load(c.id)?.messages ?? []).suffix(40).map { ChatMessage(role: $0.role, content: $0.content, missingImages: $0.images) }
            let out = NSMutableAttributedString(string: c.title + "\n", attributes: [.font: NSFont.systemFont(ofSize: 15, weight: .semibold), .foregroundColor: NSColor.labelColor])
            let about = [c.agentName, c.model.isEmpty ? "" : AIModels.describe(c.model, Settings.shared.data), "\(c.count) message\(c.count == 1 ? "" : "s")",
                         c.updated.formatted(date: .abbreviated, time: .shortened)].filter { !$0.isEmpty }.joined(separator: " · ")
            out.append(NSAttributedString(string: about + "\n\n", attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.secondaryLabelColor]))
            out.append(Self.transcript(Array(messages)))
            chatPreview = (c.id, c.updated, out)
        }
        detail.showAttributed(chatPreview!.text, scrollToEnd: false)
    }

    private func chatHistoryActions() -> [PaletteAction] {
        var list: [PaletteAction] = []
        if let c = selectedSavedChat {
            list.append(PaletteAction(title: "Open Chat", shortcut: "↵") { [unowned self] in self.openSavedChat(c.id) })
            list.append(PaletteAction(title: "Rename…", shortcut: "⌘R") { [unowned self] in self.renameChat(c, after: .history) })
            list.append(PaletteAction(title: c.pinned ? "Unpin" : "Pin", shortcut: "⌘P") { [unowned self] in
                ChatStore.shared.setPinned(c.id, !c.pinned)
                self.syncSaved(c.id)
                self.refreshKeepingSelection()
            })
            list.append(PaletteAction(title: "Delete", shortcut: "⌃X") { [unowned self] in self.deleteChat(c.id); self.refreshKeepingSelection() })
        }
        list.append(PaletteAction(title: "New Chat", shortcut: "⌘N") { [unowned self] in self.startNewChat() })
        if ChatStore.shared.count > 0 {
            list.append(PaletteAction(title: "Delete All Unpinned Chats", shortcut: "⌃⇧X") { [unowned self] in
                let gone = ChatStore.shared.deleteAll(keepPinned: true)
                if let open = self.chat.saved, ChatStore.shared.find(open.id) == nil { self.chat.saved = nil } // saved again with its next answer
                self.chatPreview = nil
                self.showStatus(gone == 0 ? "Nothing to delete: every chat is pinned" : "Deleted \(gone) chat\(gone == 1 ? "" : "s")", gone == 0 ? .failure : .success)
                self.refresh()
            })
        }
        return list
    }

    /// The list again after a change, on the same row (or the one that took its place).
    private func refreshKeepingSelection() {
        let keep = results.selected
        refresh()
        results.selected = min(keep, max(0, results.rows.count - 1))
        selectionChanged()
    }

    // MARK: The model picker

    private func refreshModels() {
        let s = Settings.shared.data
        let q = query.trimmingCharacters(in: .whitespaces)
        let current = chat.model.trimmingCharacters(in: .whitespaces)
        let agentModel = chat.agent.flatMap { $0.model.isEmpty ? nil : $0 }
        var rows: [Row] = []
        for c in AIModels.choices(s) {
            let title = c.isDefault && agentModel != nil ? AIModels.describe(agentModel!.model, s) : c.model
            let subtitle = c.isDefault ? (agentModel.map { "\($0.name)'s model" } ?? "Default · \(c.provider)") : c.provider
            if !q.isEmpty, !title.localizedCaseInsensitiveContains(q), !subtitle.localizedCaseInsensitiveContains(q) { continue }
            hits.append(Hit(kind: .command, title: title, subtitle: subtitle, action: "model:" + c.reference))
            rows.append(Row(title: title, subtitle: subtitle, accessory: c.reference.caseInsensitiveCompare(current) == .orderedSame ? "Current" : "",
                            icon: Icons.symbol(AIModels.isApple(c.reference) || (c.isDefault && s.aiProvider == .apple) ? "apple.logo" : "cpu")))
        }
        // Any other name: typed here, it's a model of the main provider (or "model@Provider name").
        if !q.isEmpty, !Settings.shared.policy.locksAIModel,
           !hits.contains(where: { $0.action.dropFirst(6).caseInsensitiveCompare(q) == .orderedSame || $0.title.caseInsensitiveCompare(q) == .orderedSame }) {
            let provider = AIModels.parse(q, s).provider?.name ?? s.aiProvider.label
            hits.append(Hit(kind: .command, title: "Use “\(q)”", subtitle: provider, action: "model:" + q))
            var row = Row(title: "Use “\(q)”", subtitle: provider, icon: Icons.symbol("character.cursor.ibeam"))
            if !rows.isEmpty { row.section = "Another model" }
            rows.append(row)
        }
        if rows.isEmpty { rows = [Row(title: "Your organization sets the model", subtitle: "", icon: Icons.symbol("building.2"))] }
        results.rows = rows
    }

    private func modelActions() -> [PaletteAction] {
        guard let hit = selectedHit, hit.action.hasPrefix("model:") else { return [] }
        return [PaletteAction(title: "Use This Model", shortcut: "↵") { [unowned self] in
            self.chat.model = String(hit.action.dropFirst(6)).trimmingCharacters(in: .whitespaces)
            self.leaveAIList()
        }]
    }

    // MARK: AI commands

    /// Runs an AI command on the selection in the app you were in; the answer can replace it (⇧↵). Its {argument}s
    /// are asked first, one at a time in the field (as for snippets), before the selection is read. A prompt that
    /// reads {clipboard} and not {selection} runs without one.
    func runAICommand(_ command: AICommand) {
        let s = Settings.shared.data
        guard s.aiProvider != .none || !command.model.isEmpty else { hide(); onOpenSettings(); HUD.show("Pick an AI provider first (Apple Intelligence works on-device)"); return }
        let app = NSWorkspace.shared.frontmostApplication
        let args = Placeholders.arguments(in: command.prompt, snippet: SnippetStore.lookup)
        if !args.isEmpty, !panel.isVisible, !Settings.isTestRun { show(mode: .root) } // the arguments are asked in the field
        collectArguments(args[...], values: [:]) { [weak self] values in
            Selection.text(from: app) { text in
                guard let self else { return }
                let selection = text ?? ""
                if selection.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && AICommand.needsSelection(command.prompt) {
                    HUD.show("Select some text in \(app?.localizedName ?? "an app") first")
                    return
                }
                if !self.panel.isVisible && !Settings.isTestRun { self.show(mode: .root) }
                self.beginAICommand(command, selection: selection, arguments: values)
            }
        }
    }

    /// The chat part of an AI command, once the selection is in (the self-test calls it with a made-up selection).
    func beginAICommand(_ command: AICommand, selection: String, arguments: [String: String] = [:]) {
        chat.reset()
        chat.agent = nil
        chat.model = command.model.trimmingCharacters(in: .whitespaces) // the command's own model, if it has one
        enterChat()
        aiReplacesSelection = true
        modeChip.stringValue = command.name
        layoutContent()
        // Placeholders work in prompts ({clipboard}, {argument}, {date}…); {selection} puts the text there instead of after the prompt.
        let prompt = Placeholders.expand(command.prompt, .live(selection: selection, arguments: arguments)).text
        let append = !Placeholders.uses("selection", in: command.prompt, snippet: SnippetStore.lookup) && !selection.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        chat.send(append ? "\(prompt)\n\n---\n\(selection)" : prompt) { [weak self] in self?.chatUpdate() }
        renderChat()
    }

    /// Asks for a name, then the instruction (unless it's given: a chat's first question), and adds the command to
    /// Settings → AI. The selection goes after the instruction, or where {selection} is.
    func createAICommand(prompt: String = "") {
        func add(_ name: String, _ text: String) {
            Settings.shared.data.aiCommands.append(AICommand(name: name, prompt: text))
            reloadIndexes()
            HUD.show("Created “\(name)”: select text, then type its name")
        }
        ask("AI command name") { [weak self] name in
            guard !name.isEmpty else { HUD.show("An AI command needs a name"); return }
            let given = prompt.trimmingCharacters(in: .whitespacesAndNewlines)
            if !given.isEmpty { add(name, given); return }
            self?.ask("Instruction (e.g. Rewrite the text below as a haiku)") { text in
                guard !text.isEmpty else { HUD.show("An AI command needs an instruction"); return }
                add(name, text)
            }
        }
    }

    // MARK: The Translator

    private static let translateLimit = 20_000

    var translateText: String {
        let typed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        let text = typed.isEmpty ? (translatePasted ?? "").trimmingCharacters(in: .whitespacesAndNewlines) : typed
        return String(text.prefix(Self.translateLimit))
    }

    private var translatePlaceholder: String { "Text to translate into \(Translator.languageName(translateTarget))…" }

    private var translateRequest: Translator.Request? { translateSource.isEmpty ? nil : Translator.Request(text: translateSource, target: translateTarget) }

    /// The translation on screen, when it's in and it is of what the field says now.
    private var translationShown: String? {
        guard let r = translateRequest, translateSource == translateText else { return nil }
        return Translator.cached(r)
    }

    func openTranslator(_ text: String = "") {
        translateTarget = Translator.targets(Settings.shared.data)[0]
        translatePasted = text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? nil : text
        translateSource = ""
        showAIView(.translate)
        if translatePasted != nil { translateNow() }
    }

    /// The selection in the app you were in, translated.
    func translateSelection() {
        let app = NSWorkspace.shared.frontmostApplication
        Selection.text(from: app) { [weak self] text in
            guard let self else { return }
            guard let text, !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { HUD.show("Select some text in \(app?.localizedName ?? "an app") first"); return }
            if !self.panel.isVisible { self.show(mode: .root) }
            self.openTranslator(text)
        }
    }

    /// On each keystroke: nothing is sent until you've paused for a moment.
    private func translateTyped() {
        if !query.trimmingCharacters(in: .whitespaces).isEmpty { translatePasted = nil }
        translateTimer?.cancel()
        let text = translateText
        guard !text.isEmpty, text != translateSource, !Settings.isTestRun else { return }
        let work = DispatchWorkItem { [weak self] in
            guard let self, self.mode == .ai, self.aiView == .translate else { return }
            self.translateNow()
        }
        translateTimer = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.45, execute: work)
    }

    func translateNow() {
        translateTimer?.cancel()
        translateSource = translateText
        if let r = translateRequest {
            _ = Translator.translation(r) { [weak self] in
                guard let self, self.mode == .ai, self.aiView == .translate else { return }
                self.renderTranslator()
            }
        }
        if mode == .ai && aiView == .translate { renderTranslator() }
    }

    private func renderTranslator() {
        let out = NSMutableAttributedString()
        let secondary = NSColor.secondaryLabelColor
        let language = Translator.languageName(translateTarget)
        let caption: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12, weight: .semibold), .foregroundColor: secondary]
        if let r = translateRequest {
            let result = Translator.cached(r)
            out.append(NSAttributedString(string: language + "\n", attributes: caption))
            out.append(NSAttributedString(string: (result ?? "Translating…") + "\n\n", attributes: [.font: NSFont.systemFont(ofSize: 16), .foregroundColor: result == nil ? secondary : NSColor.labelColor]))
            out.append(NSAttributedString(string: "Original\n", attributes: caption))
            out.append(NSAttributedString(string: r.text.count > 4000 ? String(r.text.prefix(4000)) + "…" : r.text, attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: secondary]))
        } else {
            let s = Settings.shared.data
            let via = s.aiProvider == .none ? "Apple's on-device translation (languages from System Settings → General → Language & Region → Translation Languages)."
                : "Apple's on-device translation first (languages from System Settings → Translation Languages), else \(s.aiProvider.label), the provider in Settings → AI."
            let hint = "Type or paste text to translate into \(language); it's translated when you pause.\n\n↵ copies the translation · ⌘↵ pastes it · ⇥ changes the language · ⌘L lists every language.\n↵ on an empty field translates the clipboard.\n\nThe text goes to " + via
            out.append(NSAttributedString(string: hint, attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: secondary]))
        }
        detail.showAttributed(out, scrollToEnd: false)
        updateFooter()
    }

    private var translateFooter: String {
        let language = Translator.languageName(translateTarget)
        if let r = translateRequest, Translator.cached(r) == nil { return "Translate · \(language) · translating…" }
        return "Translate · \(language)"
    }

    private func translateActions() -> [PaletteAction] {
        var list: [PaletteAction] = []
        let text = translateText
        let result = translationShown
        let failed = result?.hasPrefix("⚠️") == true
        if let result, !failed {
            let app = NSWorkspace.shared.frontmostApplication.flatMap { $0.bundleIdentifier == Bundle.main.bundleIdentifier ? nil : $0.localizedName }
            list.append(PaletteAction(title: "Copy Translation", shortcut: "↵") { [unowned self] in self.copy(result) })
            list.append(PaletteAction(title: app.map { "Paste to \($0)" } ?? "Paste Translation", shortcut: "⌘↵") { [unowned self] in self.paste(result) })
            let source = translateSource
            list.append(PaletteAction(title: "Copy Original and Translation", shortcut: "⌘⇧C") { [unowned self] in self.copy("\(source)\n\n\(result)") })
        } else if !text.isEmpty {
            list.append(PaletteAction(title: failed ? "Try Again" : "Translate", shortcut: "↵") { [unowned self] in
                if failed, let r = self.translateRequest { Translator.forget(r) }
                self.translateNow()
            })
        } else {
            list.append(PaletteAction(title: "Translate Clipboard", shortcut: "↵") { [unowned self] in self.translateClipboard() })
        }
        list.append(PaletteAction(title: "Change Language… (\(Translator.languageName(translateTarget)))", shortcut: "⌘L") { [unowned self] in
            self.showAIView(.languages, back: .translate)
        })
        list.append(PaletteAction(title: "Next Language", shortcut: "⇥") { [unowned self] in self.cycleLanguage(1) })
        if !text.isEmpty { list.append(PaletteAction(title: "Translate Clipboard", shortcut: "⌘⇧V") { [unowned self] in self.translateClipboard() }) }
        return list
    }

    private func translateClipboard() {
        let text = NSPasteboard.general.string(forType: .string) ?? ""
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { showStatus("No text on the clipboard", .failure); return }
        field.stringValue = ""
        translatePasted = text
        translateNow()
    }

    /// ⇥: the next of your languages (Settings keeps the order; ⌘L puts one first).
    func cycleLanguage(_ step: Int) {
        let targets = Translator.targets(Settings.shared.data)
        let i = targets.firstIndex(of: translateTarget) ?? 0
        setTranslateTarget(targets[(i + step + targets.count) % targets.count], remember: false)
    }

    private func setTranslateTarget(_ code: String, remember: Bool) {
        translateTarget = code
        if remember {
            var list = Translator.targets(Settings.shared.data)
            list.removeAll { $0 == code }
            list.insert(code, at: 0)
            Settings.shared.data.translatorLanguages = Array(list.prefix(6))
        }
        guard aiView == .translate else { return }
        field.placeholderString = translatePlaceholder
        if !translateText.isEmpty { translateNow() } else { renderTranslator() }
    }

    // MARK: The language list

    private func refreshLanguages() {
        let q = query.trimmingCharacters(in: .whitespaces)
        let all = Translator.allLanguages
        let names = Dictionary(all.map { ($0.code, $0.name) }, uniquingKeysWith: { a, _ in a })
        var rows: [Row] = []
        func add(_ code: String, _ name: String, _ section: String?) {
            hits.append(Hit(kind: .command, title: name, subtitle: code, action: "lang:" + code))
            var row = Row(title: name, subtitle: code, accessory: code == translateTarget ? "Current" : "", icon: Icons.symbol("globe"))
            row.section = section
            rows.append(row)
        }
        if q.isEmpty {
            let mine = Translator.targets(Settings.shared.data)
            for (i, code) in mine.enumerated() { add(code, names[code] ?? Translator.languageName(code), i == 0 ? "Your languages" : nil) }
            var first = true
            for l in all where !mine.contains(l.code) {
                add(l.code, l.name, first ? "All languages" : nil)
                first = false
            }
        } else {
            // The name in your language, its code, or any name Translator knows it by ("français", "mandarin").
            let byName = Translator.code(q)
            let found = all.filter { $0.name.localizedCaseInsensitiveContains(q) || $0.code.caseInsensitiveCompare(q) == .orderedSame || $0.code == byName }
            let ranked = found.filter { $0.code == byName || $0.name.lowercased().hasPrefix(q.lowercased()) } + found.filter { !($0.code == byName || $0.name.lowercased().hasPrefix(q.lowercased())) }
            for l in ranked { add(l.code, l.name, nil) }
            if rows.isEmpty { rows = [Row(title: "No language named like “\(q)”", subtitle: "", icon: Icons.symbol("globe"))] }
        }
        results.rows = rows
    }

    private func languageActions() -> [PaletteAction] {
        guard let hit = selectedHit, hit.action.hasPrefix("lang:") else { return [] }
        return [PaletteAction(title: "Translate into \(hit.title)", shortcut: "↵") { [unowned self] in
            self.setTranslateTarget(String(hit.action.dropFirst(5)), remember: true)
            self.leaveAIList()
        }]
    }

    // MARK: Snapshots and self-test

    /// For --snapshot: Ask AI's views with made-up chats, models and a translation (the test run's own data).
    /// Returns a closure that puts the settings and the chat list back.
    func prepareAISnapshots() -> (_ view: String) -> Void {
        let before = Settings.shared.data
        var s = before
        s.aiProvider = .openai
        s.aiModel = "gpt-4o-mini"
        s.aiModels = ["gpt-4o", "o3-mini"]
        s.aiProviders = [AIProviderConfig(name: "Work", provider: .anthropic, models: ["claude-sonnet-5-5", "claude-haiku-4-5"]),
                         AIProviderConfig(name: "Local", provider: .ollama, models: ["llama3.2", "qwen3"])]
        s.translatorLanguages = ["fr", "es", "de"]
        Settings.shared.data = s
        let store = ChatStore.shared
        store.deleteAll(keepPinned: false)
        func add(_ q: String, _ a: String, pinned: Bool = false, days: Double = 0, model: String = "", agent: String = "") {
            var c = SavedChat()
            c.model = model
            c.agentName = agent
            c.pinned = pinned
            let saved = store.save(c, messages: [ChatMessage(role: "user", content: q), ChatMessage(role: "assistant", content: a)])
            if days > 0 { store.ageForSnapshot(saved.id, days: days) }
        }
        add("Plan a weekend in Montréal", "Day 1: Old Port, Notre-Dame, dinner in the Plateau. Day 2: Mont Royal in the morning, Jean-Talon market…", pinned: true, days: 3)
        add("Rewrite this email to sound friendlier", "Hi Sam, thanks so much for the quick reply! Happy to move our call to Thursday…", days: 1, agent: "Editor")
        add("How do I list files sorted by size?", "Use `ls -lS`, or with sizes people can read:\n```bash\nls -lhS\n```", model: "claude-sonnet-5-5@Work")
        add("What's the capital of Australia?", "Canberra, not Sydney: it was built as a compromise between Sydney and Melbourne.", days: 9)
        let answer = "Use `ls` with `-S` to sort by size, largest first:\n```bash\nls -lhS ~/Downloads\n```\nOr in Swift, with the sizes:\n```swift\nlet urls = try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.fileSizeKey])\n```\nBoth list hidden files only when asked."
        let request = Translator.Request(text: "Good morning! Shall we meet at the café at ten?", target: "fr")
        Translator.seed(request, "Bonjour ! On se retrouve au café à dix heures ?")
        return { [unowned self] view in
            switch view {
            case "chat":
                self.leaveAIForTests()
                self.chat.load([ChatMessage(role: "user", content: "How do I list files sorted by size?"), ChatMessage(role: "assistant", content: answer)])
                self.chat.model = "claude-sonnet-5-5@Work"
                self.showAIView(.chat)
            case "history": self.showAIView(.history, back: .chat)
            case "models": self.showAIView(.models, back: .chat)
            case "translate": self.leaveAIForTests(); self.openTranslator(request.text)
            case "languages": self.showAIView(.languages, back: .translate)
            default:
                self.leaveAIForTests()
                store.deleteAll(keepPinned: false)
                Settings.shared.data = before
            }
        }
    }

    var aiViewForTests: AIView { aiView }
    var chatForTests: AIChat { chat }
    var modeChipForTests: String { modeChip.stringValue }
    var queryForTests: String { query }
    var placeholderForTests: String { field.placeholderString ?? "" }
    var footerForTests: String { footer.status?.0 ?? footer.left }
    var translateTargetForTests: String { translateTarget }

    /// The rows on screen: "Section> Title | Subtitle | Accessory".
    func aiRowsForTests() -> [String] { results.rows.map { ($0.section.map { $0 + "> " } ?? "") + "\($0.title) | \($0.subtitle) | \($0.accessory)" } }

    /// The ⌘K list for the selection ("Title [⌘R]").
    func actionsForTests() -> [String] { actions().map { $0.shortcut.isEmpty ? $0.title : "\($0.title) [\($0.shortcut)]" } }

    /// The detail pane's text (the conversation, the translator, a chat's preview).
    func detailTextForTests() -> String { detail.textForTests.replacingOccurrences(of: "\n", with: " ") }

    func selectForTests(_ row: Int) { results.selected = row; selectionChanged() }

    /// A key as the palette gets it ("r" with ⌘…); true when something handled it.
    @discardableResult
    func keyForTests(_ keyCode: Int, _ chars: String = "", _ flags: NSEvent.ModifierFlags = []) -> Bool {
        guard let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime,
                                           windowNumber: panel.windowNumber, context: nil, characters: chars, charactersIgnoringModifiers: chars,
                                           isARepeat: false, keyCode: UInt16(keyCode)) else { return false }
        return handleKey(event)
    }

    /// Answers the inline prompt as ↵ would.
    func answerPromptForTests(_ text: String) -> Bool {
        guard mode == .prompt else { return false }
        typeForTest(text)
        runAction(0)
        return true
    }

    func leaveAIForTests() {
        leaveAgent()
        chat.reset()
        chat.attachments = []
        aiReplacesSelection = false
        enter(.root)
    }
}
