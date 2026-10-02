// The Store sheet (Settings → Extensions → Browse Store): search Raycast's store, read what an
// extension is and does, install, update or uninstall it. The pipeline is ExtensionStore.swift: the
// source is downloaded and scanned first, the user sees what it can do and agrees, then it's built.

import AppKit
import SwiftUI

final class StoreModel: ObservableObject {
    enum Phase: Equatable { case downloading(String), confirm, installing(String), installed, failed(String) }

    @Published var query: String
    @Published private(set) var results: [StoreExtension] = []
    @Published private(set) var loading = false
    @Published private(set) var error: String?
    @Published var selection: String?
    @Published private(set) var phases: [String: Phase] = [:]
    @Published private(set) var downloads: [String: StoreDownload] = [:]
    @Published private(set) var icons: [URL: NSImage] = [:]
    @Published private(set) var lock = ExtensionRegistry.lock()
    private var pending: DispatchWorkItem?
    private var generation = 0

    init(query: String) {
        self.query = query
        search(debounce: false)
    }

    deinit { for d in downloads.values { try? FileManager.default.removeItem(at: d.work) } }

    var selected: StoreExtension? { results.first { $0.name == selection } }

    /// Typing searches after a short pause; only the latest answer is shown.
    func search(debounce: Bool = true) {
        pending?.cancel()
        let q = query
        let work = DispatchWorkItem { [weak self] in self?.load(q) }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + (debounce ? 0.3 : 0), execute: work)
    }

    private func load(_ q: String) {
        guard ExtensionStore.endpoints != nil else { error = StoreError.offline.localizedDescription; return }
        generation += 1
        let gen = generation
        loading = true
        ExtensionStore.listQueue.async {
            let result = Result { try ExtensionStore.list(q) }
            DispatchQueue.main.async { [weak self] in
                guard let self, gen == self.generation else { return }
                self.loading = false
                switch result {
                case .success(let list):
                    self.results = list
                    self.error = nil
                    // An exact name (Update… from Settings) is selected straight away.
                    if let exact = list.first(where: { $0.name == q.trimmingCharacters(in: .whitespaces) }) { self.selection = exact.name }
                    else if self.selection == nil || !list.contains(where: { $0.name == self.selection }) { self.selection = list.first?.name }
                case .failure(let e): self.error = e.localizedDescription
                }
            }
        }
    }

    func icon(_ ext: StoreExtension) -> NSImage? {
        guard let url = ext.iconURL else { return nil }
        if let hit = icons[url] { return hit }
        if let hit = ExtensionStore.cachedIcon(url) { DispatchQueue.main.async { self.icons[url] = hit }; return hit }
        ExtensionStore.icon(url, points: 56) { [weak self] image in if let image { self?.icons[url] = image } }
        return nil
    }

    enum Installed { case no, current, older }

    /// From the lock file, without the network: same commit or same source tree as the listing.
    func installed(_ ext: StoreExtension) -> Installed {
        guard ExtensionRegistry.installed.contains(where: { $0.name == ext.name }) else { return .no }
        let source = lock[ext.name]?["source"] as? [String: Any] ?? [:]
        if source["commit"] as? String == ext.commit { return .current }
        let installedAt = (lock[ext.name]?["installed_at"] as? String).flatMap { ISO8601DateFormatter().date(from: $0) } ?? .distantPast
        return ext.updated > installedAt ? .older : .current
    }

    /// Step 1: download and scan, then wait for the user's yes.
    func prepare(_ ext: StoreExtension) {
        if let why = Settings.shared.policy.extensionBlockReason(ext.name) { phases[ext.name] = .failed(why); return }
        phases[ext.name] = .downloading("Downloading source…")
        ExtensionStore.queue.async {
            do {
                let d = try ExtensionStore.download(ext) { status in DispatchQueue.main.async { [weak self] in self?.phases[ext.name] = .downloading(status) } }
                DispatchQueue.main.async { [weak self] in
                    guard let self else { try? FileManager.default.removeItem(at: d.work); return }
                    if (self.lock[ext.name]?["source"] as? [String: Any])?["tree"] as? String == d.tree, self.installed(ext) != .no {
                        // Same source tree as what's installed: nothing to update.
                        try? FileManager.default.removeItem(at: d.work)
                        self.phases[ext.name] = .failed("Already up to date: the installed source is identical (tree \(d.tree.prefix(7))).")
                        return
                    }
                    self.downloads[ext.name] = d
                    self.phases[ext.name] = .confirm
                }
            } catch {
                DispatchQueue.main.async { [weak self] in self?.phases[ext.name] = .failed(error.localizedDescription) }
            }
        }
    }

    /// Step 2: the user agreed. Build and install off the main thread.
    func confirm(_ name: String) {
        guard let d = downloads.removeValue(forKey: name) else { return }
        if let why = Settings.shared.policy.extensionBlockReason(name) { try? FileManager.default.removeItem(at: d.work); phases[name] = .failed(why); return }
        phases[name] = .installing("Starting…")
        ExtensionStore.queue.async {
            do {
                try ExtensionStore.install(d) { status in DispatchQueue.main.async { [weak self] in self?.phases[name] = .installing(status) } }
                DispatchQueue.main.async { [weak self] in
                    self?.lock = ExtensionRegistry.lock()
                    self?.phases[name] = .installed
                    HUD.show("Installed \(d.listing.title)")
                }
            } catch {
                DispatchQueue.main.async { [weak self] in self?.phases[name] = .failed(error.localizedDescription) }
            }
        }
    }

    func cancel(_ name: String) {
        if let d = downloads.removeValue(forKey: name) { try? FileManager.default.removeItem(at: d.work) }
        phases[name] = nil
    }

    func uninstall(_ ext: StoreExtension) {
        guard let installed = ExtensionRegistry.installed.first(where: { $0.name == ext.name }) else { return }
        ExtensionUninstall.confirm(installed)
        lock = ExtensionRegistry.lock()
        phases[ext.name] = nil
        objectWillChange.send()
    }
}

