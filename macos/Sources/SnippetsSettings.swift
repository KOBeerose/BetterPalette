// Settings → Snippets, in the look of the extension pages: a searchable list of snippets on the left
// (name, the first line of the text, the keyword as a chip), and the selected one on the right as
// cards: name, keyword and tags; the text in a roomy editor that colours placeholders and inserts new
// ones at the cursor; and a preview of what it pastes. Expansion settings are in the bar at the bottom.

import AppKit
import SwiftUI

struct SnippetsPage: View {
    @ObservedObject var store = SnippetStore.shared
    @ObservedObject var settings = Settings.shared
    @State private var selection: UUID?
    @State private var filter = ""
    @State private var showOptions = false

    private var shown: [Snippet] {
        let words = filter.lowercased().split(separator: " ")
        let all = store.snippets.sorted { $0.pinned && !$1.pinned } // pinned first, otherwise as you made them
        guard !words.isEmpty else { return all }
        return all.filter { s in
            let hay = ([s.name, s.keyword, s.text] + s.tags.map { "#" + $0 }).joined(separator: " ").lowercased()
            return words.allSatisfy { hay.contains($0) }
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 0) {
                list.frame(width: 280)
                Rectangle().fill(Color.primary.opacity(0.08)).frame(width: 1)
                Group {
                    if let id = selection, let i = store.snippets.firstIndex(where: { $0.id == id }) {
                        SnippetEditor(snippet: $store.snippets[i], remove: { remove(id) }, duplicate: { duplicate(id) }).id(id)
                    } else {
                        VStack(spacing: 10) {
                            Image(systemName: "text.quote").font(.system(size: 28)).foregroundStyle(.tertiary)
                            Text(store.snippets.isEmpty ? "No snippets yet" : "Select a snippet").foregroundStyle(.secondary)
                            Button { add() } label: { Label("New Snippet", systemImage: "plus") }.buttonStyle(PaneButton(prominent: true))
                        }
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Rectangle().fill(Color.primary.opacity(0.08)).frame(height: 1)
            HStack(spacing: 10) {
                MiniSwitch(on: settings.data.snippetExpansion) { settings.data.snippetExpansion.toggle() }
                Text("Expand keywords as I type").font(.system(size: 13))
                Button("Expansion Options…") { showOptions = true }
                    .buttonStyle(PaneButton())
                    .popover(isPresented: $showOptions, arrowEdge: .top) { SnippetOptionsForm().frame(width: 420, height: 420) }
                Spacer()
                Text("Needs Input Monitoring · never in password fields").font(.system(size: 11.5)).foregroundStyle(.secondary)
            }
            .padding(.horizontal, 16).frame(height: 46)
        }
        .onAppear { if selection == nil { selection = shown.first?.id } }
        .onReceive(store.$editRequest) { id in
            guard let id else { return }
            selection = id
            store.editRequest = nil
        }
    }

    private var list: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary).font(.system(size: 12))
                    TextField("Search snippets", text: $filter).textFieldStyle(.plain).font(.system(size: 13))
                    if !filter.isEmpty { Button { filter = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.tertiary) }.buttonStyle(.plain) }
                }
                .padding(.horizontal, 9).frame(height: 28)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color.primary.opacity(0.06)))
                Button { add() } label: { Image(systemName: "plus").frame(height: 28) }
                    .buttonStyle(PaneButton())
                    .help("New Snippet")
            }
            .padding(.horizontal, 12).padding(.top, 12).padding(.bottom, 8)
            ScrollView {
                LazyVStack(spacing: 2) {
                    ForEach(shown) { s in
                        SnippetRow(snippet: s, selected: s.id == selection)
                            .onTapGesture { selection = s.id }
                            .contextMenu {
                                Button(s.pinned ? "Unpin" : "Pin") { if let i = index(s.id) { store.snippets[i].pinned.toggle() } }
                                Button("Duplicate") { duplicate(s.id) }
                                Divider()
                                Button("Delete", role: .destructive) { remove(s.id) }
                            }
                    }
                    if shown.isEmpty && !filter.isEmpty {
                        Text("No snippets match “\(filter)”").font(.callout).foregroundStyle(.secondary).padding(.top, 20)
                    }
                }
                .padding(.horizontal, 8).padding(.bottom, 10)
            }
        }
    }

    private func index(_ id: UUID) -> Int? { store.snippets.firstIndex { $0.id == id } }

    private func add() {
        let s = Snippet(name: "New Snippet", keyword: "", text: "")
        store.snippets.append(s)
        filter = ""
        selection = s.id
    }

    private func duplicate(_ id: UUID) {
        guard let s = store.snippets.first(where: { $0.id == id }) else { return }
        let copy = Snippet(name: s.name + " copy", keyword: "", text: s.text, tags: s.tags)
        store.snippets.append(copy)
        selection = copy.id
    }

    private func remove(_ id: UUID) {
        let order = shown.map(\.id)
        let next = order.firstIndex(of: id).flatMap { i in order.indices.contains(i + 1) ? order[i + 1] : i > 0 ? order[i - 1] : nil }
        store.snippets.removeAll { $0.id == id }
        selection = next
    }

    static let placeholders: [(String, String)] = [
        ("Cursor position", "{cursor}"), ("Clipboard", "{clipboard}"), ("Previous clipboard item", "{clipboard offset=1}"),
        ("Selected text", "{selection}"), ("Date", "{date}"), ("Time", "{time}"), ("Date and time", "{datetime}"), ("Weekday", "{day}"),
        ("Custom date (in 3 days)", "{date format=\"yyyy-MM-dd\" offset=\"+3d\"}"), ("Argument", "{argument name=\"name\" default=\"\"}"),
        ("Argument with options", "{argument name=\"tone\" options=\"friendly, formal\"}"), ("Another snippet", "{snippet name=\"\"}"),
        ("UUID", "{uuid}"), ("Clipboard, trimmed and uppercased", "{clipboard | trim | uppercase}"),
    ]
}

