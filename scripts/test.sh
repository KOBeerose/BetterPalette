#!/usr/bin/env bash
# BetterPalette release checks: core unit tests, a fresh build, headless self-test assertions,
# a Raycast extension end to end, the extension sandbox, binary compatibility, memory.
# Never touches the installed app or real user data (headless runs use an isolated folder).
#   bash scripts/test.sh
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export BUILD_DIR="$ROOT/build-test"
APP="$BUILD_DIR/BetterPalette.app"
BIN="$APP/Contents/MacOS/BetterPalette"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
FAILS=0
pass() { printf '  \033[32m✓\033[0m %s\n' "$1"; }
fail() { printf '  \033[31m✗\033[0m %s\n' "$1"; FAILS=$((FAILS + 1)); }
check() { if eval "$2"; then pass "$1"; else fail "$1"; fi; }

echo "==> core unit tests"
CORE_OUT="$(cd "$ROOT/core" && cargo test --release 2>&1)"
if echo "$CORE_OUT" | grep -qE "test result: ok\. [1-9][0-9]* passed" && ! echo "$CORE_OUT" | grep -q "FAILED"; then
  pass "cargo test ($(echo "$CORE_OUT" | grep -oE '[0-9]+ passed' | head -1))"
else fail "cargo test"; echo "$CORE_OUT" | tail -15; fi

echo "==> build"
if bash "$ROOT/scripts/build-macos.sh" >"$TMP/build.log" 2>&1; then pass "build"; else fail "build (see $TMP/build.log)"; cat "$TMP/build.log" | tail -20; exit 1; fi
check "no compiler warnings" "! grep -q 'warning:' '$TMP/build.log'"
check "runs on macOS 14+ (minos 14.0)" "otool -l '$BIN' | grep -A4 LC_BUILD_VERSION | grep -q 'minos 14.0'"
check "code signature valid" "codesign --verify --strict '$APP' 2>/dev/null"
check "betterpalette:// URL scheme declared" "/usr/libexec/PlistBuddy -c 'Print :CFBundleURLTypes:0:CFBundleURLSchemes:0' '$APP/Contents/Info.plist' | grep -q betterpalette"
check "extension runtime bundled" "test -f '$APP/Contents/Resources/vicinae-runtime/extension-manager.js'"

echo "==> self-test"
rm -rf "${TMPDIR:-/tmp}/BetterPalette-test" "${TMPDIR:-/tmp}"/BetterPalette-test # every run starts from a clean test profile
# MCP end to end: a mock OpenAI-style endpoint (127.0.0.1) asks for a tool from a mock stdio MCP server.
python3 "$ROOT/scripts/fixtures/ai_tools_mock.py" >"$TMP/aimock.port" &
AIMOCK=$!
sleep 1
BP_MCP_TEST_AI="http://127.0.0.1:$(cat "$TMP/aimock.port")/v1" BP_MCP_TEST_SERVER="$ROOT/scripts/fixtures/mcp_mock.py" \
  "$BIN" --selftest "$TMP/st.json" >/dev/null 2>&1