struct StoreView: View {
    @StateObject private var model: StoreModel
    let close: () -> Void

    init(query: String, close: @escaping () -> Void) {
        _model = StateObject(wrappedValue: StoreModel(query: query))
        self.close = close
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                IconTile(symbol: "bag.fill", colors: SettingsPage.extensions.colors, size: 26)
                Text("Store").font(.system(size: 15, weight: .semibold))
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search Raycast's store…", text: $model.query).textFieldStyle(.plain)
                        .onChange(of: model.query) { _, _ in model.search() }
                        .onSubmit { model.search(debounce: false) }
                    if model.loading { ProgressView().controlSize(.small) }
                }
                .padding(.horizontal, 9).padding(.vertical, 6)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color.primary.opacity(0.07)))
                Button("Done", action: close).keyboardShortcut(.cancelAction)
            }
            .padding(12)
            Divider()
            HStack(spacing: 0) {
                list.frame(width: 360)
                Divider()
                Group {
                    if let ext = model.selected { StoreDetail(model: model, ext: ext) } else {
                        Text(model.error ?? (model.loading ? "Loading…" : "Nothing found")).foregroundStyle(.secondary).multilineTextAlignment(.center).padding()
                            .frame(maxWidth: .infinity, maxHeight: .infinity)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Divider()
            Hint("Listings come from Raycast's public store. Code never does: each extension is built here from its source on GitHub (raycast/extensions, at the commit the store lists, every file hash-checked) with pinned Node and esbuild, npm ci --ignore-scripts, and runs in its own sandbox.")
                .font(.caption).padding(.horizontal, 12).padding(.vertical, 8)
        }
        .frame(width: 900, height: 620)
    }

    private var list: some View {
        List(selection: $model.selection) {
            if let error = model.error, model.results.isEmpty { Text(error).foregroundStyle(.secondary) }
            ForEach(model.results) { ext in
                HStack(spacing: 10) {
                    Group {
                        if let icon = model.icon(ext) { Image(nsImage: icon).resizable() } else { RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.06)) }
                    }
                    .frame(width: 28, height: 28)
                    VStack(alignment: .leading, spacing: 2) {
                        HStack(spacing: 5) {
                            Text(ext.title).font(.system(size: 13, weight: .medium)).lineLimit(1)
                            switch model.installed(ext) {
                            case .current: Image(systemName: "checkmark.circle.fill").foregroundStyle(.green).font(.caption).help("Installed")
                            case .older: Image(systemName: "arrow.down.circle.fill").foregroundStyle(Color.accentColor).font(.caption).help("Update available")
                            case .no: EmptyView()
                            }
                        }
                        Text(ext.description).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        Text("\(ext.author) · \(Self.count(ext.downloads)) installs").font(.caption2).foregroundStyle(.tertiary).lineLimit(1)
                    }
                }
                .padding(.vertical, 2)
                .tag(ext.name)
            }
        }
        .listStyle(.inset)
    }

    static func count(_ n: Int) -> String {
        n >= 1_000_000 ? String(format: "%.1fM", Double(n) / 1e6) : n >= 1000 ? String(format: "%.1fk", Double(n) / 1e3) : "\(n)"
    }
}

