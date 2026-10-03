#!/usr/bin/env bash
# Build the user manual: docs/manual/**/*.md -> docs/site/ (static HTML, no tracking, no CDN).
#   bash scripts/build-docs.sh        build, then check every internal link, anchor and image
#   open docs/site/index.html         view it (works straight from disk, no server needed)
#
# Layout of the source:
#   docs/manual/index.md              the welcome page (first in the sidebar)
#   docs/manual/<section>/<page>.md   one folder per sidebar section, see SECTIONS below
#   docs/manual/images/<page>/…       screenshots, one folder per page (settings/ for Settings shots)
#   docs/theme/style.css, search.js   copied to docs/site/ as they are
# Every page becomes docs/site/<page>.html (flat), so page names must be unique.
#
# Markdown extras: [[⌘K]] keycaps ([[⌃⌥Space|Ctrl+Space]] gives Windows its own keys),
# `::: mac` / `::: windows` … `:::` blocks shown for one platform, > **Tip:** callouts,
# {{shortcut-sheet}}. An image alone in its paragraph is a framed screenshot.
#
# python3 standard library only. The "Keyboard Shortcuts" page is filled in from the
# `shortcutSheet` list in macos/Sources/Palette.swift (read-only) so it can't drift from the app.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
exec python3 - "$ROOT" <<'PY'
import html, json, os, re, shutil, struct, sys

ROOT = os.path.normpath(sys.argv[1])  # Git Bash on Windows passes C:/… with forward slashes
SRC = os.path.join(ROOT, "docs", "manual")
IMAGES = os.path.join(SRC, "images")
THEME = os.path.join(ROOT, "docs", "theme")
OUT = os.path.join(ROOT, "docs", "site")
PALETTE = os.path.join(ROOT, "macos", "Sources", "Palette.swift")
VERSION = open(os.path.join(ROOT, "VERSION")).read().strip() if os.path.exists(os.path.join(ROOT, "VERSION")) else "?"

# Sidebar sections, in order: (folder in docs/manual, title). index.md goes first in the first one.
SECTIONS = [
    ("getting-started", "Getting Started"),
    ("core-features", "Core Features"),
    ("productivity", "Productivity"),
    ("ai", "AI"),
    ("extensions", "Extensions"),
    ("reference", "Reference"),
]

def fail(msg):
    sys.exit("build-docs: " + msg)

# ---------------------------------------------------------------- pages

def read_page(path, section):
    text = open(path, encoding="utf-8").read()
    meta = {}
    if text.startswith("---\n"):
        head, text = text[4:].split("\n---\n", 1)
        for line in head.splitlines():
            if ":" in line:
                k, v = line.split(":", 1)
                meta[k.strip()] = v.strip()
    slug = os.path.splitext(os.path.basename(path))[0]
    return {"slug": slug, "title": meta.get("title", slug), "section": section, "path": path,
            "src": os.path.relpath(path, SRC).replace(os.sep, "/"), "dir": os.path.dirname(path),
            "order": float(meta.get("order", 999)), "summary": meta.get("summary", ""), "body": text}

folders = [d for d, _ in SECTIONS]
pages = []
for entry in sorted(os.listdir(SRC)):
    full = os.path.join(SRC, entry)
    if entry.endswith(".md"):
        pages.append(read_page(full, SECTIONS[0][1]))
    elif os.path.isdir(full) and entry != "images":
        if entry not in folders:
            fail(f"docs/manual/{entry}/ is not a section; add it to SECTIONS in scripts/build-docs.sh")
        title = dict(SECTIONS)[entry]
        for f in sorted(os.listdir(full)):
            if f.endswith(".md"):
                pages.append(read_page(os.path.join(full, f), title))
            elif not f.startswith("."):
                fail(f"docs/manual/{entry}/{f}: only .md files go in section folders (images go in docs/manual/images/)")
section_titles = [t for _, t in SECTIONS]
# index.md first, then by section, then by `order:` within a section
pages.sort(key=lambda p: (section_titles.index(p["section"]), p["slug"] != "index" or p["dir"] != SRC, p["order"], p["slug"]))
seen = {}
for p in pages:
    if p["slug"] in seen:
        fail(f"two pages are called {p['slug']}.md ({seen[p['slug']]} and {p['src']}); page names must be unique")
    seen[p["slug"]] = p["src"]
BY_PATH = {os.path.normpath(p["path"]): p for p in pages}
CUR = {"page": None}  # the page being rendered, for relative links

