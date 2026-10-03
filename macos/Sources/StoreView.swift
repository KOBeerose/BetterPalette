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
                HStack(spacing: 7) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search Raycast's store…", text: $model.query).textFieldStyle(.plain)
                        .onChange(of: model.query) { _, _ in model.search() }
                        .onSubmit { model.search(debounce: false) }
                    if model.loading { ProgressView().controlSize(.small) }
                }
                .font(.system(size: 14))
                .padding(.horizontal, 10).frame(height: 32)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(0.06)))
                .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
                Button("Done", action: close).keyboardShortcut(.cancelAction).buttonStyle(PaneButton())
            }
            .padding(14)
            Divider()
            HStack(spacing: 0) {
                list.frame(width: 340)
                Divider()
                Group {
                    if let ext = model.selected { StoreDetail(model: model, ext: ext).id(ext.name) } else {
                        VStack(spacing: 8) {
                            Image(systemName: "bag").font(.system(size: 28)).foregroundStyle(.tertiary)
                            Text(model.error ?? (model.loading ? "Loading…" : "Nothing found")).foregroundStyle(.secondary).multilineTextAlignment(.center)
                        }
                        .padding().frame(maxWidth: .infinity, maxHeight: .infinity)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Divider()
            HStack(spacing: 6) {
                Image(systemName: "lock.shield").foregroundStyle(.secondary)
                Text("Only the listing comes from Raycast. Each extension is built on this Mac from its source on GitHub, every file hash-checked, with no install scripts, and runs in its own sandbox.")
                    .foregroundStyle(.secondary).lineLimit(2)
            }
            .font(.system(size: 11)).padding(.horizontal, 14).padding(.vertical, 8)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .frame(width: 960, height: 640)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var list: some View {
        List(selection: $model.selection) {
            if let error = model.error, model.results.isEmpty { Text(error).foregroundStyle(.secondary) }
            ForEach(model.results) { ext in
                HStack(spacing: 10) {
                    Group {
                        if let icon = model.icon(ext) { Image(nsImage: icon).resizable() } else { RoundedRectangle(cornerRadius: 7).fill(Color.primary.opacity(0.07)) }
                    }
                    .frame(width: 32, height: 32)
                    VStack(alignment: .leading, spacing: 2) {
                        HStack(spacing: 6) {
                            Text(ext.title).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                            switch model.installed(ext) {
                            case .current: StoreTag("Installed", color: .green)
                            case .older: StoreTag("Update", color: .accentColor)
                            case .no: EmptyView()
                            }
                        }
                        Text(ext.description).font(.system(size: 11.5)).foregroundStyle(.secondary).lineLimit(1)
                        Text("\(ext.author) · \(Self.count(ext.downloads)) installs").font(.system(size: 10.5)).foregroundStyle(.tertiary).lineLimit(1)
                    }
                }
                .padding(.vertical, 3)
                .tag(ext.name)
            }
        }
        .listStyle(.inset)
        .scrollContentBackground(.hidden)
    }

    static func count(_ n: Int) -> String {
        n >= 1_000_000 ? String(format: "%.1fM", Double(n) / 1e6) : n >= 1000 ? String(format: "%.1fk", Double(n) / 1e3) : "\(n)"
    }
}

private struct StoreTag: View {
    let text: String
    let color: Color
    init(_ text: String, color: Color) { self.text = text; self.color = color }
    var body: some View {
        Text(text).font(.system(size: 10, weight: .semibold)).foregroundStyle(color)
            .padding(.horizontal, 5).padding(.vertical, 1.5)
            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(color.opacity(0.14)))
    }
}

private struct StoreDetail: View {
    @ObservedObject var model: StoreModel
    let ext: StoreExtension

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                VStack(spacing: 6) {
                    Group {
                        if let icon = model.icon(ext) { Image(nsImage: icon).resizable() } else { RoundedRectangle(cornerRadius: 12).fill(Color.primary.opacity(0.07)) }
                    }
                    .frame(width: 60, height: 60)
                    Text(ext.title).font(.system(size: 20, weight: .bold)).multilineTextAlignment(.center)
                    Text(ext.description).font(.system(size: 12.5)).foregroundStyle(.secondary).multilineTextAlignment(.center)
                        .frame(maxWidth: 420).fixedSize(horizontal: false, vertical: true)
                    Text("by \(ext.author)\(ext.authorHandle.isEmpty ? "" : " (@\(ext.authorHandle))") · \(StoreView.count(ext.downloads)) installs · updated \(ext.updated.formatted(date: .abbreviated, time: .omitted))")
                        .font(.system(size: 11.5)).foregroundStyle(.tertiary).multilineTextAlignment(.center)
                    button.padding(.top, 8)
                }
                .frame(maxWidth: .infinity)
                if let why = Settings.shared.policy.extensionBlockReason(ext.name) { ManagedNote(why).padding(.top, 12) }
                if ext.killListed {
                    Label("Raycast has pulled this extension from the store.", systemImage: "exclamationmark.octagon.fill").foregroundStyle(.red).font(.callout).padding(.top, 12)
                }
                status.padding(.top, 14)
                if !ext.commands.isEmpty {
                    CardTitle("Commands", trailing: "\(ext.commands.count)")
                    SettingsCard {
                        ForEach(Array(ext.commands.enumerated()), id: \.element.name) { i, c in
                            if i > 0 { RowDivider() }
                            VStack(alignment: .leading, spacing: 2) {
                                HStack(spacing: 6) {
                                    Text(c.title).font(.system(size: 13))
                                    if c.mode == "menu-bar" { StoreTag("Menu Bar", color: .secondary) }
                                }
                                if !c.description.isEmpty { Text(c.description).font(.system(size: 11.5)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
                            }
                            .padding(.horizontal, 14).padding(.vertical, 9)
                            .frame(maxWidth: .infinity, alignment: .leading)
                        }
                    }
                }
                CardTitle("Links")
                SettingsCard {
                    if let url = ext.storeURL { link("Raycast Store page", url) }
                    if ext.storeURL != nil, ext.sourceURL != nil { RowDivider() }
                    if let url = ext.sourceURL { link("Source on GitHub", url) }
                }
            }
            .padding(.horizontal, 22).padding(.vertical, 20)
        }
    }

    private func link(_ title: String, _ url: URL) -> some View {
        Button { NSWorkspace.shared.open(url) } label: {
            HStack {
                Text(title).font(.system(size: 13)).foregroundStyle(.primary)
                Spacer()
                Image(systemName: "arrow.up.right").font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
            }
            .padding(.horizontal, 14).frame(minHeight: 38).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder private var button: some View {
        let phase = model.phases[ext.name]
        let busy: Bool = { if case .downloading = phase { return true }; if case .installing = phase { return true }; return phase == .confirm }()
            || Settings.shared.policy.extensionBlockReason(ext.name) != nil
        switch model.installed(ext) {
        case .no where phase != .installed:
            Button { model.prepare(ext) } label: { Text("Install").frame(minWidth: 90) }.buttonStyle(PaneButton(prominent: true))
                .disabled(busy || ext.killListed).opacity(busy || ext.killListed ? 0.5 : 1)
        case .older where phase != .installed:
            HStack(spacing: 8) {
                Button("Uninstall…") { model.uninstall(ext) }.buttonStyle(PaneButton(destructive: true)).disabled(busy)
                Button { model.prepare(ext) } label: { Text("Update").frame(minWidth: 80) }.buttonStyle(PaneButton(prominent: true)).disabled(busy).opacity(busy ? 0.5 : 1)
            }
        default:
            HStack(spacing: 8) {
                Label("Installed", systemImage: "checkmark.circle.fill").foregroundStyle(.green).font(.system(size: 12.5, weight: .medium))
                Button("Uninstall…") { model.uninstall(ext) }.buttonStyle(PaneButton(destructive: true)).disabled(busy)
            }
        }
    }

    @ViewBuilder private var status: some View {
        switch model.phases[ext.name] {
        case .downloading(let s), .installing(let s):
            HStack(spacing: 8) { ProgressView().controlSize(.small); Text(s).font(.callout).foregroundStyle(.secondary) }.frame(maxWidth: .infinity)
        case .confirm:
            if let d = model.downloads[ext.name] { confirm(d) }
        case .installed:
            Label("Installed. Its commands are in root search now; its page in Settings has its preferences, aliases and hotkeys.", systemImage: "checkmark.circle.fill")
                .font(.callout).foregroundStyle(.green).fixedSize(horizontal: false, vertical: true)
        case .failed(let why):
            VStack(alignment: .leading, spacing: 6) {
                Label("Couldn't install", systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.callout.weight(.medium))
                Text(why).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                Button("Try Again") { model.prepare(ext) }.buttonStyle(PaneButton())
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.orange.opacity(0.08)))
        case nil:
            EmptyView()
        }
    }

    /// What the scan found, before anything is built; capabilities new in an update are marked.
    private func confirm(_ d: StoreDownload) -> some View {
        let had = Set(model.lock[ext.name]?["capabilities"] as? [String] ?? [])
        let updating = model.installed(ext) != .no
        return VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 4) {
                Text(updating ? "Update \(ext.title)?" : "Install \(ext.title)?").font(.system(size: 14, weight: .semibold))
                Text("\(d.files) files (\(ByteCountFormatter.string(fromByteCount: Int64(d.bytes), countStyle: .file))) from raycast/extensions@\(ext.commit.prefix(7)), each matching GitHub's hash. It's built on this Mac with the pinned toolchain; no install scripts run.")
                    .font(.system(size: 11.5)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            .padding(14)
            RowDivider(inset: 0)
            if d.scan.capabilities.isEmpty { InfoRow(label: "Nothing notable found in its source") { EmptyView() } }
            ForEach(Array(d.scan.capabilities.enumerated()), id: \.element.key) { i, c in
                if i > 0 { RowDivider(inset: 44) }
                HStack(spacing: 10) {
                    Image(systemName: ExtCapability.symbol(c.key)).font(.system(size: 13)).foregroundStyle(.secondary).frame(width: 20)
                    Text(ExtCapability.info[c.key] != nil ? ExtCapability.label(c.key) : c.description.prefix(1).uppercased() + c.description.dropFirst()).font(.system(size: 13))
                    if updating, !had.contains(c.key) { StoreTag("New", color: .orange) }
                    Spacer()
                    Text("\(c.files.count) file\(c.files.count == 1 ? "" : "s")").font(.system(size: 11.5)).foregroundStyle(.tertiary).help(c.files.joined(separator: "\n"))
                }
                .padding(.horizontal, 14).frame(minHeight: 36)
            }
            VStack(alignment: .leading, spacing: 6) {
                ForEach(Array(d.scan.warnings.enumerated()), id: \.offset) { _, w in
                    Label(w.trimmingCharacters(in: .whitespaces), systemImage: w.hasPrefix("   ") ? "arrow.turn.down.right" : "exclamationmark.triangle")
                        .font(.caption).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
                }
                Text("Dependencies: \(d.scan.dependencies.isEmpty ? "none" : d.scan.dependencies.joined(separator: ", "))").font(.system(size: 11.5)).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                Hint(Settings.shared.data.sandboxExtensions ? "It runs in a macOS sandbox: the network and its own files, plus what's listed here. Never BetterPalette's clipboard history or secrets."
                                                           : "The extension sandbox is off (Privacy & Permissions): it would run with your full permissions.")
                    .font(.system(size: 11.5))
                HStack {
                    Spacer()
                    Button("Cancel") { model.cancel(ext.name) }.buttonStyle(PaneButton())
                    Button(updating ? "Update" : "Install") { model.confirm(ext.name) }.buttonStyle(PaneButton(prominent: true)).keyboardShortcut(.defaultAction)
                }
                .padding(.top, 4)
            }
            .padding(14)
        }
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.045)))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.accentColor.opacity(0.5)))
    }
}