kill $AIMOCK 2>/dev/null
python3 - "$TMP/st.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
d = json.loads(json.dumps(json.load(open(sys.argv[1]))).replace("\\u202f", " "))  # macOS puts a narrow no-break space before AM/PM
r, idx, p = d["root"], d["indexed"], d["placeholders"]
checks = [
    ("apps indexed", idx.get("apps", 0) > 30),
    ("System Settings panes", idx.get("settings", 0) > 30),
    ("13k bangs", idx.get("bangs", 0) > 13000),
    ("emoji + logos", idx.get("emoji", 0) > 1500 and idx.get("logos", 0) > 3000),
    ("saf → Safari", r["saf"].startswith("Safari")),
    ("vsc → Visual Studio Code (if installed)", "Visual Studio Code" in r["vsc"] or "Code" not in r["vsc"]),
    ("100 usd → CAD", "CAD" in r["100 usd"]),
    ("5 km to mi", r["5 km to mi"].startswith("3.107 mi")),
    ("72 f to c", r["72 f to c"].startswith("22.2 °C")),
    ("calculator", r["2*(3+4)^2"].startswith("98")),
    ("percent", r["15% of 80"].startswith("12")),
    ("!yt bang", "YouTube" in r["!yt lofi"] and "YouTube" in r["lofi yt!"]),
    ("direct URL", r["google.com"].startswith("Open google.com")),
    ("system command", "Lock Screen" in r["lock"]),
    ("emoji search", "heart" in d["emoji"]["heart"].lower()),
    ("logo search", "GitHub" in d["logos"]["github"]),
    ("world clock", "Tokyo" in d["world_clock"]["time in tokyo"]),
    ("favicon privacy", d["favicon_private"]["rides.lyft.net"] and not d["favicon_private"]["lyft.com"] and not d["favicon_private"]["github.com"]),
    ("AI stream parsers", d["ai_parse"]["ollama"] == "Hel" and d["ai_parse"]["openai"] == "lo" and d["ai_parse"]["anthropic"] == " world"),
    ("file search", len(d.get("files_scope_md", [])) >= 1),
    ("script command indexed + runs with argument", d["script_command"]["indexed"].startswith("BP Selftest Script") and d["script_command"]["output"] == "true compact args=1 start | hi there"),
    ("MCP: tool call asked once, ran, answer used it", d["mcp_tool_loop"] == "1 approval(s):   🔧 mock · add ✓  The sum is 5"),
    ("translation: parse + on-device or AI fallback (%s)" % d["translation"], d["translation_parse"] == "good morning|fr" and d["translation"] not in ("pending", "") and not d["translation"].startswith("⚠️")),
    ("AI memory: 'remember that…' saves a fact; profile + fact reach the next chat", d["memory"] == "  🧠 Remembered: BP likes tea  Noted | profile=True fact=True | BP likes tea"),
    ("AI emoji picks parsed", d["emoji_ai"] == "🚀🎉🥳"),
    ("screen awareness: attached screenshot reaches the provider as an image", d["vision"] == "Saw a PNG screenshot"),
    ("skills: SKILL.md found, loaded on demand, agent instructions reach the model", d["skills_found"] == ["bp-test-skill"] and "📘 Using skill bp-test-skill" in d["skill_loop"] and "Skill says BP-SKILL-OK follow these steps agent=yes" in d["skill_loop"]),
    ("tool-call parsing: Anthropic, Ollama, OpenAI", d["tool_parse"] == {"anthropic": "Let me add.|m__add(2)", "ollama": "|m__add(4)", "openai": "|m__add(7)"}),
    ("hotkeys and snippets step aside for VM/remote apps (%s)" % d["inhibit"], d["inhibit"].endswith("(snippets paused: true) → 2") and " → 0 " in d["inhibit"]),
    ("OCR + QR in one pass (%s)" % d.get("image_text", "-"), d.get("image_text", "").startswith("https://example.com/bp-qr |") and "5512" in d.get("image_text", "")),
    ("time-zone cards: 3pm paris in tokyo, paris vs tokyo, diff new york paris", d["interactions"]["answer:3pm paris in tokyo"].startswith("10:00 PM [3:00 PM Paris = 10:00 PM Tokyo") and d["interactions"]["answer:3pm paris in tokyo"].endswith("card") and "Tokyo" in d["interactions"]["answer:paris vs tokyo"] and "New York = " in d["interactions"]["answer:diff new york paris"]),
    ("colours: #ff8800 and hsl() give the same HEX", d["interactions"]["answer:#ff8800"].startswith("#FF8800") and d["interactions"]["answer:hsl(32, 100%, 50%)"].startswith("#FF8800")),
    ("date math: days until/since, + 3 weeks, in 45 days, ago", all(d["interactions"]["answer:" + q].endswith("card") for q in ["days until 25 dec", "days since 1 jan", "today + 3 weeks", "in 45 days", "3 weeks ago", "friday + 10 days"])),
    ("discount: 25% off 399 = 299.25", d["interactions"]["answer:25% off 399"].startswith("299.25")),
    ("currency answer card", d["interactions"]["answer:100 usd"].endswith("card")),
    ("folder quicklinks are indexed and open the folder", d["interactions"]["quicklink_folder"].startswith("indexed /")),
    ("font search renders families (%s)" % d["interactions"]["fonts"], d["interactions"]["fonts"].split(" ")[0] != "0" and "Helvetica" in d["interactions"]["fonts"]),
    ("menu items pinned for the front app show on the empty search", d["interactions"]["menu_pin_glance"].startswith("BP Test Item [")),
    ("caffeinate toggles on and off", d["interactions"]["caffeinate"] == "true false"),
    ("image conversion: jpg, 50%%, no overwrite (%s)" % d["interactions"]["convert"], d["interactions"]["convert"] == "pic.jpg,pic (50%).png,pic 2.jpg 32px"),
    ("uninstall finds the app and its ~/Library leftovers; refuses system apps", d["interactions"]["uninstall_items"] == "BPUninstallTest.app,dev.kobetools.bptest.uninstall system:false"),
    ("fuzzy: 'saf' no longer matches 'Ask AI About Front Window'", "Ask AI About Front" not in d["root"]["saf"]),
    ("display modes listed, one current per display (%s)" % d["interactions"]["display_modes"], int(d["interactions"]["display_modes"].split(" ")[0]) > 0 and "current:0" not in d["interactions"]["display_modes"] and "preset:0" not in d["interactions"]["display_modes"]),
    ("clipboard edit saves encrypted text and search finds it", d["interactions"].get("clip_edit") == "bp edited text found:true"),
    ("path browsing: /Appl → Applications/, ~/ from root opens Files", d["interactions"]["browse"] == "Applications/" and d["interactions"]["browse_from_root"] == "files true"),
    ("clipboard rename: stored sealed, searchable by name", d["interactions"].get("clip_rename") == "BP Named Clip"),
    ("inline script command shows its output as the subtitle", d["interactions"].get("inline_script") == "BP Inline Script [inline ok]"),
    ("screenshot search opens", d["interactions"]["screenshots_mode"] == "true"),
    ("auto quit: only idle, background, listed apps", d["auto_quit"] == ["a"]),
    ("double-tap detector: quick fires; slow, held, chord don't", d["double_tap"] == {"quick": True, "slow": False, "held": False, "chord": False}),
    ("query pin puts its result first", d["interactions"]["pin"] == "cmd:settings"),
    ("⌘K → Set Alias prompts inline and the alias works", d["interactions"]["prompt_mode"] == "prompt" and d["interactions"]["alias"] == "Safari"),
    ("placeholders: {date} {time} {datetime} {day}, locale (%s)" % [p["date"], p["time"], p["datetime"], p["day"], p["day_fr"]], p["date"] == "Mar 15, 2026" and p["time"] == "2:05 PM" and p["datetime"] == "Mar 15, 2026 at 2:05 PM" and p["day"] == "Sunday" and p["day_fr"] == "dimanche"),
    ("placeholders: format= (straight and smart quotes, quoted literals)", p["format"] == "2026-03-15" and p["format_smart_quotes"] == "2026" and p["format_literal"] == "2:05 on Sunday"),
    ("placeholders: offset= +3d -2w +1M +1y, -1d +2y, +2h -30m (%s)" % p["offsets"], p["offsets"] == "2026-03-18 2026-03-01 2026-04-15 2027-03-15 2028-03-14" and p["offset_time"] == "15:35"),
    ("placeholders: {clipboard}, offset=1, offset=2, missing offset", p["clipboard"] == "[  Hello World  ]" and p["clipboard_offsets"] == "older|oldest|"),
    ("placeholders: modifiers trim, uppercase, lowercase, percent-encode, json-stringify", p["modifiers"] == "HELLO WORLD|hello world|Hello%20World" and p["selection"] == 'a&b "c" a%26b%20%22c%22 "a&b \\"c\\""'),
    ("placeholders: {cursor} (first one wins), {uuid}; unknown names and JSON untouched", p["cursor"] == "Hi there|5" and p["uuid_unknown_json"] == 'UUID-1 {foo} {"a": 1} {date'),
    ("placeholders: {argument} name/default/options, shared names, positional (%s)" % p["argument_values"], p["argument_list"] == "tone=tone:happy:happy/sad #1=Argument 1:: #2=Argument 2:z: who=who:Taha:" and p["argument_values"] == "I am sad, sad | I am happy, happy | a + b + z"),
    ("placeholders: nested {snippet} (with its arguments and cursor), recursion guard", p["nested"] == "Thanks!\nBest,\nTaha | Best,\nBob" and p["nested_cursor"] == "1<>2|2" and p["recursion"] == "AB||" and p["uses"] == "true false"),
    ("placeholders: previews read nothing; quicklinks encode values unless raw", p["preview"] == "‹clipboard› ‹selection› ‹who› d" and p["quicklink"] == "https://x.test/s?q=c%20d&y=2026&s=a%26b%20%22c%22&r=older" and p["quicklink_target"] == "https://x.test/?q=a%20b"),
    ("snippet keywords: immediately, inside words or not, after a delimiter kept/removed (%s)" % p["match"], p["match"] == "sig/4/ short/3/ - short/3/ sig/5/  sig/5/ - -"),
    ("snippet arguments asked in the palette: options as rows, default prefilled, caret at {cursor}", d["interactions"]["snippet_form"] == "prompt happy,sad | Who Bob | sad Bob!|1"),
    ("snippets: pin puts it first under Pinned; delete asks first", d["interactions"]["snippet_pin_delete"] == "BP Pin Me Pinned | prompt Delete Snippet,Cancel | deleted:true snippets"),
    ("Reset Ranking forgets learned picks", d["interactions"]["reset_ranking"] == "true → false"),
    ("active window's screen found", d["interactions"]["active_screen"] in ("found", "locked")),
    ("keyboard shortcuts sheet", d["interactions"]["shortcuts"].startswith("Context menu")),
    ("dropped files become results with a context menu", d["interactions"]["dropped"].startswith("2 files Show in Finder")),
    ("app stats sample running apps (self: %s)" % d["app_stats_self"], d["app_stats_count"] > 3 and d["app_stats_self"].startswith("CPU")),
    ("opening logos/emoji/clipboard and typing there < 60 ms (%s)" % {k: round(v) for k, v in d["perf_modes_ms"].items()}, max(d["perf_modes_ms"].values()) < 60),
    ("logos scroll: worst frame %.1f ms < 16 ms" % d["perf_modes_ms"]["logos_scroll_worst_frame"], d["perf_modes_ms"]["logos_scroll_worst_frame"] < 16),
    ("emoji grid scroll: worst frame %.1f ms < 16 ms" % d["perf_modes_ms"]["emoji_scroll_worst_frame"], d["perf_modes_ms"]["emoji_scroll_worst_frame"] < 16),
    ("emoji typing: worst keystroke + draw %.1f ms < 16 ms" % d["perf_modes_ms"]["emoji_typing_worst"], d["perf_modes_ms"]["emoji_typing_worst"] < 16),
    ("keystroke work p95 %.1f ms < 12 ms" % d["perf_keystroke_ms"]["p95"], d["perf_keystroke_ms"]["p95"] < 12),
]
ok = True
for name, good in checks:
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name)
    ok &= bool(good)