# ---------------------------------------------------------------- images

def image_size(path):
    """(width, height) of a PNG or JPEG, read from its header; None if unknown."""
    with open(path, "rb") as f:
        b = f.read(65536)
    if b[:8] == b"\x89PNG\r\n\x1a\n":
        return struct.unpack(">II", b[16:24])
    if b[:2] == b"\xff\xd8":
        i = 2
        while i + 9 < len(b):
            if b[i] != 0xFF:
                i += 1
                continue
            marker = b[i + 1]
            if marker in (0xC0, 0xC1, 0xC2):
                h, w = struct.unpack(">HH", b[i + 5:i + 9])
                return w, h
            i += 2 + struct.unpack(">H", b[i + 2:i + 4])[0]
    return None

# ---------------------------------------------------------------- keycaps

MODS = "⌘⌥⇧⌃"
KEYISH = set("⌘⌥⇧⌃↵⇥↑↓←→⌫⎋")
NAMED = {"Esc", "Space", "Tab", "Return", "Delete", "Fn"}
WIN_MOD = {"⌘": "Ctrl", "⌃": "Ctrl", "⌥": "Alt", "⇧": "Shift"}
WIN_KEY = {"↵": "Enter", "Return": "Enter", "⌫": "Backspace", "⎋": "Esc", "⇥": "Tab"}
WIN_ORDER = ["Ctrl", "Alt", "Shift"]

def split_combo(combo):
    """'⌘⇧F' -> ['⌘', '⇧', 'F']; '⌃⌥Space' -> ['⌃', '⌥', 'Space']; '⌘' -> ['⌘']."""
    if re.search(r"(?<=.)\+(?=.)", combo):  # already spelled out: Ctrl+Alt+V
        return re.split(r"(?<=.)\+(?=.)", combo)
    out, rest = [], combo
    while rest and rest[0] in MODS and len(rest) > 1:
        out.append(rest[0]); rest = rest[1:]
    if rest:
        out.append(rest)
    return out

def win_combo(keys):
    """The Windows keys for a Mac combo: ⌘ and ⌃ are Ctrl, ⌥ is Alt, ⇧ is Shift."""
    mods = {WIN_MOD[k] for k in keys if k in WIN_MOD}
    rest = [WIN_KEY.get(k, k) for k in keys if k not in WIN_MOD]
    return [m for m in WIN_ORDER if m in mods] + rest

def kbds(keys):
    return "".join(f"<kbd>{html.escape(k)}</kbd>" for k in keys)

def keys_html(spec, loose=False):
    """Space-separated combos, with an optional '|Windows+Keys' part. With loose=True
    (the shortcut sheet), plain words stay text."""
    spec, _, win_spec = spec.partition("|")
    mac, win = [], []
    for tok in spec.split(" "):
        if not tok:
            continue
        if tok == "/":
            mac.append('<span class="sep">/</span>'); win.append(mac[-1])
        elif not loose or any(c in KEYISH for c in tok) or tok in NAMED or len(tok) == 1 or "+" in tok[1:-1]:
            keys = split_combo(tok)
            mac.append(kbds(keys)); win.append(kbds(win_combo(keys)))
        else:
            mac.append(f'<span class="word">{html.escape(tok)}</span>'); win.append(mac[-1])
    if win_spec:
        win = []
        for tok in win_spec.split(" "):
            if tok == "/":
                win.append('<span class="sep">/</span>')
            elif tok:
                win.append(kbds(split_combo(tok)))
    mac, win = " ".join(mac), " ".join(win)
    if mac == win:
        return f'<span class="keys">{mac}</span>'
    return f'<span class="keys"><span class="os-mac">{mac}</span><span class="os-win">{win}</span></span>'

def shortcut_sheet():
    src = open(PALETTE, encoding="utf-8").read()
    m = re.search(r"static let shortcutSheet[^=]*=\s*\[(.*?)\n\s*\]", src, re.S)
    if not m:
        fail("shortcutSheet not found in Palette.swift")
    rows = re.findall(r'\("((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"\)', m.group(1))
    if not rows:
        fail("shortcutSheet is empty")
    body = "".join(f"<tr><td>{keys_html(k, loose=True)}</td><td>{html.escape(d)}</td></tr>" for k, d in rows)
    return (f'<div class="table"><table class="sheet"><thead><tr><th>Keys</th><th>What it does</th></tr></thead><tbody>{body}</tbody></table></div>'
            f'<p class="muted">{len(rows)} shortcuts, read from <code>shortcutSheet</code> in '
            f'<code>macos/Sources/Palette.swift</code> when this manual was built.</p>')

