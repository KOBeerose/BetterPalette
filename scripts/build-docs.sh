#!/usr/bin/env bash
# Build the user manual: docs/manual/*.md -> docs/site/ (static HTML, no tracking, no CDN).
#   bash scripts/build-docs.sh        build, then check every internal link, anchor and image
#   open docs/site/index.html         view it (works straight from disk, no server needed)
#
# python3 standard library only. The "Keyboard Shortcuts" page is filled in from the
# `shortcutSheet` list in macos/Sources/Palette.swift (read-only) so it can't drift from the app.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
exec python3 - "$ROOT" <<'PY'
import html, os, re, shutil, sys

ROOT = sys.argv[1]
SRC = os.path.join(ROOT, "docs", "manual")
OUT = os.path.join(ROOT, "docs", "site")
PALETTE = os.path.join(ROOT, "macos", "Sources", "Palette.swift")
VERSION = open(os.path.join(ROOT, "VERSION")).read().strip() if os.path.exists(os.path.join(ROOT, "VERSION")) else "?"

# ---------------------------------------------------------------- pages

def read_page(path):
    text = open(path, encoding="utf-8").read()
    meta = {}
    if text.startswith("---\n"):
        head, text = text[4:].split("\n---\n", 1)
        for line in head.splitlines():
            if ":" in line:
                k, v = line.split(":", 1)
                meta[k.strip()] = v.strip()
    slug = os.path.splitext(os.path.basename(path))[0]
    return {"slug": slug, "title": meta.get("title", slug), "section": meta.get("section", "Manual"),
            "order": float(meta.get("order", 999)), "summary": meta.get("summary", ""), "body": text}

pages = sorted((read_page(os.path.join(SRC, f)) for f in os.listdir(SRC) if f.endswith(".md")),
               key=lambda p: p["order"])
sections = []
for p in pages:
    if p["section"] not in sections:
        sections.append(p["section"])

# ---------------------------------------------------------------- keycaps

MODS = "⌘⌥⇧⌃"
KEYISH = set("⌘⌥⇧⌃↵⇥↑↓←→⌫⎋")
NAMED = {"Esc", "Space", "Tab", "Return", "Delete", "Fn"}

def caps(combo):
    """'⌘⇧F' -> <kbd>⌘</kbd><kbd>⇧</kbd><kbd>F</kbd>; '⌃⌥Space' -> ⌃ ⌥ Space."""
    out, rest = [], combo
    while rest and rest[0] in MODS and len(rest) > 1:
        out.append(rest[0]); rest = rest[1:]
    if rest:
        out.append(rest)
    return "".join(f"<kbd>{html.escape(k)}</kbd>" for k in out)

def keys_html(spec, loose=False):
    """Space-separated combos. With loose=True (the shortcut sheet), plain words stay text."""
    parts = []
    for tok in spec.split(" "):
        if not tok:
            continue
        if tok == "/":
            parts.append('<span class="sep">/</span>')
        elif not loose or any(c in KEYISH for c in tok) or tok in NAMED or len(tok) == 1:
            parts.append(caps(tok))
        else:
            parts.append(f'<span class="word">{html.escape(tok)}</span>')
    return '<span class="keys">' + " ".join(parts) + "</span>"

def shortcut_sheet():
    src = open(PALETTE, encoding="utf-8").read()
    m = re.search(r"static let shortcutSheet[^=]*=\s*\[(.*?)\n\s*\]", src, re.S)
    if not m:
        sys.exit("build-docs: shortcutSheet not found in Palette.swift")
    rows = re.findall(r'\("((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"\)', m.group(1))
    if not rows:
        sys.exit("build-docs: shortcutSheet is empty")
    body = "".join(f"<tr><td>{keys_html(k, loose=True)}</td><td>{html.escape(d)}</td></tr>" for k, d in rows)
    return (f'<table class="sheet"><thead><tr><th>Keys</th><th>What it does</th></tr></thead><tbody>{body}</tbody></table>'
            f'<p class="muted">{len(rows)} shortcuts, read from <code>shortcutSheet</code> in '
            f'<code>macos/Sources/Palette.swift</code> when this manual was built.</p>')