private struct StoreDetail: View {
    @ObservedObject var model: StoreModel
    let ext: StoreExtension

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .top, spacing: 12) {
                    Group {
                        if let icon = model.icon(ext) { Image(nsImage: icon).resizable() } else { RoundedRectangle(cornerRadius: 10).fill(Color.primary.opacity(0.06)) }
                    }
                    .frame(width: 56, height: 56)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(ext.title).font(.system(size: 18, weight: .semibold))
                        Text("by \(ext.author)\(ext.authorHandle.isEmpty ? "" : " (@\(ext.authorHandle))")").font(.callout).foregroundStyle(.secondary)
                        Text("\(StoreView.count(ext.downloads)) installs · updated \(ext.updated.formatted(date: .abbreviated, time: .omitted))").font(.caption).foregroundStyle(.tertiary)
                    }
                    Spacer()
                    button
                }
                if let why = Settings.shared.policy.extensionBlockReason(ext.name) { ManagedNote(why) }
                if ext.killListed {
                    Label("Raycast has pulled this extension from the store.", systemImage: "exclamationmark.octagon.fill").foregroundStyle(.red).font(.callout)
                }
                Text(ext.description).font(.callout).fixedSize(horizontal: false, vertical: true)
                status
                if !ext.commands.isEmpty {
                    section("Commands") {
                        ForEach(ext.commands, id: \.name) { c in
                            VStack(alignment: .leading, spacing: 1) {
                                HStack {
                                    Text(c.title).font(.callout.weight(.medium))
                                    Spacer()
                                    Text(c.mode == "menu-bar" ? "Menu Bar" : c.mode == "no-view" ? "No-View" : "Command").font(.caption).foregroundStyle(.secondary)
                                }
                                if !c.description.isEmpty { Text(c.description).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
                            }
                        }
                    }
                }
                HStack(spacing: 14) {
                    if let url = ext.storeURL { Link("View on raycast.com", destination: url) }
                    if let url = ext.sourceURL { Link("Source on GitHub", destination: url) }
                }
                .font(.caption)
            }
            .padding(18)
        }
    }

    @ViewBuilder private var button: some View {
        let phase = model.phases[ext.name]
        let busy: Bool = { if case .downloading = phase { return true }; if case .installing = phase { return true }; return phase == .confirm }()
            || Settings.shared.policy.extensionBlockReason(ext.name) != nil
        switch model.installed(ext) {
        case .no where phase != .installed:
            Button("Install") { model.prepare(ext) }.buttonStyle(.borderedProminent).disabled(busy || ext.killListed)
        case .older where phase != .installed:
            HStack {
                Button("Uninstall…") { model.uninstall(ext) }.disabled(busy)
                Button("Update") { model.prepare(ext) }.buttonStyle(.borderedProminent).disabled(busy)
            }
        default:
            HStack {
                Label("Installed", systemImage: "checkmark.circle.fill").foregroundStyle(.green).font(.callout)
                Button("Uninstall…") { model.uninstall(ext) }.disabled(busy)
            }
        }
    }

    @ViewBuilder private var status: some View {
        switch model.phases[ext.name] {
        case .downloading(let s), .installing(let s):
            HStack(spacing: 8) { ProgressView().controlSize(.small); Text(s).font(.callout).foregroundStyle(.secondary) }
        case .confirm:
            if let d = model.downloads[ext.name] { confirm(d) }
        case .installed:
            Label("Installed. Its commands are in root search now; set aliases, hotkeys and preferences in Settings → Extensions.", systemImage: "checkmark.circle.fill")
                .font(.callout).foregroundStyle(.green).fixedSize(horizontal: false, vertical: true)
        case .failed(let why):
            VStack(alignment: .leading, spacing: 6) {
                Label("Couldn't install", systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.callout.weight(.medium))
                Text(why).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                Button("Try Again") { model.prepare(ext) }.controlSize(.small)
            }
            .padding(10)
            .background(RoundedRectangle(cornerRadius: 8).fill(Color.orange.opacity(0.08)))
        case nil:
            EmptyView()
        }
    }

    private static let symbols = ["network": "network", "fs": "doc", "homedir": "house", "child_process": "terminal", "applescript": "applescript",
                                  "native": "cpu", "clipboard": "doc.on.clipboard", "selection": "text.cursor", "oauth": "person.badge.key",
                                  "ai": "sparkles", "env": "gearshape", "menubar": "menubar.rectangle", "browser": "safari", "windows": "macwindow"]

    /// What the scan found, before anything is built; capabilities new in an update are marked.
    private func confirm(_ d: StoreDownload) -> some View {
        let had = Set(model.lock[ext.name]?["capabilities"] as? [String] ?? [])
        let updating = model.installed(ext) != .no
        return VStack(alignment: .leading, spacing: 8) {
            Text(updating ? "Update \(ext.title)?" : "Install \(ext.title)?").font(.headline)
            Text("\(d.files) files (\(ByteCountFormatter.string(fromByteCount: Int64(d.bytes), countStyle: .file))) from raycast/extensions@\(ext.commit.prefix(7)), each matching GitHub's hash. It's built on this Mac with the pinned toolchain; no install scripts run.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Text("What it can do (static scan of its source)").font(.callout.weight(.medium)).padding(.top, 2)
            if d.scan.capabilities.isEmpty { Text("Nothing notable found.").font(.callout) }
            ForEach(d.scan.capabilities, id: \.key) { c in
                HStack(spacing: 8) {
                    Image(systemName: Self.symbols[c.key] ?? "circle").frame(width: 18).foregroundStyle(.secondary)
                    Text(c.description.prefix(1).uppercased() + c.description.dropFirst()).font(.callout)
                    if updating, !had.contains(c.key) { Text("NEW").font(.caption2.weight(.bold)).foregroundStyle(.orange) }
                    Spacer()
                    Text("\(c.files.count) file\(c.files.count == 1 ? "" : "s")").font(.caption).foregroundStyle(.tertiary).help(c.files.joined(separator: "\n"))
                }
            }
            ForEach(Array(d.scan.warnings.enumerated()), id: \.offset) { _, w in
                Label(w.trimmingCharacters(in: .whitespaces), systemImage: w.hasPrefix("   ") ? "arrow.turn.down.right" : "exclamationmark.triangle")
                    .font(.caption).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
            }
            Text("Dependencies: \(d.scan.dependencies.isEmpty ? "none" : d.scan.dependencies.joined(separator: ", "))").font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            Hint(Settings.shared.data.sandboxExtensions ? "It runs in a macOS sandbox: the network and its own files, plus what's listed here. Never BetterPalette's clipboard or secrets."
                                                       : "The extension sandbox is OFF (Privacy page): it would run with your full permissions.")
            HStack {
                Spacer()
                Button("Cancel") { model.cancel(ext.name) }
                Button(updating ? "Update" : "Install") { model.confirm(ext.name) }.buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 10).fill(Color.primary.opacity(0.04)))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.accentColor.opacity(0.4)))
    }

    private func section<C: View>(_ title: String, @ViewBuilder _ content: () -> C) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.system(size: 12, weight: .semibold)).foregroundStyle(.secondary)
            VStack(alignment: .leading, spacing: 8) { content() }
                .padding(12)
                .background(RoundedRectangle(cornerRadius: 10).fill(Color.primary.opacity(0.04)))
        }
    }
}