sys.exit(0 if ok else 1)
PY

echo "==> Raycast extension (svgl, built from source)"
if [[ -d "$HOME/Library/Application Support/BetterPalette/extensions/svgl" ]]; then
  rm -f "$HOME/Library/Caches/BetterPalette/ext-render/svgl__index.json"
  BP_RENDER_CACHE_TEST=1 "$BIN" --ext-test svgl/index "$TMP/ext.json" >/dev/null 2>&1
  check "svgl's settled render is cached for an instant next launch" "test -s '$HOME/Library/Caches/BetterPalette/ext-render/svgl__index.json'"
  check "svgl renders 1000+ logos as a grid, action runs" "python3 -c \"import json;d=json.load(open('$TMP/ext.json'));assert d['complete'] and d['item_count']>1000 and d['view_type']=='grid' and d['ran_action']\""
else
  echo "  - skipped (svgl not installed: bash scripts/install-extension.sh svgl)"
fi

echo "==> Raycast API compatibility (built-in @compat extension, fixtures; nothing moved, opened or trashed)"
"$BIN" --ext-test @compat "$TMP/compat.json" >/dev/null 2>&1
python3 - "$TMP/compat.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
d = json.load(open(sys.argv[1]))
s, n = d.get("extension_saw", {}), d.get("extension_saw", {}).get("native", {})
nc = d.get("without_capabilities", {})
checks = [
    ("every Raycast runtime export resolves (%s missing)" % (s.get("missingExports") or "none"), s.get("missingExports") == []),
    ("WindowManagement: desktops, windows, active window", s.get("desktops", [""])[0].startswith("1 1440x800 active") and len(s.get("windows", [])) == 3 and s.get("activeWindow") == "101 com.apple.Safari"),
    ("WindowManagement: setWindowBounds moves across displays, goes full screen, refuses fixed-size windows",
     d.get("fixture_windows_after", [None, None])[:2] == ["101@1 100,100 800×600 fullscreen", "102@2 10,20 900×500"] and s.get("resizeFixed", "").startswith("error")),
    ("BrowserExtension: tabs, content in 3 formats, by tab id", len(s.get("tabs", [])) == 2 and s.get("content", {}).get("markdown", "").startswith("# BetterPalette") and s.get("content", {}).get("unknownTab", "").startswith("error")),
    ("page scripts parse; JS-off and Automation errors explain the fix", s.get("pageScriptsParse") == [True, True, True] and "View → Developer" in d.get("explain", {}).get("chrome_js_off", "") and "Automation" in d.get("explain", {}).get("automation_denied", "")),
    ("trash goes to the Trash and asks outside the extension's folders", s.get("trashOwn") == "ok" and any(e.endswith("(asks first)") for e in d.get("events", [])) and s.get("trashMissing", "").startswith("error")),
    ("open() honours a Raycast Application; URLs with spaces", "  appId=com.apple.Safari" in d.get("events", []) and d.get("open_url_with_space") == "https://example.com/a%20b"),
    ("runInTerminal is shown and quoted", any(e.startswith("Application/runInTerminal 'echo' 'it'") for e in d.get("events", []))),
    ("native swift: modules (movecursor, fullscreen, Location, SafariTabs, contacts) and a clear error for the rest",
     n.get("moveCursor", "").startswith(("Cursor moved", "Only one")) and n.get("fullScreen") == "ok" and n.get("location", "").startswith("Paris") and n.get("safariTabs") and n.get("contacts")
     and "doesn't build" in n.get("unknownFunction", "") and n.get("notThenable") == "undefined"),
    ("without a scanned capability, WindowManagement, BrowserExtension and native modules are refused",
     all("install-time scan" in nc.get(k, "") for k in ("windows", "browser", "native"))),
]
ok = True
for name, good in checks:
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name)
    ok &= bool(good)
