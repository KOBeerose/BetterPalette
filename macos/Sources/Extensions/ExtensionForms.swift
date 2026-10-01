// Forms in the palette: an extension's Form view and our own preferences form share one model.
//
// Each field is a row (title, value on the right). ↵ edits the selected field: text fields are
// edited in the search field (password fields in a secure field laid over it), checkboxes toggle,
// dropdowns open a filterable list of their options. Typing on a text row starts editing it, space
// toggles a checkbox, ⇥ / ⇧⇥ move between fields. ⌘↵ runs the form's first action
// (Action.SubmitForm gets every field's value, as Vicinae's host does:
// .examples/vicinae/src/server/src/extension/extension-action-panel-builder.cpp:44-55).
//
// The preferences form lists the extension's and the command's manifest preferences. It opens by
// itself when a command has required preferences without a value, from ⌘K → Configure Extension,
// and from openExtensionPreferences(). Values are saved to extensions/<name>/preferences.json
// (0600, passwords included, never the Keychain); the command is then started or restarted.

import AppKit

struct ExtFormField {
    enum Kind { case text, password, textArea, checkbox, dropdown, date, tags, file, description }

    let id: String
    let kind: Kind
    var title: String
    var placeholder: String?
    var info: String?
    var error: String?
    var label: String? // a checkbox's text
    var options: [(title: String, value: String)] = []
    var onChange: String?
    var value: Any? // a controlled value from the extension
    var valueCount: Int? // its eventCount (text fields, use-event-counted.ts)
    var defaultValue: Any?
    var storeValue = false
    var required = false
    var text: String? // Form.Description

    init?(_ node: ExtNode) {
        let kinds: [String: Kind] = ["text-field": .text, "password-field": .password, "text-area-field": .textArea, "checkbox-field": .checkbox,
                                     "dropdown-field": .dropdown, "date-picker-field": .date, "tag-picker-field": .tags,
                                     "file-picker-field": .file, "form-description": .description]
        guard let kind = kinds[node.type] else { return nil }
        self.kind = kind
        id = node.string("id") ?? "\(node.type)-\(node.string("title") ?? "")"
        title = node.string("title") ?? (kind == .checkbox ? node.string("label") : nil) ?? ""
        placeholder = node.string("placeholder")
        info = node.string("info")
        error = node.string("error")
        label = node.string("label")
        onChange = node.string("onChange")
        if let d = node["value"] as? [String: Any], d["eventCount"] != nil {
            value = d["value"]
            valueCount = (d["eventCount"] as? NSNumber)?.intValue
        } else {
            value = node["value"]
        }
        defaultValue = node["defaultValue"]
        storeValue = node.bool("storeValue") ?? false
        text = node.string("text")
        func walk(_ n: ExtNode) {
            for c in n.children {
                if c.type == "dropdown-item" || c.type == "tag-picker-item", let v = c.string("value") { options.append((c.string("title") ?? v, v)) }
                if c.type == "dropdown-section" { walk(c) }
            }
        }
        walk(node)
    }

    init(preference p: ExtPreference) {
        switch p.type {
        case "password": kind = .password
        case "checkbox": kind = .checkbox
        case "dropdown": kind = .dropdown
        default: kind = .text // textfield, appPicker, file, directory: a path or name as text
        }
        id = p.name
        title = p.title
        placeholder = p.placeholder
        info = p.description.isEmpty ? nil : p.description
        label = p.label
        options = p.options
        defaultValue = p.defaultValue
        required = p.required
    }

    var isTextLike: Bool { [.text, .password, .textArea, .date, .file].contains(kind) }

    var kindDefault: Any {
        switch kind {
        case .checkbox: return false
        case .dropdown: return options.first?.value ?? ""
        case .tags, .file: return [String]()
        case .date: return NSNull()
        default: return ""
        }
    }

