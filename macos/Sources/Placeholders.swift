// Dynamic placeholders, in Raycast's syntax (manual.raycast.com/dynamic-placeholders):
//   {cursor} {clipboard} {clipboard offset=1} {selection} {uuid}
//   {date} {time} {datetime} {day}, each with format="yyyy-MM-dd", locale="fr-FR", offset="+3d -2h"
//   {argument name="tone" default="happy" options="happy, sad"} {snippet name="Signature"}
//   modifiers after pipes: {clipboard | trim | uppercase}, lowercase, percent-encode, json-stringify, raw
// Shared by snippets (paste and keyword expansion), quicklink URLs and AI command prompts.
// Pure functions over a Context: the caller supplies the clock, the clipboard, the selection and the
// other snippets, so tests inject fixed values and nothing here touches the pasteboard.
// Unknown names ({foo}, JSON, code) stay as typed, so old snippets keep their braces.

import Foundation

enum Placeholders {
    static let names: Set<String> = ["cursor", "clipboard", "selection", "uuid", "date", "time", "datetime", "day", "argument", "snippet"]

    /// One `{name key="value" | modifier}` in a text.
    struct Token {
        let range: Range<String.Index>
        let name: String
        let attributes: [String: String]
        let modifiers: [String]
    }

    /// An `{argument}` to ask for. Unnamed ones are separate, keyed "#1", "#2"…; named ones share a value.
    struct Argument: Equatable {
        let key: String
        let name: String
        let defaultValue: String
        let options: [String]
    }

    struct Context {
        var now = Date()
        var locale = Locale.autoupdatingCurrent
        var timeZone = TimeZone.autoupdatingCurrent
        var calendar = Calendar.autoupdatingCurrent
        /// Text of the clipboard (0) or an older copy from Clipboard History (1, 2…).
        var clipboard: (Int) -> String = { _ in "" }
        var selection: () -> String = { "" }
        var uuid: () -> String = { UUID().uuidString.lowercased() }
        /// Raw text of another snippet, by name ({snippet name=…}).
        var snippet: (String) -> String? = { _ in nil }
        /// Values typed for {argument}s, by Argument.key.
        var arguments: [String: String] = [:]
        /// For arguments without a value (quicklinks: the text typed after the keyword); empty = their default.
        var fallbackArgument = ""
        /// Applied to each value unless it says `raw` or `percent-encode` (quicklinks encode for the URL).
        var encode: ((String) -> String)? = nil
        /// Previews (Settings, the palette's detail pane): show ‹clipboard› and ‹argument› instead of reading them.
        var preview = false
    }

    struct Result: Equatable {
        var text: String
        /// Where {cursor} was, in characters from the start (nil: no {cursor}, the caret stays at the end).
        var cursor: Int?
        /// Characters after {cursor}: how far to move the caret back after pasting.
        var afterCursor: Int { cursor.map { text.count - $0 } ?? 0 }
    }

    /// Nested snippets deeper than this are dropped (a loop is caught sooner, by name).
    static let maxDepth = 8

    // MARK: Expanding

    /// `name`: the snippet being expanded, so it can't include itself.
    static func expand(_ text: String, _ ctx: Context, name: String? = nil) -> Result {
        guard text.contains("{") else { return Result(text: text, cursor: nil) }
        var walk = Walk(stack: name.map { [$0.lowercased()] } ?? [])
        return expand(text, ctx, &walk)
    }

    /// The {argument}s to ask for, in order, nested snippets included; repeated names once.
    static func arguments(in text: String, snippet: (String) -> String? = { _ in nil }, name: String? = nil) -> [Argument] {
        var out: [Argument] = []
        var walk = Walk(stack: name.map { [$0.lowercased()] } ?? [])
        visit(text, snippet, &walk) { t, key in
            guard t.name == "argument", !out.contains(where: { $0.key == key }) else { return }
            let options = (t.attributes["options"] ?? "").split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
            out.append(Argument(key: key, name: t.attributes["name"] ?? "Argument \(key.dropFirst())", defaultValue: t.attributes["default"] ?? "", options: options))
        }
        return out
    }

    /// Whether `placeholder` ("selection", "clipboard"…) appears, nested snippets included,
    /// so callers only read the selection or the clipboard history when a text asks for it.
    static func uses(_ placeholder: String, in text: String, snippet: (String) -> String? = { _ in nil }) -> Bool {
        guard text.contains("{") else { return false }
        var found = false
        var walk = Walk(stack: [])
        visit(text, snippet, &walk) { t, _ in if t.name == placeholder { found = true } }
        return found
    }