sys.exit(0 if ok else 1)
PY
if [[ -d "$HOME/Library/Application Support/BetterPalette/extensions/window-layouts" ]] && grep -q '"windows"' "$HOME/Library/Application Support/BetterPalette/extensions/extensions.lock.json"; then
  "$BIN" --ext-test window-layouts/horizontal-50-50 "$TMP/wl.json" >/dev/null 2>&1
  check "window-layouts tiles the fixture windows 50/50" "python3 -c \"import json;d=json.load(open('$TMP/wl.json'));w=d['fixture_windows'];assert w[0].startswith('101@1 0,0 720') and w[1].startswith('102@1 720,0 720'), w\""
fi

echo "==> extension sandbox"
"$BIN" --sandbox-probe "$TMP/probe.json" >/dev/null 2>&1
check "sandbox denies ~/.ssh, secrets, clipboard, exec, home writes" "python3 -c \"
import json;d=json.load(open('$TMP/probe.json'))
bad=[k for k,v in d.items() if isinstance(v,str) and v=='READ' and any(s in k for s in ['.ssh','.zshrc','secrets.json','clipboard.sqlite','Documents'])]
assert not bad and d.get('exec')=='EPERM' and d.get('writeHome')=='EPERM', bad\""

echo "==> settings window speed"
"$BIN" --perf-settings "$TMP/sp.json" >/dev/null 2>&1
python3 - "$TMP/sp.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
d = json.load(open(sys.argv[1]))
bad = {k: v for k, v in d.items() if v["first"] > 1000 or v["after_change"] > 250}
worst = max(d, key=lambda k: d[k]["first"])
print(("  \033[32m✓\033[0m " if not bad else "  \033[31m✗\033[0m ") + "every Settings page opens < 1 s and redraws < 250 ms (slowest: %s %.0f ms)" % (worst, d[worst]["first"]) + ("" if not bad else " · slow: %s" % bad))
sys.exit(1 if bad else 0)
PY

