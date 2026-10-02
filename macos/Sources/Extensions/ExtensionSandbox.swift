// OS sandbox for extension processes: each command's Node process runs under sandbox-exec with a
// profile built from the extension's install-time capability scan (extensions.lock.json).
//
// Always allowed: the network, reading system libraries, the Node runtime, the vendored extension
// manager and the extension's own files; writing only its own storage/support folders and a temp dir.
// Granted only when the scan found them: running other programs ("child_process"), reading the home
// folder ("homedir"). Everything else in the home folder is denied, so an extension can't read
// ~/.ssh, other apps' data, or BetterPalette's own clipboard database.
//
// sandbox-exec is deprecated but still what Chromium and Bazel use on macOS; if Apple removes it,
// launches fall back to the scrubbed environment and say so in the log.

import Foundation

enum ExtensionSandbox {
    static let sandboxExec = URL(fileURLWithPath: "/usr/bin/sandbox-exec")
    static var available: Bool { FileManager.default.isExecutableFile(atPath: sandboxExec.path) }

    /// Capabilities recorded by scripts/install-extension.sh for `name`.
    static func capabilities(of name: String) -> Set<String> {
        let lock = ExtensionRegistry.installDirectory.appendingPathComponent("extensions.lock.json")
        guard let data = try? Data(contentsOf: lock),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let entry = (json["extensions"] as? [String: Any])?[name] as? [String: Any],
              let caps = entry["capabilities"] as? [String] else { return [] }
        return Set(caps)
    }

    /// The kernel's real path. Not URL.resolvingSymlinksInPath: that strips "/private" (/private/var → /var),
    /// and the sandbox matches real paths, so temp-dir and /tmp rules silently wouldn't apply.
    static func realPath(_ url: URL) -> String {
        guard let resolved = realpath(url.path, nil) else { return url.path }
        defer { free(resolved) }
        return String(cString: resolved)
    }

    /// `readable`: single files outside those folders the process may read (the corporate CA bundle).
    static func profile(node: URL, manager: URL, extensionDir: URL, writable: [URL], capabilities: Set<String>, readable: [URL] = []) -> String {
        func quote(_ url: URL) -> String {
            "\"" + realPath(url).replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
        }
        let tmp = URL(fileURLWithPath: NSTemporaryDirectory())
        var rules = [
            "(version 1)",
            "(deny default)",
            "(import \"system.sb\")",
            "(allow process-fork)",
            "(allow process-exec (literal \(quote(node))))",
            "(allow sysctl-read)",
            "(allow file-read-metadata)", // path lookups (realpath, stat of parents); no file contents
            "(allow file-read* (subpath \"/System\") (subpath \"/usr/lib\") (subpath \"/usr/share\") (subpath \"/private/etc\")",
            "  (subpath \"/private/var/db/timezone\") (subpath \"/Library/Preferences/Logging\") (literal \"/dev/null\") (literal \"/dev/random\")",
            "  (literal \"/dev/urandom\") (literal \"/dev/tty\"))",
            "(allow file-read* (subpath \(quote(node.deletingLastPathComponent()))) (subpath \(quote(manager.deletingLastPathComponent())))",
            "  (subpath \(quote(extensionDir))))",
            "(allow file-read* file-write* (subpath \(quote(tmp)))" + writable.map { " (subpath \(quote($0)))" }.joined() + ")",
            "(allow file-write* (literal \"/dev/null\"))",
            "(allow network-outbound)",
            "(allow network-inbound (local ip \"localhost:*\"))",
            "(allow system-socket)",
            "(allow mach-lookup (global-name \"com.apple.dnssd.service\") (global-name \"com.apple.SystemConfiguration.configd\")",
            "  (global-name \"com.apple.trustd\") (global-name \"com.apple.trustd.agent\"))",
            "(allow ipc-posix-shm-read-data ipc-posix-shm-write-data)",
        ]
        if !readable.isEmpty { rules.append("(allow file-read* " + readable.map { "(literal \(quote($0)))" }.joined(separator: " ") + ")") }
        if capabilities.contains("homedir") {
            rules.append("(allow file-read* (subpath \(quote(URL(fileURLWithPath: NSHomeDirectory())))))")
            // Even then, never BetterPalette's own private data (clipboard DB, secrets, history) or any
            // extension's preferences (API keys, passwords), OAuth tokens, storage or state: an extension gets its own
            // preferences from the host at launch and its storage through the host.
            let own = ExtensionRegistry.supportRoot
            rules.append("(deny file-read* (regex #\"^\(NSRegularExpression.escapedPattern(for: realPath(own)))/(clipboard\\.sqlite.*|secrets\\.json|frecency\\.tsv|recents\\.json|settings\\.json|extensions/[^/]+/(preferences|storage|state|oauth)\\.json)$\"))")
        }
        if capabilities.contains("child_process") || capabilities.contains("applescript") {
            rules.append("(allow process-exec*)")
            rules.append("(allow file-read* (subpath \"/bin\") (subpath \"/usr/bin\") (subpath \"/usr/sbin\") (subpath \"/opt/homebrew\"))")
        }
        return rules.joined(separator: "\n")
    }
}