    func display(_ value: Any?) -> String {
        switch kind {
        case .password: return (value as? String ?? "").isEmpty ? "" : "••••••••"
        case .checkbox:
            let on = (value as? Bool) ?? ((value as? NSNumber)?.boolValue ?? false)
            return (on ? "☑" : "☐") + (label.map { " \($0)" } ?? (on ? " On" : " Off"))
        case .dropdown:
            let v = value as? String ?? ""
            return options.first { $0.value == v }?.title ?? v
        case .tags, .file:
            let list = value as? [String] ?? []
            return list.map { v in options.first { $0.value == v }?.title ?? v }.joined(separator: ", ")
        case .date:
            guard let s = value as? String, !s.isEmpty else { return "" }
            return Self.parseDate(s)?.formatted(date: .abbreviated, time: .shortened) ?? s
        default:
            guard let s = value as? String else { return "" }
            return s.replacingOccurrences(of: "\n", with: " ⏎ ")
        }
    }

    /// Dates arrive as ISO strings (JSON of a JS Date); they're edited as "2026-10-01 14:00", which
    /// JavaScript's Date parses as local time.
    static func parseDate(_ s: String) -> Date? {
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return iso.date(from: s) ?? ISO8601DateFormatter().date(from: s)
    }

    func editableText(_ value: Any?) -> String {
        guard let s = value as? String else { return "" }
        if kind == .date, let d = Self.parseDate(s) {
            let f = DateFormatter()
            f.dateFormat = "yyyy-MM-dd HH:mm"
            return f.string(from: d)
        }
        return s
    }

    var icon: NSImage? {
        let names: [Kind: String] = [.text: "character.cursor.ibeam", .password: "key", .textArea: "text.alignleft", .checkbox: "checkmark.square",
                                     .dropdown: "chevron.up.chevron.down", .date: "calendar", .tags: "tag", .file: "doc", .description: "info.circle"]
        return Icons.symbol(names[kind] ?? "square.dashed")
    }
}

struct FormEdit {
    var field: ExtFormField
    var key: Int
    var index: Int
    var draft: String
}

struct FormPick {
    var field: ExtFormField
    var key: Int
    var index: Int
}

/// An open ActionPanel.Submenu: the item it belongs to and the submenu titles down to it.
struct ActionMenu {
    var itemID: String?
    var path: [String]
}

struct PrefsForm {
    /// What saving does: start the command (it was blocked on missing values), restart it (it was
    /// running), or just save (opened from root search).
    enum After { case launch, relaunch, close }
    var fields: [ExtFormField]
    var after: After
    /// The command's arguments rather than its preferences: saving runs the command with them.
    var arguments = false
    /// Opened because required values are missing (the command couldn't start).
    var blocked = false
}

extension ExtensionView {
    /// The form on screen: the preferences form, or the extension's own Form view.
    var activeForm: (fields: [ExtFormField], key: Int)? {
        if let p = prefsForm { return (p.fields, -1) }
        if let c = current, c.kind == "form", failure == nil { return (c.fields, stack.count - 1) }
        return nil
    }

    /// A form, an edit or an option list replaces the extension's own rows and search.
    var overlayActive: Bool { editing != nil || picker != nil || actionMenu != nil || activeForm != nil }

    // MARK: Action submenus

    func openActionMenu(_ action: ExtAction, itemID: String?) {
        if let h = action.onOpen { host.activate(h) }
        var path = actionMenu?.path ?? []
        if actionMenu == nil || actionMenu?.itemID != itemID { path = [] }
        actionMenu = ActionMenu(itemID: itemID, path: path + [action.title])
        overlayQuery = ""
        preferredSelection = 0
        onChange(true)
    }

    /// The open submenu's actions, looked up in the latest render (onOpen may have filled it in).
    var actionMenuItems: [ExtAction] {
        guard let menu = actionMenu else { return [] }
        var list: [ExtAction]
        if let id = menu.itemID, let item = visible.first(where: { $0.id == id }) { list = item.actions } else { list = rootOrEmptyActions }
        for title in menu.path {
            guard let sub = list.first(where: { $0.title == title && $0.submenu != nil })?.submenu else { return [] }
            list = sub
        }
        let q = overlayQuery.lowercased()
        return q.isEmpty ? list : list.filter { $0.title.lowercased().contains(q) }
    }