    private struct Walk {
        var stack: [String]
        var positional = 0
        var defaults: [String: String] = [:]
    }

    private static func expand(_ text: String, _ ctx: Context, _ walk: inout Walk) -> Result {
        var out = ""
        var cursor: Int?
        var last = text.startIndex
        for t in tokens(text) {
            out += text[last..<t.range.lowerBound]
            last = t.range.upperBound
            switch t.name {
            case "cursor":
                if cursor == nil { cursor = out.count } // only the first one counts
            case "snippet":
                let name = (t.attributes["name"] ?? "").lowercased()
                guard walk.stack.count < maxDepth, !walk.stack.contains(name), let raw = ctx.snippet(name) else { continue }
                walk.stack.append(name)
                var inner = ctx
                inner.encode = nil // encoded once, as a whole, below
                let r = expand(raw, inner, &walk)
                walk.stack.removeLast()
                if cursor == nil, let c = r.cursor, t.modifiers.isEmpty, ctx.encode == nil { cursor = out.count + c }
                out += finish(r.text, t.modifiers, ctx)
            default:
                out += finish(value(t, ctx, &walk), t.modifiers, ctx)
            }
        }
        out += text[last...]
        return Result(text: out, cursor: cursor)
    }

    /// Walks tokens in expansion order (into nested snippets, with the same loop guard and argument numbering).
    private static func visit(_ text: String, _ snippet: (String) -> String?, _ walk: inout Walk, _ body: (Token, String) -> Void) {
        for t in tokens(text) {
            if t.name == "snippet" {
                let name = (t.attributes["name"] ?? "").lowercased()
                body(t, "")
                guard walk.stack.count < maxDepth, !walk.stack.contains(name), let raw = snippet(name) else { continue }
                walk.stack.append(name)
                visit(raw, snippet, &walk, body)
                walk.stack.removeLast()
            } else if t.name == "argument" {
                body(t, argumentKey(t, &walk))
            } else {
                body(t, "")
            }
        }
    }

    private static func argumentKey(_ t: Token, _ walk: inout Walk) -> String {
        if let name = t.attributes["name"], !name.isEmpty { return name }
        walk.positional += 1
        return "#\(walk.positional)"
    }

    private static func value(_ t: Token, _ ctx: Context, _ walk: inout Walk) -> String {
        switch t.name {
        case "clipboard":
            return ctx.preview ? "‹clipboard›" : ctx.clipboard(max(0, Int(t.attributes["offset"] ?? "") ?? 0))
        case "selection":
            return ctx.preview ? "‹selection›" : ctx.selection()
        case "uuid":
            return ctx.uuid()
        case "argument":
            let key = argumentKey(t, &walk)
            if let v = ctx.arguments[key] { return v }
            if !ctx.fallbackArgument.isEmpty { return ctx.fallbackArgument }
            if let v = walk.defaults[key] { return v } // a repeated name keeps the first one's default
            let fallback = t.attributes["default"] ?? ""
            let shown = ctx.preview && fallback.isEmpty ? "‹\(t.attributes["name"] ?? "argument")›" : fallback
            walk.defaults[key] = shown
            return shown
        default:
            return date(t, ctx)
        }
    }

    // MARK: Dates

    private static func date(_ t: Token, _ ctx: Context) -> String {
        var calendar = ctx.calendar
        calendar.timeZone = ctx.timeZone
        let when = t.attributes["offset"].map { offset(ctx.now, by: $0, calendar: calendar) } ?? ctx.now
        let locale = t.attributes["locale"].map { Locale(identifier: $0) } ?? ctx.locale
        let format = t.attributes["format"] ?? (t.name == "day" ? "EEEE" : nil)
        if let format {
            let f = DateFormatter()
            f.locale = locale
            f.calendar = calendar
            f.timeZone = ctx.timeZone
            f.dateFormat = format
            return f.string(from: when)
        }
        let date: Date.FormatStyle.DateStyle = t.name == "time" ? .omitted : .abbreviated
        let time: Date.FormatStyle.TimeStyle = t.name == "date" ? .omitted : .shortened
        return when.formatted(Date.FormatStyle(date: date, time: time, locale: locale, calendar: calendar, timeZone: ctx.timeZone))
    }