# ---------------------------------------------------------------- inline markdown

def slugify(text):
    text = re.sub(r"<[^>]+>", "", text)
    text = html.unescape(text).lower()
    text = re.sub(r"[^\w\s-]", "", text, flags=re.U)
    return re.sub(r"[\s_]+", "-", text).strip("-") or "section"

def fix_href(href):
    if re.match(r"^[a-z]+:", href) or href.startswith("#"):
        return href
    path, _, frag = href.partition("#")
    if path.endswith(".md") and "/" not in path:  # another manual page; repo files stay as they are
        path = path[:-3] + ".html"
    return path + ("#" + frag if frag else "")

def inline(text):
    stash = []
    def keep(s):
        stash.append(s)
        return f"\x00{len(stash) - 1}\x00"
    text = re.sub(r"`([^`]+)`", lambda m: keep(f"<code>{html.escape(m.group(1))}</code>"), text)
    text = re.sub(r"\[\[(.+?)\]\]", lambda m: keep(keys_html(m.group(1))), text)
    text = html.escape(text, quote=False)
    def image(m):
        alt, src = m.group(1), m.group(2)
        return keep(f'<img src="{html.escape(src)}" alt="{html.escape(alt)}" loading="lazy">')
    text = re.sub(r"!\[([^\]]*)\]\(([^)\s]+)\)", image, text)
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
    return cells

def blocks(text, headings):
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
            out.append(f"<pre><code{cls}>{html.escape(chr(10).join(code))}</code></pre>")
            i = j + 1
            continue
        m = re.match(r"^(#{1,4})\s+(.*)$", s)
        if m:
            level, title = len(m.group(1)), inline(m.group(2))
            hid = slugify(title)
            base, n = hid, 2
            while hid in [h[1] for h in headings]:
                hid = f"{base}-{n}"; n += 1
            headings.append((level, hid, re.sub(r"<[^>]+>", "", title)))
            anchor = f' <a class="anchor" href="#{hid}" aria-label="Link to this section">#</a>' if level > 1 else ""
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
            inner = blocks("\n".join(quote), headings)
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
                and not re.match(r"^\s*(#{1,4}\s|```|>|\|)", lines[i]):
            para.append(lines[i].strip()); i += 1
        joined = " ".join(para)
        img = re.fullmatch(r"!\[([^\]]*)\]\(([^)\s]+)\)", joined)
        if img:
            alt = img.group(1)
            out.append(f'<figure>{inline(joined)}' + (f"<figcaption>{inline(alt)}</figcaption>" if alt else "") + "</figure>")
        else:
            out.append(f"<p>{inline(joined)}</p>")
    return "\n".join(out)

# ---------------------------------------------------------------- template