    private var rootOrEmptyActions: [ExtAction] {
        guard let screen = current else { return [] }
        return visible.isEmpty && !screen.emptyActions.isEmpty ? screen.emptyActions : screen.rootActions
    }

    func formValue(_ field: ExtFormField, key: Int) -> Any? { formValues[key]?[field.id] }

    // MARK: Values

    /// Resolves each field's value when a form renders: the extension's controlled value, else ours
    /// (remembered with storeValue, the default, or the kind's empty value).
    func syncFormValues(_ fields: [ExtFormField], key: Int) {
        var values = formValues[key] ?? [:]
        let counts = formCounts[key] ?? [:]
        for f in fields where f.kind != .description {
            if let v = f.value, !(v is NSNull) {
                if f.valueCount == nil || f.valueCount! >= counts[f.id, default: 0] { values[f.id] = v }
            } else if values[f.id] == nil {
                var v: Any?
                if f.storeValue, let s = storedState("form.\(host.command.name).\(f.id)") { v = f.kind == .checkbox ? (s == "true") : s }
                if v == nil, let d = f.defaultValue, !(d is NSNull) { v = d }
                if f.kind == .dropdown, let s = v as? String, !f.options.contains(where: { $0.value == s }) { v = nil }
                let resolved = v ?? f.kindDefault
                values[f.id] = resolved
                // Raycast fires a dropdown's onChange with its first value.
                if f.kind == .dropdown, f.value == nil, let h = f.onChange, let s = resolved as? String, !s.isEmpty { host.activate(h, [s]) }
            }
        }
        formValues[key] = values
    }

    private func setFormValue(_ field: ExtFormField, key: Int, _ value: Any) {
        formValues[key, default: [:]][field.id] = value
        guard key >= 0 else { return } // the preferences form is ours
        let count = formCounts[key, default: [:]][field.id, default: 0] + 1
        formCounts[key, default: [:]][field.id] = count
        if field.storeValue {
            let s = (value as? Bool).map { $0 ? "true" : "false" } ?? (value as? String)
            storeState("form.\(host.command.name).\(field.id)", s)
        }
        if let h = field.onChange { host.activate(h, field.isTextLike ? [value, count] : [value]) }
    }

    /// Action.SubmitForm's argument: every field's value by id.
    func formSubmission(key: Int) -> [String: Any] {
        var out: [String: Any] = [:]
        for f in current?.fields ?? [] where f.kind != .description {
            out[f.id] = formValues[key]?[f.id] ?? f.kindDefault
        }
        return out
    }

    // MARK: Rows, actions, footer