    /// "+3d -2w +1M +1y +2h -30m": applied left to right; m is minutes, M months (as in Raycast).
    static func offset(_ date: Date, by spec: String, calendar: Calendar) -> Date {
        var out = date
        for part in spec.split(whereSeparator: { $0 == " " || $0 == "," }) {
            var s = Substring(part)
            var sign = 1
            if s.first == "+" { s = s.dropFirst() } else if s.first == "-" { sign = -1; s = s.dropFirst() }
            guard let unit = s.last, let n = Int(s.dropLast()) else { continue }
            let component: Calendar.Component
            switch unit {
            case "m": component = .minute
            case "h": component = .hour
            case "d": component = .day
            case "w": component = .weekOfYear
            case "M": component = .month
            case "y": component = .year
            default: continue
            }
            out = calendar.date(byAdding: component, value: sign * n, to: out) ?? out
        }
        return out
    }

    // MARK: Modifiers

    private static func finish(_ value: String, _ modifiers: [String], _ ctx: Context) -> String {
        var v = value
        for m in modifiers {
            switch m {
            case "uppercase": v = v.uppercased()
            case "lowercase": v = v.lowercased()
            case "trim": v = v.trimmingCharacters(in: .whitespacesAndNewlines)
            case "percent-encode": v = percentEncode(v)
            case "json-stringify": v = jsonStringify(v)
            default: break // raw, and anything unknown
            }
        }
        if let encode = ctx.encode, !modifiers.contains("raw"), !modifiers.contains("percent-encode") { v = encode(v) }
        return v
    }

    /// Like JavaScript's encodeURIComponent.
    static func percentEncode(_ s: String) -> String {
        s.addingPercentEncoding(withAllowedCharacters: uriComponent) ?? s
    }
    private static let uriComponent = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.!~*'()")

    /// A JSON string literal, quotes included (like JSON.stringify).
    static func jsonStringify(_ s: String) -> String {
        let encoder = JSONEncoder()
        encoder.outputFormatting = .withoutEscapingSlashes
        return (try? encoder.encode(s)).flatMap { String(data: $0, encoding: .utf8) } ?? "\"\(s)\""
    }

    // MARK: Parsing

    /// Every placeholder in `text`, in order. A brace pair must close on the same line and start
    /// with a known name, or it's left alone. Quotes may be straight or curly (TextEditor's smart quotes).
    static func tokens(_ text: String) -> [Token] {
        var out: [Token] = []
        var i = text.startIndex
        while let open = text[i...].firstIndex(of: "{") {
            var j = text.index(after: open)
            var quoted = false
            var close: String.Index?
            while j < text.endIndex {
                let c = text[j]
                if c == "\n" { break }
                if isQuote(c) { quoted.toggle() } else if c == "}" && !quoted { close = j; break }
                j = text.index(after: j)
            }
            guard let close else { i = text.index(after: open); continue }
            if let t = token(text[text.index(after: open)..<close], range: open..<text.index(after: close)) {
                out.append(t)
                i = t.range.upperBound
            } else {
                i = text.index(after: open)
            }
        }
        return out
    }

    private static func isQuote(_ c: Character) -> Bool { c == "\"" || c == "“" || c == "”" }

    private static func token(_ body: Substring, range: Range<String.Index>) -> Token? {
        var parts: [Substring] = []
        var start = body.startIndex
        var quoted = false
        for k in body.indices {
            if isQuote(body[k]) { quoted.toggle() } else if body[k] == "|" && !quoted { parts.append(body[start..<k]); start = body.index(after: k) }
        }
        parts.append(body[start...])
        let head = parts[0].drop { $0 == " " }
        let name = String(head.prefix { $0.isLetter || $0 == "-" })
        guard names.contains(name) else { return nil }
        let rest = head.dropFirst(name.count)
        guard rest.isEmpty || rest.first == " ", let attributes = attributes(rest) else { return nil }
        let modifiers = parts.dropFirst().map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty }
        return Token(range: range, name: name, attributes: attributes, modifiers: modifiers)
    }

    /// ` key="value" key=value` → [key: value]; nil when it isn't that shape.
    private static func attributes(_ s: Substring) -> [String: String]? {
        var out: [String: String] = [:]
        var rest = s
        while true {
            rest = rest.drop { $0 == " " }
            if rest.isEmpty { return out }
            let key = rest.prefix { $0.isLetter || $0 == "-" || $0 == "_" }
            guard !key.isEmpty else { return nil }
            rest = rest.dropFirst(key.count)
            guard rest.first == "=" else { return nil }
            rest = rest.dropFirst()
            if let q = rest.first, isQuote(q) {
                rest = rest.dropFirst()
                guard let end = rest.firstIndex(where: isQuote) else { return nil }
                out[String(key)] = String(rest[..<end])
                rest = rest[rest.index(after: end)...]
            } else {
                let value = rest.prefix { $0 != " " }
                out[String(key)] = String(value)
                rest = rest.dropFirst(value.count)
            }
        }
    }
}