CSS = r"""
:root{--bg:#1b1b1d;--panel:#222224;--raise:#2a2a2d;--line:#38383c;--text:#e8e8ea;--muted:#9c9ca3;--faint:#6e6e75;--accent:#f2f2f4;--code:#2c2c30;
--font:-apple-system,BlinkMacSystemFont,"SF Pro Text","Helvetica Neue",system-ui,sans-serif;--mono:ui-monospace,"SF Mono",Menlo,monospace}
*{box-sizing:border-box}html{color-scheme:dark}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.6 var(--font);-webkit-font-smoothing:antialiased}
a{color:var(--accent);text-decoration:underline;text-decoration-color:#5a5a60;text-underline-offset:2px}a:hover{text-decoration-color:var(--accent)}
.layout{display:grid;grid-template-columns:272px minmax(0,1fr) 220px;min-height:100vh}
.sidebar{position:sticky;top:0;height:100vh;overflow-y:auto;background:var(--panel);border-right:1px solid var(--line);padding:20px 14px 40px}
.brand{display:flex;align-items:center;gap:10px;padding:2px 8px 16px;color:var(--text);text-decoration:none;font-weight:650;font-size:15px}
.brand .logo{width:28px;height:28px;border-radius:7px;background:linear-gradient(#3a3a3e,#232326);border:1px solid #4a4a50;display:grid;place-items:center;font-size:16px}
.brand small{display:block;color:var(--muted);font-weight:400;font-size:12px}
.search{position:relative;margin:0 4px 14px}.search input{width:100%;padding:8px 10px 8px 30px;border-radius:8px;border:1px solid var(--line);background:var(--bg);color:var(--text);font:14px var(--font);outline:none}
.search input:focus{border-color:#6a6a70}.search svg{position:absolute;left:9px;top:9px;width:14px;height:14px;fill:var(--faint)}
.search .hint{position:absolute;right:8px;top:6px}
.nav h4{margin:16px 8px 4px;font-size:11px;font-weight:600;letter-spacing:.06em;text-transform:uppercase;color:var(--faint)}
.nav a{display:block;padding:5px 8px;border-radius:6px;color:var(--muted);text-decoration:none;font-size:14px}
.nav a:hover{background:var(--raise);color:var(--text)}.nav a.active{background:#333337;color:var(--text);font-weight:550}
.nav .empty{display:none;padding:8px;color:var(--faint);font-size:13px}
main{padding:44px 56px 80px;max-width:900px;width:100%}
.crumb{color:var(--faint);font-size:13px;margin-bottom:6px}
h1{font-size:34px;line-height:1.15;margin:0 0 10px;letter-spacing:-.01em}.lede{color:var(--muted);font-size:17px;margin:0 0 28px}
h2{font-size:22px;margin:44px 0 10px;padding-top:4px;letter-spacing:-.005em}h3{font-size:17px;margin:28px 0 6px}h4{font-size:15px;margin:22px 0 4px;color:var(--muted)}
h2 .anchor,h3 .anchor,h4 .anchor{opacity:0;margin-left:6px;text-decoration:none;color:var(--faint);font-weight:400}h2:hover .anchor,h3:hover .anchor,h4:hover .anchor{opacity:1}
p,ul,ol{margin:0 0 14px}li{margin:3px 0}li>ul,li>ol{margin:4px 0 4px}ul{padding-left:22px}
code{font:13px var(--mono);background:var(--code);border:1px solid #3a3a3f;border-radius:5px;padding:1px 5px;white-space:nowrap}
pre{background:#161618;border:1px solid var(--line);border-radius:10px;padding:14px 16px;overflow-x:auto;margin:0 0 16px}pre code{background:none;border:0;padding:0;white-space:pre;font-size:13px;line-height:1.55}
kbd{display:inline-block;min-width:22px;padding:0 6px;height:22px;line-height:21px;text-align:center;font:500 12.5px var(--font);color:var(--text);
background:linear-gradient(#3b3b40,#313135);border:1px solid #4b4b52;border-bottom-color:#26262a;border-radius:5px;box-shadow:0 1px 0 #151517,inset 0 1px 0 #48484e;vertical-align:1px}
.keys{white-space:nowrap}.keys kbd+kbd{margin-left:3px}.keys .sep,.keys .word{color:var(--muted);margin:0 2px}
figure{margin:20px 0 26px}figure img{display:block;max-width:100%;height:auto;border-radius:12px;border:1px solid var(--line);box-shadow:0 10px 30px rgba(0,0,0,.35)}
figcaption{color:var(--faint);font-size:13px;margin-top:8px;text-align:center}
.table{overflow-x:auto;margin:0 0 18px}table{border-collapse:collapse;width:100%;font-size:14px}
th{text-align:left;font-weight:600;color:var(--muted);font-size:12px;text-transform:uppercase;letter-spacing:.04em;border-bottom:1px solid var(--line);padding:8px 10px}
td{border-bottom:1px solid #2e2e32;padding:8px 10px;vertical-align:top}tr:hover td{background:#202023}
table.sheet td:first-child{width:38%}
.callout{border:1px solid var(--line);background:var(--panel);border-left:3px solid #8a8a92;border-radius:8px;padding:12px 16px 2px;margin:0 0 18px}
.callout.tip{border-left-color:#d8d8dc}.callout.warning{border-left-color:#b0b0b6;background:#262628}.callout.privacy{border-left-color:#a6a6ad}
.cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(220px,1fr));gap:12px;margin:10px 0 24px}
.card{display:block;padding:14px 16px;border:1px solid var(--line);border-radius:12px;background:var(--panel);text-decoration:none;color:var(--text)}
.card:hover{background:var(--raise);border-color:#4a4a50}.card b{display:block;margin-bottom:3px}.card span{color:var(--muted);font-size:13.5px;line-height:1.45;display:block}
.muted{color:var(--muted);font-size:13.5px}
.pager{display:flex;justify-content:space-between;gap:12px;margin-top:56px;padding-top:20px;border-top:1px solid var(--line)}
.pager a{flex:1;display:block;padding:12px 14px;border:1px solid var(--line);border-radius:10px;text-decoration:none;color:var(--text)}.pager a:hover{background:var(--panel)}
.pager small{display:block;color:var(--faint);font-size:12px}.pager .next{text-align:right}
.toc{position:sticky;top:0;height:100vh;overflow-y:auto;padding:52px 20px 40px 0;font-size:13px}
.toc b{display:block;color:var(--faint);font-size:11px;text-transform:uppercase;letter-spacing:.06em;margin-bottom:8px}
.toc a{display:block;color:var(--muted);text-decoration:none;padding:3px 0 3px 10px;border-left:1px solid var(--line)}.toc a:hover{color:var(--text);border-left-color:var(--accent)}
footer{color:var(--faint);font-size:12.5px;margin-top:28px}
@media (max-width:1180px){.layout{grid-template-columns:260px minmax(0,1fr)}.toc{display:none}}
@media (max-width:820px){.layout{display:block}.sidebar{position:static;height:auto;border-right:0;border-bottom:1px solid var(--line)}main{padding:28px 20px 60px}}
"""