    func overlayRows() -> [Row]? {
        if actionMenu != nil {
            let items = actionMenuItems
            if items.isEmpty { return [Row(title: current?.isLoading == true ? "Loading…" : "No actions", subtitle: "", icon: Icons.symbol("ellipsis.circle"))] }
            return items.map { a in
                Row(title: a.submenu == nil ? a.title : a.title + " ›", subtitle: "", accessory: a.shortcut?.label ?? "",
                    icon: ExtIcons.image(a.icon, assets: host.ext.assets, size: 20))
            }
        }
        if let e = editing {
            let shown = e.field.kind == .password ? (secureEditor == nil ? e.field.display(e.draft) : "••••••••") : e.field.display(e.draft)
            return [Row(title: e.field.title, subtitle: "↵ saves  ·  esc cancels", accessory: shown, icon: e.field.icon)]
        }
        if let p = picker {
            let options = pickerOptions
            if options.isEmpty { return [Row(title: "No matching options", subtitle: "", icon: Icons.symbol("magnifyingglass"))] }
            let current = formValue(p.field, key: p.key)
            let chosen = Set((current as? [String]) ?? [(current as? String) ?? ""])
            return options.map { Row(title: $0.title, subtitle: "", accessory: chosen.contains($0.value) ? "✓" : "", icon: nil) }
        }
        guard let form = activeForm else { return nil }
        if form.fields.isEmpty {
            return [Row(title: "\(host.ext.title) has no preferences", subtitle: "", icon: Icons.symbol("gearshape"))]
        }
        var rows = form.fields.map { f -> Row in
            if f.kind == .description {
                return Row(title: f.text ?? "", subtitle: f.title, icon: f.icon)
            }
            let value = formValue(f, key: form.key)
            let shown = f.display(value)
            let empty = !(ExtPreference.hasValue(value))
            var subtitle = f.info ?? f.placeholder ?? ""
            if empty && f.required { subtitle = "Required" + (subtitle.isEmpty ? "" : "  ·  \(subtitle)") }
            if let error = f.error, !error.isEmpty { subtitle = "⚠︎ \(error)" }
            var icon = f.icon
            if f.kind == .checkbox, (value as? Bool) ?? ((value as? NSNumber)?.boolValue ?? false) { icon = Icons.symbol("checkmark.square.fill") }
            return Row(title: f.title + (f.required ? " *" : ""), subtitle: subtitle, accessory: shown, icon: icon)
        }
        if prefsForm?.arguments == true { rows[0].section = "\(host.command.title) needs its arguments" }
        else if prefsForm?.blocked == true { rows[0].section = "\(host.ext.title) needs a few settings first" }
        return rows
    }

    private var pickerOptions: [(title: String, value: String)] {
        guard let p = picker else { return [] }
        let q = overlayQuery.lowercased()
        return q.isEmpty ? p.field.options : p.field.options.filter { $0.title.lowercased().contains(q) || $0.value.lowercased().contains(q) }
    }

    /// The form's own actions: Save for preferences, the extension's action panel for its forms.
    private var formActions: [(title: String, shortcut: String?, run: () -> Void)] {
        if let p = prefsForm {
            return [(p.arguments ? "Run \(host.command.title)" : "Save Preferences", nil, { [weak self] in self?.savePreferences() }),
                    ("Cancel", "esc", { [weak self] in _ = self?.closeOverlay() })]
        }
        return (current?.rootActions ?? []).map { a in (a.title, a.shortcut?.label, { [weak self] in self?.run(a) }) }
    }

    func overlayActions(at index: Int) -> [PaletteAction]? {
        var list: [(title: String, shortcut: String?, run: () -> Void)] = []
        if let menu = actionMenu {
            let items = actionMenuItems
            if items.indices.contains(index) {
                let a = items[index]
                list.append((a.title, nil, { [weak self] in
                    guard let self else { return }
                    if a.submenu != nil { self.openActionMenu(a, itemID: menu.itemID); return }
                    self.actionMenu = nil
                    self.overlayQuery = ""
                    self.onChange(true)
                    self.run(a, itemID: menu.itemID)
                }))
            }
            list.append(("Back", "esc", { [weak self] in _ = self?.closeOverlay() }))
        } else if let e = editing {
            list.append(("Save \(e.field.title)", nil, { [weak self] in self?.commitEdit() }))
            if let primary = formActions.first { list.append(("Save and \(primary.title)", nil, { [weak self] in self?.commitEdit(); primary.run() })) }
            list.append(("Cancel Editing", "esc", { [weak self] in self?.cancelEdit() }))
        } else if picker != nil {
            let options = pickerOptions
            if options.indices.contains(index) {
                let option = options[index]
                list.append(("Choose \(option.title)", nil, { [weak self] in self?.pick(option.value) }))
            }
            list.append(("Back to the Form", "esc", { [weak self] in _ = self?.closeOverlay() }))
        } else if let form = activeForm {
            if form.fields.indices.contains(index) {
                let f = form.fields[index], key = form.key
                switch f.kind {
                case .checkbox: list.append(("Toggle \(f.title)", nil, { [weak self] in self?.toggle(f, key: key, index: index) }))
                case .dropdown, .tags: list.append(("Choose \(f.title)…", nil, { [weak self] in self?.beginPick(f, key: key, index: index) }))
                case .description: break
                default: list.append(("Edit \(f.title)", nil, { [weak self] in self?.beginEdit(f, key: key, index: index, initial: nil) }))
                }
            }
            list += formActions
        } else {
            return nil
        }
        var out = list.enumerated().map { i, a in
            PaletteAction(title: a.title, shortcut: i == 0 ? "↵" : i == 1 ? "⌘↵" : a.shortcut ?? "", run: a.run)
        }
        if prefsForm == nil, editing == nil, picker == nil { out.append(configureAction) }
        return out
    }