# ---------------------------------------------------------------- inline markdown

def slugify(text):
    text = re.sub(r"<[^>]+>", "", text)
    text = html.unescape(text).lower()
    text = re.sub(r"[^\w\s-]", "", text, flags=re.U)
    return re.sub(r"[\s_]+", "-", text).strip("-") or "section"

def fix_href(href):
    """Source-relative link -> site link. Manual pages become <slug>.html, images stay under
    images/, anything else in the repo is made relative to docs/site/."""
    if re.match(r"^[a-z]+:", href) or href.startswith("#"):
        return href
    path, _, frag = href.partition("#")
    if not path or (path.endswith(".html") and "/" not in path):
        return href
    full = os.path.normpath(os.path.join(CUR["page"]["dir"], path))
    if full.endswith(".md") and full in BY_PATH:
        path = BY_PATH[full]["slug"] + ".html"
    elif full.startswith(IMAGES + os.sep):
        path = "images/" + os.path.relpath(full, IMAGES).replace(os.sep, "/")
    else:
        path = os.path.relpath(full, OUT).replace(os.sep, "/")
    return path + ("#" + frag if frag else "")

def img_tag(alt, src):
    url = fix_href(src)
    size = ""
    if url.startswith("images/") and os.path.exists(os.path.join(IMAGES, url[7:])):
        wh = image_size(os.path.join(IMAGES, url[7:]))
        if wh:
            size = f' width="{wh[0]}" height="{wh[1]}"'
    return f'<img src="{html.escape(url)}" alt="{html.escape(alt)}"{size} loading="lazy" decoding="async">'

def inline(text):
    stash = []
    def keep(s):
        stash.append(s)
        return f"\x00{len(stash) - 1}\x00"
    text = re.sub(r"`([^`]+)`", lambda m: keep(f"<code>{html.escape(m.group(1))}</code>"), text)
    text = re.sub(r"\[\[(.+?)\]\]", lambda m: keep(keys_html(m.group(1))), text)
    text = html.escape(text, quote=False)
    text = re.sub(r"!\[([^\]]*)\]\(([^)\s]+)\)", lambda m: keep(img_tag(html.unescape(m.group(1)), html.unescape(m.group(2)))), text)
    def link(m):
        label, href = m.group(1), fix_href(html.unescape(m.group(2)))
        ext = ' rel="noreferrer noopener"' if re.match(r"^https?:", href) else ""
        return keep(f'<a href="{html.escape(href)}"{ext}>{label}</a>')
    text = re.sub(r"\[([^\]]+)\]\(([^)\s]+)\)", link, text)
    text = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", text)
    text = re.sub(r"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", r"<em>\1</em>", text)
    while "\x00" in text:
        text = re.sub(r"\x00(\d+)\x00", lambda m: stash[int(m.group(1))], text)
    return text

# ---------------------------------------------------------------- block markdown

LIST_RE = re.compile(r"^(\s*)([-*]|\d+\.)\s+(.*)$")
OS_RE = re.compile(r"^:::\s*(mac|windows)\s*$")
OS_CLASS = {"mac": "os-mac", "windows": "os-win"}

def parse_list(lines, i, indent):
    ordered = bool(re.match(r"\d+\.", LIST_RE.match(lines[i]).group(2)))
    items = []
    while i < len(lines):
        m = LIST_RE.match(lines[i])
        if not m or len(m.group(1)) < indent:
            if lines[i].strip() == "" and i + 1 < len(lines) and LIST_RE.match(lines[i + 1]) and len(LIST_RE.match(lines[i + 1]).group(1)) >= indent:
                i += 1
                continue
            break
        if len(m.group(1)) > indent:
            sub, i = parse_list(lines, i, len(m.group(1)))
            items[-1] += sub
            continue
        text = m.group(3)
        i += 1
        while i < len(lines) and lines[i].strip() and not LIST_RE.match(lines[i]) and lines[i].startswith(" " * (indent + 2)):
            text += " " + lines[i].strip()
            i += 1
        items.append(inline(text))
    tag = "ol" if ordered else "ul"
    return f"<{tag}>" + "".join(f"<li>{x}</li>" for x in items) + f"</{tag}>", i