private struct SnippetRow: View {
    let snippet: Snippet
    let selected: Bool
    @State private var hovered = false

    private var firstLine: String {
        let line = snippet.text.split(whereSeparator: \.isNewline).first.map(String.init) ?? ""
        return line.isEmpty ? "Empty" : line
    }

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            Image(systemName: snippet.pinned ? "pin.fill" : "text.quote")
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(snippet.pinned ? Color.accentColor : Color.secondary)
                .frame(width: 18)
            VStack(alignment: .leading, spacing: 2) {
                Text(snippet.name.isEmpty ? "Untitled" : snippet.name).font(.system(size: 13, weight: .medium)).lineLimit(1)
                Text(firstLine).font(.system(size: 11.5)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 6)
            if !snippet.keyword.isEmpty {
                Text(snippet.keyword).font(.system(size: 11, weight: .medium, design: .monospaced)).foregroundStyle(.secondary).lineLimit(1)
                    .padding(.horizontal, 6).padding(.vertical, 2)
                    .background(RoundedRectangle(cornerRadius: 5, style: .continuous).fill(Color.primary.opacity(0.08)))
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 7)
        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(selected ? Color.primary.opacity(0.11) : hovered ? Color.primary.opacity(0.05) : .clear))
        .contentShape(Rectangle())
        .onHover { hovered = $0 }
    }
}

private struct SnippetEditor: View {
    @Binding var snippet: Snippet
    let remove: () -> Void
    let duplicate: () -> Void
    @State private var insert: ((String) -> Void)?
    @State private var tagText = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                TextField("Name", text: $snippet.name)
                    .textFieldStyle(.plain)
                    .font(.system(size: 20, weight: .bold))
                    .padding(.horizontal, 4).padding(.top, 18)
                HStack(spacing: 8) {
                    if snippet.pinned { Label("Pinned", systemImage: "pin.fill").font(.system(size: 11.5)).foregroundStyle(.secondary) }
                    Text(summary).font(.system(size: 11.5)).foregroundStyle(.tertiary)
                    Spacer()
                    Button { snippet.pinned.toggle() } label: { Image(systemName: snippet.pinned ? "pin.slash" : "pin") }.buttonStyle(PaneButton()).help(snippet.pinned ? "Unpin" : "Pin: listed first in Search Snippets")
                    Button { duplicate() } label: { Image(systemName: "plus.square.on.square") }.buttonStyle(PaneButton()).help("Duplicate")
                    Button { remove() } label: { Image(systemName: "trash") }.buttonStyle(PaneButton(destructive: true)).help("Delete")
                }
                .padding(.horizontal, 4).padding(.top, 4)

                CardTitle("Details")
                SettingsCard {
                    FieldRow(label: "Keyword", hint: "Typed anywhere, it's replaced by the text. Start it with a ; or similar so it isn't a word you type.") {
                        TextField("", text: $snippet.keyword, prompt: Text(";sig"))
                            .font(.system(size: 13, design: .monospaced))
                    }
                    RowDivider()
                    FieldRow(label: "Tags", hint: "Filter Search Snippets with ⇥ or #tag.") {
                        TextField("", text: Binding(get: { snippet.tags.joined(separator: ", ") },
                                                    set: { snippet.tags = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty } }),
                                  prompt: Text("email, work"))
                    }
                }

                HStack(alignment: .firstTextBaseline) {
                    Text("Text").font(.system(size: 13, weight: .semibold))
                    Spacer()
                    Button {
                        PopUp.show(SnippetsPage.placeholders.map { label, token in (label, { insert?(token) }) })
                    } label: {
                        HStack(spacing: 4) { Image(systemName: "curlybraces"); Text("Insert Placeholder"); Image(systemName: "chevron.down").font(.system(size: 9, weight: .semibold)) }
                    }
                    .buttonStyle(PaneButton())
                    .help("Inserted where the cursor is")
                }
                .padding(.horizontal, 4).padding(.top, 22).padding(.bottom, 8)
                SnippetTextView(text: $snippet.text, insert: $insert)
                    .frame(minHeight: 220)
                    .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.045)))
                    .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))

                CardTitle("Preview", trailing: "What it pastes now; arguments use their defaults")
                Text(preview.isEmpty ? " " : preview)
                    .font(.system(size: 13))
                    .foregroundStyle(preview.isEmpty ? .tertiary : .primary)
                    .textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 14).padding(.vertical, 12)
                    .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.03)))
                    .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.06), style: StrokeStyle(lineWidth: 1, dash: [4, 3])))
            }
            .padding(.horizontal, 22).padding(.bottom, 24)
        }
    }

    private var preview: String { snippet.expanded(.preview).text }

    private var summary: String {
        let words = snippet.text.split { $0.isWhitespace || $0.isNewline }.count
        let args = snippet.arguments.count
        return "\(words) word\(words == 1 ? "" : "s")" + (args > 0 ? " · asks for \(args) argument\(args == 1 ? "" : "s")" : "")
    }
}

