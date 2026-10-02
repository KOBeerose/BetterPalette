#!/usr/bin/env python3
"""Static capability scan of a Raycast extension's source (its src/ folder and package.json).

    python3 scripts/extension-scan.py <extension-source-dir>          human summary
    python3 scripts/extension-scan.py <extension-source-dir> --json   for Settings → Extensions → Store

install-extension.sh prints the summary and records the capability keys in extensions.lock.json,
which the per-extension sandbox reads (ExtensionSandbox.swift). The Store runs the same scan on the
downloaded source before anything is built, so you can see what an extension does before you agree.
"""
import json, os, re, sys

CAPS = [
    ("child_process", "runs other programs", r"""(['"](node:)?child_process['"]|\bexeca\b|\bexecSync\b|\bspawnSync?\(|\buseExec\b|\bexecFile\b|\bshelljs\b)"""),
    ("fs", "reads/writes files", r"""['"](node:)?fs(/promises)?['"]|\bfs-extra\b|\bgraceful-fs\b"""),
    ("homedir", "looks in your home folder", r"""\bhomedir\(|process\.env\.HOME\b|['"]~/"""),
    ("network", "talks to the network", r"""\bfetch\(|\buseFetch\b|\buseCachedPromise\b.*fetch|\baxios\b|node-fetch|\bgot\(|['"](node:)?https?['"]|\bundici\b|\bWebSocket\b|graphql-request|\bky\("""),
    ("applescript", "runs AppleScript / JXA", r"""\brunAppleScript\b|\bosascript\b|run-applescript|\brunJxa\b"""),
    ("native", "imports Swift/Rust code (swift:/rust:)", r"""(from\s+|import\(\s*)['"](swift|rust):"""),
    ("clipboard", "uses the clipboard", r"""\bClipboard\.(copy|paste|read|readText|clear)\b|Action\.(CopyToClipboard|Paste)\b"""),
    ("selection", "reads selected text / Finder items", r"""\bgetSelectedText\b|\bgetSelectedFinderItems\b"""),
    ("oauth", "OAuth sign-in", r"""\bOAuth\.|\bOAuthService\b|\bwithAccessToken\b"""),
    ("ai", "AI (answered by BetterPalette's provider)", r"""\bAI\.ask\b|\buseAI\b"""),
    ("env", "reads environment variables", r"""process\.env\b"""),
    ("menubar", "menu-bar command", r"""\bMenuBarExtra\b"""),
    ("browser", "reads browser tabs / page content", r"""\bBrowserExtension\b"""),
    ("windows", "lists and moves windows", r"""\bWindowManagement\b"""),
]

# Keep in sync with ExtensionNative.implemented (macos/Sources/Extensions/ExtensionNative.swift).
NATIVE = {"color-picker": ["pickColor"], "SafariTabs": ["getLocalTabs"], "fullscreen": ["fullScreen"], "movecursor": ["moveCursor"],
          "Location": ["getLocationFromAddress"], "QuitAllButFocused": ["quitButFront"], "contacts": ["fetchAllContacts"]}


def scan(src):
    """Capability key → files (relative to src) that matched, plus the manifest."""
    pkg = json.load(open(os.path.join(src, "package.json")))
    hits = {k: set() for k, _, _ in CAPS}
    for dirpath, dirs, files in os.walk(os.path.join(src, "src")):
        dirs[:] = [d for d in dirs if d != "node_modules"]
        for f in files:
            if not f.endswith((".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs")):
                continue
            path = os.path.join(dirpath, f)
            text = open(path, encoding="utf-8", errors="replace").read()
            for key, _, rx in CAPS:
                if re.search(rx, text):
                    hits[key].add(os.path.relpath(path, src))
    return hits, pkg