def split_row(line):
    line = line.strip().strip("|")
    cells, cur, code = [], "", False
    for c in line:
        if c == "`":
            code = not code
        if c == "|" and not code:
            cells.append(cur.strip()); cur = ""
        else:
            cur += c
    cells.append(cur.strip())
    # a '|' inside [[keys|win keys]] is not a column break
    merged = []
    for c in cells:
        if merged and merged[-1].count("[[") > merged[-1].count("]]"):
            merged[-1] += "|" + c
        else:
            merged.append(c)
    return merged

def blocks(text, headings, os_only=""):
    lines = text.split("\n")
    out, i = [], 0
    while i < len(lines):
        line = lines[i]
        s = line.strip()
        if not s:
            i += 1
            continue
        if s.startswith("```"):
            lang = s[3:].strip()
            j = i + 1
            code = []
            while j < len(lines) and not lines[j].strip().startswith("```"):
                code.append(lines[j]); j += 1
            cls = f' class="lang-{html.escape(lang)}"' if lang else ""
            label = f'<span class="lang">{html.escape(lang)}</span>' if lang else ""
            out.append(f'<div class="code">{label}<pre><code{cls}>{html.escape(chr(10).join(code))}</code></pre></div>')
            i = j + 1
            continue
        mo = OS_RE.match(s)
        if mo:
            j, inner = i + 1, []
            while j < len(lines) and lines[j].strip() != ":::":
                inner.append(lines[j]); j += 1
            if j == len(lines):
                fail(f"{CUR['page']['src']}: '::: {mo.group(1)}' block is never closed with ':::'")
            cls = OS_CLASS[mo.group(1)]
            out.append(f'<div class="os-block {cls}">{blocks(chr(10).join(inner), headings, cls)}</div>')
            i = j + 1
            continue
        m = re.match(r"^(#{1,4})\s+(.*)$", s)
        if m:
            level, title = len(m.group(1)), inline(m.group(2))
            hid = slugify(title)
            base, n = hid, 2
            while hid in [h[1] for h in headings]:
                hid = f"{base}-{n}"; n += 1
            headings.append((level, hid, re.sub(r"<[^>]+>", "", title), os_only))
            anchor = f'<a class="anchor" href="#{hid}" aria-label="Link to this section">#</a>' if level > 1 else ""
            out.append(f'<h{level} id="{hid}">{title}{anchor}</h{level}>')
            i += 1
            continue
        if s == "{{shortcut-sheet}}":
            out.append(shortcut_sheet())
            i += 1
            continue
        if s.startswith("|") and i + 1 < len(lines) and re.match(r"^\s*\|?\s*:?-{3,}", lines[i + 1]):
            head = split_row(s)
            i += 2
            rows = []
            while i < len(lines) and lines[i].strip().startswith("|"):
                rows.append(split_row(lines[i])); i += 1
            th = "".join(f"<th>{inline(c)}</th>" for c in head)
            tb = "".join("<tr>" + "".join(f"<td>{inline(c)}</td>" for c in r) + "</tr>" for r in rows)
            out.append(f'<div class="table"><table><thead><tr>{th}</tr></thead><tbody>{tb}</tbody></table></div>')
            continue
        if s.startswith(">"):
            quote = []
            while i < len(lines) and lines[i].strip().startswith(">"):
                quote.append(re.sub(r"^\s*>\s?", "", lines[i])); i += 1
            inner = blocks("\n".join(quote), headings, os_only)
            kind = "note"
            mk = re.match(r"^<p><strong>(Tip|Note|Warning|Privacy):?</strong>", inner)
            if mk:
                kind = mk.group(1).lower()
            out.append(f'<div class="callout {kind}">{inner}</div>')
            continue
        if LIST_RE.match(line):
            html_list, i = parse_list(lines, i, len(LIST_RE.match(line).group(1)))
            out.append(html_list)
            continue
        if s.startswith("<"):
            raw = []
            while i < len(lines) and lines[i].strip():
                raw.append(lines[i]); i += 1
            out.append("\n".join(raw))
            continue
        para = []
        while i < len(lines) and lines[i].strip() and not LIST_RE.match(lines[i]) \
                and not re.match(r"^\s*(#{1,4}\s|```|>|\||:::)", lines[i]):
            para.append(lines[i].strip()); i += 1
        joined = " ".join(para)
        img = re.fullmatch(r"!\[([^\]]*)\]\(([^)\s]+)\)", joined)
        if img:
            alt = img.group(1)
            cap = f"<figcaption>{inline(alt)}</figcaption>" if alt else ""
            out.append(f'<figure class="shot"><div class="frame">{inline(joined)}</div>{cap}</figure>')
        else:
            out.append(f"<p>{inline(joined)}</p>")
    return "\n".join(out)