    var overlayFooter: String? {
        if let menu = actionMenu { return "\(menu.path.joined(separator: " › "))  ·  ↵ run  ·  esc back" }
        if let e = editing { return "Editing \(e.field.title)  ·  ↵ save  ·  ⇥ next field  ·  esc cancel" }
        if let p = picker { return "\(p.field.title)  ·  ↵ choose  ·  esc back" }
        if let p = prefsForm { return "\(title)  ·  ↵ edit  ·  ⌘↵ \(p.arguments ? "run" : "save")  ·  esc cancel" }
        if activeForm != nil { return "\(title)  ·  ↵ edit field  ·  ⌘↵ \(formActions.first?.title ?? "submit")" }
        return nil
    }

    // MARK: Typing

    func overlayQueryChanged(_ text: String) {
        if editing != nil { editing?.draft = text; overlayQuery = text; return }
        if picker != nil || actionMenu != nil {
            if text != overlayQuery { overlayQuery = text; preferredSelection = 0 }
            return
        }
        guard let form = activeForm, !text.isEmpty, form.fields.indices.contains(selectedIndex) else { overlayQuery = ""; return }
        let f = form.fields[selectedIndex]
        overlayQuery = ""
        switch f.kind {
        case .checkbox:
            if text == " " { toggle(f, key: form.key, index: selectedIndex) }
            onChange(false) // clear the typed character from the search field
        case .dropdown, .tags:
            beginPick(f, key: form.key, index: selectedIndex, filter: text)
        case .description:
            onChange(false)
        default:
            beginEdit(f, key: form.key, index: selectedIndex, initial: text)
        }
    }

    /// ⇥ / ⇧⇥: save the field being edited and move to the next (previous) one.
    func cycleFormField(_ delta: Int) -> Bool {
        guard let form = activeForm, !form.fields.isEmpty else { return false }
        var index = selectedIndex
        if let e = editing { index = e.index; commitEdit() } else if let p = picker { index = p.index; _ = closeOverlay() }
        preferredSelection = (index + delta + form.fields.count) % form.fields.count
        selectedIndex = preferredSelection!
        onChange(true)
        return true
    }

    // MARK: Editing

    func beginEdit(_ field: ExtFormField, key: Int, index: Int, initial: String?) {
        let currentText = field.editableText(formValue(field, key: key))
        let start = initial ?? currentText
        editing = FormEdit(field: field, key: key, index: index, draft: start)
        overlayQuery = start
        if field.kind == .password, beginSecureEdit(initial: start) {
            editing?.draft = ""
            overlayQuery = ""
            searchField?.stringValue = ""
        }
        onChange(true)
    }

    func commitEdit() {
        guard let e = editing else { return }
        let value = secureEditor?.stringValue ?? e.draft
        endSecureEdit()
        editing = nil
        overlayQuery = ""
        setFormValue(e.field, key: e.key, value)
        preferredSelection = e.index
        onChange(true)
    }

    func cancelEdit() {
        guard let e = editing else { return }
        endSecureEdit()
        editing = nil
        overlayQuery = ""
        preferredSelection = e.index
        onChange(true)
    }