def native_modules(src, hits):
    """Swift/Rust module → (functions BetterPalette implements, functions it doesn't)."""
    used = {}
    for rel in sorted(hits["native"]):
        text = open(os.path.join(src, rel), encoding="utf-8", errors="replace").read()
        for m in re.finditer(r"""import\s*(?:\{([^}]*)\}|\*\s+as\s+\w+)?\s*(?:from\s*)?\(?\s*['"](?:swift|rust):([^'"]+)['"]""", text):
            module = m.group(2).rstrip("/").split("/")[-1]
            names = [n.strip().split(" as ")[0].strip() for n in (m.group(1) or "").split(",") if n.strip()]
            used.setdefault(module, set()).update(names)
        for m in re.finditer(r"""\{([^}]*)\}\s*=\s*await\s+import\(\s*['"](?:swift|rust):([^'"]+)['"]""", text):
            module = m.group(2).rstrip("/").split("/")[-1]
            used.setdefault(module, set()).update(n.strip().split(":")[0].strip() for n in m.group(1).split(",") if n.strip())
    return {module: ([n for n in sorted(names) if n in NATIVE.get(module, [])], [n for n in sorted(names) if n not in NATIVE.get(module, [])])
            for module, names in sorted(used.items())}


def warnings(src, hits):
    out = []
    if hits["child_process"] or hits["applescript"]:
        out.append("can run programs/scripts: treat as fully trusted (the sandbox then allows running programs)")
    if hits["native"]:
        out.append("imports Swift/Rust code, which isn't built: BetterPalette answers some functions natively, the rest fail with a clear message")
        for module, (have, lack) in native_modules(src, hits).items():
            out.append(f"   {module}: " + (f"native: {', '.join(have)}" if have else "") + ("; " if have and lack else "") + (f"missing: {', '.join(lack)}" if lack else "") + ("" if have or lack else "(module only)"))
    if hits["browser"]:
        out.append("browser tabs and page content come from the running browser over Apple Events (macOS asks once per browser)")
    if hits["windows"]:
        out.append("windows are listed and moved through Accessibility (BetterPalette needs Accessibility permission)")
    if hits["homedir"]:
        out.append("the sandbox lets it read your home folder (not BetterPalette's own data)")
    return out


def report(src):
    hits, pkg = scan(src)
    return {
        "name": pkg.get("name", ""),
        "title": pkg.get("title", ""),
        "capabilities": [{"key": k, "description": d, "files": sorted(hits[k])} for k, d, _ in CAPS if hits[k]],
        "warnings": warnings(src, hits),
        "dependencies": sorted((pkg.get("dependencies") or {}).keys()),
        "commands": [{"name": c.get("name", ""), "title": c.get("title", c.get("name", "")), "mode": c.get("mode", "view")} for c in pkg.get("commands", [])],
    }


def print_summary(src):
    r = report(src)
    print("\n==> capabilities (static scan of src/, review before running)")
    for c in r["capabilities"]:
        files = c["files"]
        print(f"  {c['key']:<14}{c['description']:<40}{len(files)} file(s): {', '.join(files[:3])}{' …' if len(files) > 3 else ''}")
    if not r["capabilities"]:
        print("  (nothing notable found)")
    for w in r["warnings"]:
        print("     " + w.strip() if w.startswith("   ") else "  !! " + w)
    print(f"  dependencies: {', '.join(r['dependencies']) or 'none'}")
    print(f"  commands: {', '.join(c['name'] + ' (' + c['mode'] + ')' for c in r['commands'])}")
    menubar = [c["name"] for c in r["commands"] if c["mode"] == "menu-bar"]
    if menubar:
        print(f"  menu-bar commands: {', '.join(menubar)} (turn one on with ↵ or ⌘K → Activate Menu Bar Command in root search)")
    return r


if __name__ == "__main__":
    if len(sys.argv) < 2 or not os.path.isfile(os.path.join(sys.argv[1], "package.json")):
        sys.exit("usage: extension-scan.py <extension-source-dir> [--json]")
    if "--json" in sys.argv[2:]:
        json.dump(report(sys.argv[1]), sys.stdout, indent=1)
    else:
        print_summary(sys.argv[1])