# ---------------------------------------------------------------- search index

def drop_spans(fragment, cls):
    """Remove every <span class="cls">…</span>, nested spans included."""
    start = f'<span class="{cls}">'
    while start in fragment:
        i = fragment.index(start)
        depth, j = 0, i
        for m in re.finditer(r"<span\b|</span>", fragment[i:]):
            depth += 1 if m.group(0) == "<span" else -1
            if depth == 0:
                j = i + m.end()
                break
        fragment = fragment[:i] + fragment[j:]
    return fragment

def plain(fragment):
    fragment = re.sub(r'<a class="anchor"[^>]*>#</a>', "", fragment)
    fragment = re.sub(r"<(script|style)\b.*?</\1>", " ", fragment, flags=re.S)
    fragment = drop_spans(fragment, "os-win")  # keycaps: the Mac spelling is enough to search on
    fragment = re.sub(r"</?(p|li|ul|ol|td|th|tr|h\d|div|pre|br|figure|figcaption|table)\b[^>]*>|</b>(?=<span)", " ", fragment)
    text = html.unescape(re.sub(r"<[^>]+>", "", fragment))
    return re.sub(r"\s+", " ", text).strip()

def search_entries(p, body):
    """One entry for the page, then one per h2/h3 section, with its text."""
    parts = re.split(r'(<h[23] id="[^"]+">.*?</h[23]>)', body, flags=re.S)
    entries = [{"u": p["slug"] + ".html", "t": p["title"], "p": "", "s": p["section"],
                "x": (p["summary"] + " " + plain(re.sub(r"<h1\b.*?</h1>", "", parts[0], flags=re.S))).strip()}]
    for k in range(1, len(parts), 2):
        m = re.match(r'<h([23]) id="([^"]+)">(.*?)</h[23]>', parts[k], re.S)
        entries.append({"u": f'{p["slug"]}.html#{m.group(2)}', "t": plain(m.group(3)), "p": p["title"],
                        "s": p["section"], "x": plain(parts[k + 1])})
    return entries

# ---------------------------------------------------------------- template

ICON = {
    "search": '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="m10 10 4.25 4.25m-3-7.75a4.75 4.75 0 1 1-9.5 0 4.75 4.75 0 0 1 9.5 0Z"/></svg>',
    "menu": '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M2.75 4.75h10.5M2.75 8h10.5m-10.5 3.25h10.5"/></svg>',
    "prev": '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M9.75 3.75 5.5 8l4.25 4.25"/></svg>',
    "next": '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M6.25 3.75 10.5 8l-4.25 4.25"/></svg>',
    "system": '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="1.75" y="2.75" width="12.5" height="8.5" rx="1.5"/><path d="M5.5 13.75h5M8 11.25v2.5"/></svg>',
    "light": '<svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="8" cy="8" r="2.75"/><path d="M8 1.5v1.25m0 10.5v1.25M1.5 8h1.25m10.5 0h1.25M3.4 3.4l.9.9m7.4 7.4.9.9m0-9.2-.9.9m-7.4 7.4-.9.9"/></svg>',
    "dark": '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M13.5 9.6A5.75 5.75 0 0 1 6.4 2.5a5.75 5.75 0 1 0 7.1 7.1Z"/></svg>',
}

# Runs before the first paint: theme and platform from localStorage (or the system), so
# there's no flash of the wrong theme; and a fade-in when the browser did no view transition.
HEAD_JS = """(function(){var d=document.documentElement,t,p;
try{t=localStorage.getItem('bp-theme');p=localStorage.getItem('bp-platform')}catch(e){}
d.setAttribute('data-theme-pref',t==='light'||t==='dark'?t:'system');
if(t!=='light'&&t!=='dark')t=window.matchMedia&&matchMedia('(prefers-color-scheme: dark)').matches?'dark':'light';
d.setAttribute('data-theme',t);
if(p!=='mac'&&p!=='windows')p=/Mac|iPhone|iPad|iPod/i.test(navigator.platform||navigator.userAgent)?'mac':'windows';
d.setAttribute('data-platform',p);
if('onpagereveal' in window)addEventListener('pagereveal',function(e){if(!e.viewTransition)d.classList.add('enter')});
else d.classList.add('enter');})();"""