    private func toggle(_ field: ExtFormField, key: Int, index: Int) {
        let v = formValue(field, key: key)
        let on = (v as? Bool) ?? ((v as? NSNumber)?.boolValue ?? false)
        setFormValue(field, key: key, !on)
        preferredSelection = index
        onChange(true)
    }

    private func beginPick(_ field: ExtFormField, key: Int, index: Int, filter: String = "") {
        picker = FormPick(field: field, key: key, index: index)
        overlayQuery = filter
        let v = formValue(field, key: key) as? String
        preferredSelection = filter.isEmpty ? field.options.firstIndex { $0.value == v } : 0
        onChange(true)
    }

    private func pick(_ value: String) {
        guard let p = picker else { return }
        picker = nil
        overlayQuery = ""
        if p.field.kind == .tags {
            var list = formValue(p.field, key: p.key) as? [String] ?? []
            if let i = list.firstIndex(of: value) { list.remove(at: i) } else { list.append(value) }
            setFormValue(p.field, key: p.key, list)
        } else {
            setFormValue(p.field, key: p.key, value)
        }
        preferredSelection = p.index
        onChange(true)
    }

    /// Esc / ⌫ on an empty field: leave the edit, the option list or the preferences form.
    func closeOverlay() -> Bool {
        if var menu = actionMenu {
            menu.path.removeLast()
            actionMenu = menu.path.isEmpty ? nil : menu
            overlayQuery = ""
            onChange(true)
            return true
        }
        if editing != nil { cancelEdit(); return true }
        if let p = picker {
            picker = nil
            overlayQuery = ""
            preferredSelection = p.index
            onChange(true)
            return true
        }
        guard let p = prefsForm else { return false }
        prefsForm = nil
        overlayQuery = ""
        switch p.after {
        case .launch, .close: host.onPopToRoot() // the command never ran
        case .relaunch: onChange(true)
        }
        return true
    }

    /// A push or pop replaced the view: drop any edit in progress.
    func endOverlays(keepPrefs: Bool) {
        endSecureEdit()
        editing = nil
        picker = nil
        actionMenu = nil
        if !keepPrefs { prefsForm = nil }
        overlayQuery = ""
    }

    // MARK: Password fields

    /// Lays an NSSecureTextField over the palette's search field while a password is edited.
    private func beginSecureEdit(initial: String) -> Bool {
        guard let field = searchField, let container = field.superview, let window = field.window else { return false }
        let secure = NSSecureTextField(frame: field.frame)
        secure.isBordered = false
        secure.drawsBackground = false
        secure.focusRingType = .none
        secure.font = field.font
        secure.textColor = field.textColor
        secure.cell?.usesSingleLineMode = true
        secure.cell?.isScrollable = true
        secure.placeholderString = editing?.field.placeholder ?? editing?.field.title
        secure.stringValue = initial
        container.addSubview(secure)
        field.isHidden = true
        window.makeFirstResponder(secure)
        secure.currentEditor()?.moveToEndOfDocument(nil)
        secureEditor = secure
        // Hiding the palette cancels the edit, so the search field is never left hidden.
        secureObserver = NotificationCenter.default.addObserver(forName: NSWindow.didResignKeyNotification, object: window, queue: .main) { [weak self] _ in
            self?.cancelEdit()
        }
        return true
    }

    /// The view is going away (another command opened): never leave the search field hidden.
    func removeSecureEditor() { endSecureEdit() }

    private func endSecureEdit() {
        guard let secure = secureEditor else { return }
        secureEditor = nil
        if let o = secureObserver { NotificationCenter.default.removeObserver(o) }
        secureObserver = nil
        let window = secure.window
        secure.stringValue = ""
        secure.removeFromSuperview()
        searchField?.isHidden = false
        if let f = searchField { window?.makeFirstResponder(f) }
    }

    // MARK: Preferences