/// A label (with a hint under it) on the left, a field-like box on the right.
private struct FieldRow<Field: View>: View {
    let label: String
    var hint: String? = nil
    @ViewBuilder let field: Field
    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 2) {
                Text(label).font(.system(size: 13))
                if let hint { Text(hint).font(.system(size: 11.5)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
            }
            Spacer(minLength: 12)
            field
                .textFieldStyle(.plain)
                .font(.system(size: 13))
                .padding(.horizontal, 8)
                .frame(width: 220, height: 28)
                .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Color.primary.opacity(0.06)))
                .overlay(RoundedRectangle(cornerRadius: 6, style: .continuous).strokeBorder(Color.primary.opacity(0.1)))
        }
        .padding(.horizontal, 14).padding(.vertical, 10)
    }
}

/// The snippet's text: an AppKit text view with room around the text, placeholders coloured as you
/// type, and an `insert` that puts a placeholder at the cursor (replacing the selection), undoably.
private struct SnippetTextView: NSViewRepresentable {
    @Binding var text: String
    @Binding var insert: ((String) -> Void)?

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> NSScrollView {
        let scroll = NSTextView.scrollableTextView()
        scroll.drawsBackground = false
        scroll.borderType = .noBorder
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        guard let tv = scroll.documentView as? NSTextView else { return scroll }
        tv.delegate = context.coordinator
        tv.drawsBackground = false
        tv.isRichText = false
        tv.allowsUndo = true
        tv.isAutomaticQuoteSubstitutionEnabled = false
        tv.isAutomaticDashSubstitutionEnabled = false
        tv.isAutomaticTextReplacementEnabled = false
        tv.isAutomaticSpellingCorrectionEnabled = false
        tv.textContainerInset = NSSize(width: 12, height: 12)
        tv.font = Coordinator.font
        tv.textColor = .labelColor
        tv.insertionPointColor = .controlAccentColor
        let para = NSMutableParagraphStyle()
        para.lineSpacing = 3
        tv.defaultParagraphStyle = para
        tv.typingAttributes = [.font: Coordinator.font, .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
        tv.string = text
        context.coordinator.textView = tv
        context.coordinator.highlight()
        DispatchQueue.main.async { insert = { [weak coordinator = context.coordinator] token in coordinator?.insert(token) } }
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        context.coordinator.parent = self
        guard let tv = context.coordinator.textView, tv.string != text else { return }
        tv.string = text
        context.coordinator.highlight()
    }

    final class Coordinator: NSObject, NSTextViewDelegate {
        static let font = NSFont.monospacedSystemFont(ofSize: 13, weight: .regular)
        private static let token = try? NSRegularExpression(pattern: #"\{[^{}\n]*\}"#)
        var parent: SnippetTextView
        weak var textView: NSTextView?
        init(_ parent: SnippetTextView) { self.parent = parent }

        func textDidChange(_ notification: Notification) {
            guard let tv = textView else { return }
            parent.text = tv.string
            highlight()
        }

        func insert(_ token: String) {
            guard let tv = textView else { return }
            tv.window?.makeFirstResponder(tv)
            let range = tv.selectedRange()
            if tv.shouldChangeText(in: range, replacementString: token) {
                tv.textStorage?.replaceCharacters(in: range, with: token)
                tv.didChangeText()
                tv.setSelectedRange(NSRange(location: range.location + (token as NSString).length, length: 0))
            }
        }

        /// {placeholders} in the accent colour, on a faint tint; everything else plain.
        func highlight() {
            guard let tv = textView, let storage = tv.textStorage else { return }
            let all = NSRange(location: 0, length: storage.length)
            storage.beginEditing()
            storage.removeAttribute(.backgroundColor, range: all)
            storage.addAttributes([.foregroundColor: NSColor.labelColor, .font: Self.font], range: all)
            Self.token?.enumerateMatches(in: storage.string, range: all) { m, _, _ in
                guard let r = m?.range else { return }
                storage.addAttributes([.foregroundColor: NSColor.controlAccentColor, .backgroundColor: NSColor.controlAccentColor.withAlphaComponent(0.12)], range: r)
            }
            storage.endEditing()
        }
    }
}