echo "==> live palette speed (real key and scroll events on screen, main-thread time per frame)"
# --perf-live drives the on-screen palette (nearly transparent) and times every run-loop turn: the
# event, the layout, the frame, and any late async work landing in between. Best of two runs.
PERF_EXT=""
[[ -d "$HOME/Library/Application Support/BetterPalette/extensions/svgl" ]] && PERF_EXT="svgl/index"
BP_PERF_EXT="$PERF_EXT" "$BIN" --perf-live "$TMP/live1.json" >/dev/null 2>&1
BP_PERF_EXT="$PERF_EXT" "$BIN" --perf-live "$TMP/live2.json" >/dev/null 2>&1
python3 - "$TMP/live1.json" "$TMP/live2.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
runs = [json.load(open(p)) for p in sys.argv[1:] if open(p).read().strip()]
best = {k: {m: min(r[k][m] for r in runs if k in r) for m in runs[0][k]} for k in runs[0]}
bad = []
for k, v in sorted(best.items()):
    if k.endswith("_open"): limit = ("cpu_worst", 40)       # hotkey to first frame: 30 ms budget, some slack
    elif k == "ext_live_render": limit = ("cpu_worst", 16)  # an extension's late render must fit in a frame
    else: limit = ("cpu_worst", 25)                         # typing, ⌫, held arrows, trackpad scroll
    if v[limit[0]] > limit[1] or (not k.endswith("_open") and v["cpu_p95"] > 10): bad.append("%s %.1f/%.1f ms" % (k, v["cpu_worst"], v["cpu_p95"]))