JS = r"""
(function () {
  var input = document.getElementById('q');
  if (!input) return;
  var links = Array.prototype.slice.call(document.querySelectorAll('.nav a'));
  var groups = Array.prototype.slice.call(document.querySelectorAll('.nav section'));
  var empty = document.querySelector('.nav .empty');
  function filter() {
    var q = input.value.trim().toLowerCase(), shown = 0;
    links.forEach(function (a) {
      var hit = !q || (a.textContent + ' ' + (a.getAttribute('data-k') || '')).toLowerCase().indexOf(q) !== -1;
      a.style.display = hit ? '' : 'none';
      if (hit) shown++;
    });
    groups.forEach(function (g) {
      g.style.display = g.querySelector('a:not([style*="none"])') ? '' : 'none';
    });
    empty.style.display = shown ? 'none' : 'block';
  }
  input.addEventListener('input', filter);
  input.addEventListener('keydown', function (e) {
    if (e.key === 'Enter') {
      var first = links.filter(function (a) { return a.style.display !== 'none'; })[0];
      if (first) location.href = first.href;
    } else if (e.key === 'Escape') { input.value = ''; filter(); input.blur(); }
  });
  document.addEventListener('keydown', function (e) {
    if ((e.key === '/' || (e.key === 'k' && (e.metaKey || e.ctrlKey))) && document.activeElement !== input) {
      e.preventDefault(); input.focus(); input.select();
    }
  });
})();
"""