NAV_RESTORE_JS = "try{var n=document.getElementById('nav'),y=sessionStorage.getItem('bp-nav');if(n&&y)n.scrollTop=+y}catch(e){}"

def page_html(p, idx, nav_html, body, headings):
    toc_links = "".join(
        f'<a href="#{hid}" class="l{lvl}{" " + os_only if os_only else ""}">{html.escape(t)}</a>'
        for lvl, hid, t, os_only in headings if lvl in (2, 3))
    toc = (f'<aside class="toc" aria-label="On this page"><div class="toc-inner"><b>On this page</b>'
           f'<nav class="toc-nav"><span class="toc-ind" aria-hidden="true"></span>{toc_links}</nav></div></aside>') if toc_links else '<aside class="toc"></aside>'
    prev_p = pages[idx - 1] if idx > 0 else None
    next_p = pages[idx + 1] if idx + 1 < len(pages) else None
    pager = '<nav class="pager" aria-label="Previous and next page">'
    pager += (f'<a class="prev" href="{prev_p["slug"]}.html" rel="prev"><span class="dir">{ICON["prev"]}Previous</span>'
              f'<span class="title">{html.escape(prev_p["title"])}</span></a>') if prev_p else "<span></span>"
    pager += (f'<a class="next" href="{next_p["slug"]}.html" rel="next"><span class="dir">Next{ICON["next"]}</span>'
              f'<span class="title">{html.escape(next_p["title"])}</span></a>') if next_p else "<span></span>"
    pager += "</nav>"
    lede = f'<p class="lede">{inline(p["summary"])}</p>' if p["summary"] else ""
    crumb = f'<div class="crumb">{html.escape(p["section"])}</div>'
    nav = nav_html.replace(f'href="{p["slug"]}.html"', f'href="{p["slug"]}.html" class="active" aria-current="page"')
    home = ' class="home"' if p["slug"] == "index" else ""
    brand = (f'<a class="brand" href="index.html"><span class="logo" aria-hidden="true">⌘</span>'
             f'<span>BetterPalette<small>Manual · v{html.escape(VERSION)}</small></span></a>')
    return f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="referrer" content="no-referrer"><meta name="color-scheme" content="light dark">