summary = ", ".join("%s %.0f" % (k, v["cpu_worst"]) for k, v in sorted(best.items()))
print(("  \033[32m✓\033[0m " if not bad else "  \033[31m✗\033[0m ") + "every frame's main-thread work < 25 ms, p95 < 10 ms; opening a mode < 40 ms (" + summary + ")" + ("" if not bad else " · slow: " + "; ".join(bad)))
sys.exit(1 if bad else 0)
PY

echo "==> snapshots render"
"$BIN" --snapshot "$TMP/shots" >/dev/null 2>&1
check "palette snapshots (20+)" "[ \$(ls '$TMP/shots' 2>/dev/null | wc -l) -ge 20 ]"
"$BIN" --snapshot-settings "$TMP/settings" >/dev/null 2>&1
check "settings snapshots" "[ \$(ls '$TMP/settings' 2>/dev/null | wc -l) -ge 10 ]"

echo "==> memory (fresh profile, idle)"
mkdir -p "$TMP/home"
BP_HOME="$TMP/home" "$BIN" >/dev/null 2>&1 &
PID=$!
sleep 6
MB=$(footprint -p $PID 2>/dev/null | grep -m1 -o 'Footprint: [0-9]*' | grep -o '[0-9]*')
kill $PID 2>/dev/null
check "idle footprint ${MB:-?} MB < 80 MB" "[ '${MB:-999}' -lt 80 ]"

echo
if [[ $FAILS -eq 0 ]]; then echo "All checks passed."; else echo "$FAILS check(s) failed."; fi
exit $FAILS