def page_html(p, idx, nav_html, body, headings):
    toc = "".join(f'<a href="#{hid}">{html.escape(t)}</a>' for lvl, hid, t in headings if lvl == 2)
    prev_p = pages[idx - 1] if idx > 0 else None
    next_p = pages[idx + 1] if idx + 1 < len(pages) else None
    pager = '<nav class="pager">'
    pager += f'<a class="prev" href="{prev_p["slug"]}.html"><small>Previous</small>{html.escape(prev_p["title"])}</a>' if prev_p else "<span></span>"
    pager += f'<a class="next" href="{next_p["slug"]}.html"><small>Next</small>{html.escape(next_p["title"])}</a>' if next_p else "<span></span>"
    pager += "</nav>"
    lede = f'<p class="lede">{inline(p["summary"])}</p>' if p["summary"] else ""
    crumb = f'<div class="crumb">{html.escape(p["section"])}</div>'
    nav = nav_html.replace(f'href="{p["slug"]}.html"', f'href="{p["slug"]}.html" class="active" aria-current="page"')
    return f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="referrer" content="no-referrer"><meta name="color-scheme" content="dark">
<title>{html.escape(p["title"])} · BetterPalette Manual</title><link rel="stylesheet" href="style.css"></head>
<body><div class="layout">
<aside class="sidebar">
<a class="brand" href="index.html"><span class="logo">⌘</span><span>BetterPalette<small>Manual · v{html.escape(VERSION)}</small></span></a>
<div class="search"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M11.7 10.3l3.5 3.5-1.4 1.4-3.5-3.5A6.5 6.5 0 1 1 11.7 10.3zM6.5 11a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9z"/></svg>
<input id="q" type="search" placeholder="Search the manual" aria-label="Search page titles" autocomplete="off"><span class="hint"><kbd>/</kbd></span></div>
{nav}
</aside>
<main><article>{crumb}{body.replace("</h1>", "</h1>" + lede, 1)}</article>{pager}
<footer>Built from <code>docs/manual/{html.escape(p["slug"])}.md</code> by <code>scripts/build-docs.sh</code>. No tracking, no external requests.</footer></main>
<aside class="toc">{"<b>On this page</b>" + toc if toc else ""}</aside>
</div><script src="search.js"></script></body></html>
"""

# ---------------------------------------------------------------- build

rendered = []
for p in pages:
    headings = []
    body = blocks(p["body"], headings)
    if not body.lstrip().startswith("<h1"):
        body = f'<h1 id="top">{html.escape(p["title"])}</h1>' + body
    rendered.append((p, body, headings))

nav = '<nav class="nav">'
for s in sections:
    nav += f"<section><h4>{html.escape(s)}</h4>"
    for p, _, headings in rendered:
        if p["section"] == s:
            keys = " ".join(t for lvl, _, t in headings if lvl == 2).lower()
            nav += f'<a href="{p["slug"]}.html" data-k="{html.escape(keys)}">{html.escape(p["title"])}</a>'
    nav += "</section>"
nav += '<div class="empty">No pages match.</div></nav>'

if os.path.isdir(OUT):
    shutil.rmtree(OUT)
os.makedirs(OUT)
for i, (p, body, headings) in enumerate(rendered):
    with open(os.path.join(OUT, p["slug"] + ".html"), "w", encoding="utf-8") as f:
        f.write(page_html(p, i, nav, body, headings))
open(os.path.join(OUT, "style.css"), "w").write(CSS.strip() + "\n")
open(os.path.join(OUT, "search.js"), "w").write(JS.strip() + "\n")
if os.path.isdir(os.path.join(SRC, "images")):
    shutil.copytree(os.path.join(SRC, "images"), os.path.join(OUT, "images"))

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
            used.add(os.path.basename(target))
        if frag and target.endswith(".html") and frag not in ids.get(os.path.basename(target), set()):
            problems.append(f"{f}: missing anchor {url}")
images = set(os.listdir(os.path.join(SRC, "images"))) if os.path.isdir(os.path.join(SRC, "images")) else set()
unused = sorted(images - used)
size = sum(os.path.getsize(os.path.join(SRC, "images", x)) for x in images)
print(f"build-docs: {len(pages)} pages, {len(images)} images ({size / 1024:.0f} KB) -> {os.path.relpath(OUT, ROOT)}/index.html")
for u in unused:
    print(f"  unused image: images/{u}")
if problems:
    print("\n".join("  BROKEN " + x for x in problems))
    sys.exit(1)
print("build-docs: all internal links, anchors and images resolve")
PY