    /// Shows the preferences form for this command (the extension's and the command's preferences).
    func showPreferences(after: PrefsForm.After, blocked: Bool = false) {
        let declared = ExtensionRegistry.declaredPreferences(host.ext, host.command)
        let fields = declared.map(ExtFormField.init(preference:))
        let values = ExtensionRegistry.preferences(host.ext, host.command).values
        var mine: [String: Any] = [:]
        for f in fields { mine[f.id] = values[f.id] ?? f.kindDefault }
        formValues[-1] = mine
        endOverlays(keepPrefs: true)
        // A running command restarts with the new values; one that never started starts or just saves.
        var mode = after
        if mode == .relaunch && !hasRendered && !host.isRunning { mode = host.command.isView ? .launch : .close }
        prefsForm = PrefsForm(fields: fields, after: mode, blocked: blocked)
        preferredSelection = fields.firstIndex { $0.required && !ExtPreference.hasValue(mine[$0.id]) } ?? 0
        selectedIndex = preferredSelection ?? 0
        onChange(true)
    }

    /// Starts the command, asking for its required arguments first (openExtension / launchCommand).
    func start() {
        if ExtensionRegistry.missingArguments(host.command, host.launchOptions.arguments).isEmpty {
            // Last session's results right away; the live render replaces them in a moment.
            if host.launchOptions.arguments.isEmpty, let cached = RenderCache.load(ext: host.ext, command: host.command) { showCached(cached) }
            host.start()
        } else { showArguments() }
    }

    /// The command's arguments as a form; "Run" starts the command with them.
    func showArguments() {
        let fields = ExtensionRegistry.declaredArguments(host.command).map(ExtFormField.init(preference:))
        var mine: [String: Any] = [:]
        for f in fields { mine[f.id] = host.launchOptions.arguments[f.id] ?? f.kindDefault }
        formValues[-1] = mine
        endOverlays(keepPrefs: false)
        prefsForm = PrefsForm(fields: fields, after: .launch, arguments: true)
        preferredSelection = 0
        selectedIndex = 0
        onChange(true)
    }

    func savePreferences() {
        guard let p = prefsForm else { return }
        let values = formValues[-1] ?? [:]
        if p.arguments {
            if let missing = p.fields.firstIndex(where: { $0.required && !ExtPreference.hasValue(values[$0.id]) }) {
                host.onToast("\(p.fields[missing].title) is required", "Failure")
                preferredSelection = missing
                onChange(true)
                return
            }
            host.launchOptions.arguments = values.filter { ExtPreference.hasValue($0.value) }
            prefsForm = nil
            overlayQuery = ""
            if !host.command.isView { host.onCloseMainWindow() }
            onChange(true)
            host.start()
            return
        }
        if let missing = p.fields.firstIndex(where: { $0.required && !ExtPreference.hasValue(values[$0.id]) }) {
            host.onToast("\(p.fields[missing].title) is required", "Failure")
            preferredSelection = missing
            onChange(true)
            return
        }
        let ids = Set(p.fields.map(\.id))
        guard ExtensionRegistry.savePreferences(host.ext, values.filter { ids.contains($0.key) }) else {
            host.onToast("Couldn't save \(ExtensionRegistry.preferencesFile(host.ext).path)", "Failure")
            return
        }
        prefsForm = nil
        overlayQuery = ""
        ExtensionHost.log("[\(host.ext.name)/\(host.command.name)] saved preferences (\(ids.sorted().joined(separator: ", ")))")
        switch p.after {
        case .launch:
            if !host.command.isView { host.onCloseMainWindow() }
            onChange(true)
            host.start()
        case .relaunch:
            resetForRelaunch()
            onChange(true)
            host.relaunch()
        case .close:
            host.onToast("Preferences saved", "Success")
            host.onPopToRoot()
        }
    }
}

extension ExtPreference {
    static func hasValue(_ v: Any?) -> Bool {
        guard let v, !(v is NSNull) else { return false }
        if let s = v as? String { return !s.isEmpty }
        if let a = v as? [Any] { return !a.isEmpty }
        return true
    }
}