<script>{HEAD_JS}</script>
<title>{html.escape(p["title"])} · BetterPalette Manual</title><link rel="stylesheet" href="style.css"></head>
<body{home}><a class="skip" href="#content">Skip to content</a>
<header class="topbar"><button class="icon-btn" type="button" data-nav-toggle aria-controls="sidebar" aria-expanded="false" aria-label="Open the page list">{ICON["menu"]}</button>
{brand}<button class="icon-btn" type="button" data-open-search aria-label="Search the manual">{ICON["search"]}</button></header>
<div class="backdrop" data-nav-close></div>
<aside class="sidebar" id="sidebar">
{brand}
<button class="search-trigger" type="button" data-open-search aria-keyshortcuts="Meta+K Control+K /">{ICON["search"]}<span class="label">Search Manual</span>
<span class="hint"><span class="os-mac"><kbd>⌘</kbd><kbd>K</kbd></span><span class="os-win"><kbd>Ctrl</kbd><kbd>K</kbd></span></span></button>
{nav}
<script>{NAV_RESTORE_JS}</script>
<div class="sidebar-foot">
<div class="seg" role="group" aria-label="Platform"><button type="button" data-set-platform="mac">macOS</button><button type="button" data-set-platform="windows">Windows</button></div>
<div class="seg icons" role="group" aria-label="Theme"><button type="button" data-set-theme="system" title="Match the system" aria-label="Match the system theme">{ICON["system"]}</button><button type="button" data-set-theme="light" title="Light" aria-label="Light theme">{ICON["light"]}</button><button type="button" data-set-theme="dark" title="Dark" aria-label="Dark theme">{ICON["dark"]}</button></div>
</div>
</aside>
<div class="page">
<main id="content" tabindex="-1"><article>{crumb}{body.replace("</h1>", "</h1>" + lede, 1)}</article>{pager}
<footer>Built from <code>docs/manual/{html.escape(p["src"])}</code> by <code>scripts/build-docs.sh</code>. No tracking, no external requests.</footer></main>
{toc}
</div>
<dialog class="finder" id="finder" aria-label="Search the manual">
<div class="finder-bar">{ICON["search"]}<input id="finder-q" type="text" placeholder="Search the manual…" autocomplete="off" spellcheck="false" role="combobox" aria-expanded="true" aria-controls="finder-list" aria-autocomplete="list"><kbd>esc</kbd></div>
<div class="finder-list" id="finder-list" role="listbox" aria-label="Results"></div>
<div class="finder-foot"><span><kbd>↑</kbd><kbd>↓</kbd> to move</span><span><kbd>↵</kbd> to open</span><span><kbd>esc</kbd> to close</span></div>
</dialog>
<script src="search.js" defer></script></body></html>
"""

# ---------------------------------------------------------------- build

rendered, index = [], []
for p in pages:
    CUR["page"] = p
    headings = []
    body = blocks(p["body"], headings)
    if not body.lstrip().startswith("<h1"):
        body = f'<h1 id="top">{html.escape(p["title"])}</h1>' + body
    rendered.append((p, body, headings))
    index += search_entries(p, body)

nav = '<nav class="nav" id="nav" aria-label="Manual pages">'
for s in section_titles:
    items = "".join(f'<a href="{p["slug"]}.html">{html.escape(p["title"])}</a>' for p, _, _ in rendered if p["section"] == s)
    if items:
        nav += f"<section><h4>{html.escape(s)}</h4>{items}</section>"
nav += "</nav>"

if os.path.isdir(OUT):
    shutil.rmtree(OUT)
os.makedirs(OUT)
for i, (p, body, headings) in enumerate(rendered):
    with open(os.path.join(OUT, p["slug"] + ".html"), "w", encoding="utf-8") as f:
        f.write(page_html(p, i, nav, body, headings))
for name in ("style.css", "search.js"):
    shutil.copyfile(os.path.join(THEME, name), os.path.join(OUT, name))
# A script, not JSON: fetch() doesn't work from file://, a <script src> does.
with open(os.path.join(OUT, "search-index.js"), "w", encoding="utf-8") as f:
    f.write("window.BP_SEARCH=" + json.dumps(index, ensure_ascii=False, separators=(",", ":")) + ";\n")
if os.path.isdir(IMAGES):
    shutil.copytree(IMAGES, os.path.join(OUT, "images"), ignore=shutil.ignore_patterns(".*"))

# ---------------------------------------------------------------- check

problems, used = [], set()
ids = {}
for f in os.listdir(OUT):
    if f.endswith(".html"):
        ids[f] = set(re.findall(r'\bid="([^"]+)"', open(os.path.join(OUT, f), encoding="utf-8").read()))
for f in sorted(ids):
    doc = open(os.path.join(OUT, f), encoding="utf-8").read()
    for attr, url in re.findall(r'\b(href|src)="([^"]+)"', doc):
        url = html.unescape(url)
        if re.match(r"^(https?|mailto):", url):
            if attr == "src" or url.endswith((".css", ".js")):
                problems.append(f"{f}: external resource {url}")
            continue
        path, _, frag = url.partition("#")
        target = path or f
        full = os.path.normpath(os.path.join(OUT, target))
        if not os.path.exists(full):
            problems.append(f"{f}: missing {url}")
            continue
        if target.startswith("images/"):
            used.add(target[len("images/"):])
        if frag and target.endswith(".html") and frag not in ids.get(os.path.basename(target), set()):
            problems.append(f"{f}: missing anchor {url}")
for name in ("style.css", "search.js"):
    if re.search(r"https?://(?!www\.w3\.org/)", open(os.path.join(OUT, name), encoding="utf-8").read()):
        problems.append(f"{name}: has an external URL")
images = set()
for d, _, files in os.walk(IMAGES):
    for x in files:
        if not x.startswith("."):
            images.add(os.path.relpath(os.path.join(d, x), IMAGES).replace(os.sep, "/"))
unused = sorted(images - used)
size = sum(os.path.getsize(os.path.join(IMAGES, x)) for x in images)
print(f"build-docs: {len(pages)} pages in {len(section_titles)} sections, {len(images)} images ({size / 1024:.0f} KB) -> {os.path.relpath(OUT, ROOT)}/index.html")
for u in unused:
    print(f"  unused image: images/{u}")
if problems:
    print("\n".join("  BROKEN " + x for x in problems))
    sys.exit(1)
print("build-docs: all internal links, anchors and images resolve")
PY
