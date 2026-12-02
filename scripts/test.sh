#!/usr/bin/env bash
# BetterPalette release checks: core unit tests, a fresh build, headless self-test assertions,
# a Raycast extension end to end, the extension sandbox, binary compatibility, memory.
# Never touches the installed app or real user data (headless runs use an isolated folder).
#   bash scripts/test.sh
#   BP_SKIP_LIVE=1 bash scripts/test.sh   skip the on-screen speed and Quick Look checks (they type and scroll
#                                         on the real screen, so not while someone is using the Mac)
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
# Until the mock has said its port: a fixed second was not always enough on a busy machine, and every AI
# check then failed against an empty URL.
for _ in $(seq 1 100); do [[ -s "$TMP/aimock.port" ]] && break; sleep 0.1; done
BP_MCP_TEST_AI="http://127.0.0.1:$(cat "$TMP/aimock.port")/v1" BP_MCP_TEST_SERVER="$ROOT/scripts/fixtures/mcp_mock.py" \
  "$BIN" --selftest "$TMP/st.json" >/dev/null 2>&1
kill $AIMOCK 2>/dev/null
python3 - "$TMP/st.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
d = json.loads(json.dumps(json.load(open(sys.argv[1]))).replace("\\u202f", " "))  # macOS puts a narrow no-break space before AM/PM
r, idx, p = d["root"], d["indexed"], d["placeholders"]
g = d.get("grids", {})
# 3pm in Paris is 10pm in Tokyo in summer and 11pm in winter (Paris keeps daylight saving, Tokyo doesn't).
from datetime import datetime
from zoneinfo import ZoneInfo
_paris = datetime.now(ZoneInfo("Europe/Paris")).replace(hour=15, minute=0, second=0, microsecond=0)
TOKYO_AT_3PM_PARIS = _paris.astimezone(ZoneInfo("Asia/Tokyo")).strftime("%-I:%M %p")
checks = [
    ("apps indexed", idx.get("apps", 0) > 30),
    ("System Settings panes", idx.get("settings", 0) > 30),
    ("10k bangs (Kagi's list, shared/bangs.json)", idx.get("bangs", 0) > 10000),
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
    ("no managed settings in a plain test run (a real profile is ignored)", d.get("managed") is False),
    ("AI stream parsers", d["ai_parse"]["ollama"] == "Hel" and d["ai_parse"]["openai"] == "lo" and d["ai_parse"]["anthropic"] == " world"),
    ("file search", len(d.get("files_scope_md", [])) >= 1),
    ("clipboard image: Copy OCR Text in the footer, the text as its hover preview", any(h.startswith("Copy OCR Text [") and "4271" in h for h in d.get("clipboard_ocr_footer", []))),
    ("a click on a footer hint does what its keys do (Actions opens the panel)", d.get("footer_click_opens_actions") is True),
    ("⇥: 'ai' ⇥ is Ask AI (the only place its hint shows); ⇥ elsewhere opens the selected result, never Ask AI (%s)" % d.get("tab_root"),
     d.get("tab_root") == "ai: hint=true mode=ai | other: hint=false selected=files mode=files"),
    ("the search is kept after Esc, not after something ran (%s)" % d.get("keep_query"), d.get("keep_query") == "esc=bp kept text ran=empty"),
    ("System Settings options by their label, deep-linked to their section (%s)" % d.get("settings_search", {}).get("show  inline predictive text"),
     d.get("settings_search", {}).get("show  inline predictive text", "").endswith("Keyboard-Settings.extension?Spelling")),
    ("System Settings sections by their search words (FileVault, Accessibility access, Natural scrolling)",
     all(d.get("settings_search", {}).get(q, "-") != "-" for q in ["filevault", "accessibility privacy", "natural scrolling"])),
    ("System Settings options read in the background (%.0f ms, %s), then appended to the index on the main thread in %.1f ms, no rebuild" % (d.get("settings_index_ms", 0), d.get("settings_entries"), d.get("settings_append_ms", 999)),
     d.get("settings_entries", 0) > 500 and d.get("settings_index_ms", 9999) < 1500 and d.get("settings_append_ms", 999) < 15),
    ("Settings and the other windows have an Edit menu: ⌘V pastes (%s)" % d.get("edit_menu_paste"), d.get("edit_menu_paste") == "paste:"),
    ("action panel with the mouse: hover selects, a click runs that row, a click outside closes it (%s)" % d.get("action_panel_mouse"),
     d.get("action_panel_mouse") == "hover=3 clicked=2 outside_closed=true list_untouched=true"),
    ("the palette with the mouse: row and tile lit under the pointer (a still pointer ignored, two rows redrawn, keys clear it), the mode chip goes back without closing, the footer pill and Ask AI press ⇥, a detail value and a code block copy (%s)" % d.get("mouse_hover"),
     d.get("mouse_hover") == "row=1 still=1 moved=2 redraws=3 key_cleared=true | tile=1 key_cleared=true | chip=root esc_closes=root | pill=text root_pill=false | ask_ai=ai | value_copied=true shows_copied=true | code_copy=date shows_copied=true"),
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
    ("time-zone cards: 3pm paris in tokyo, paris vs tokyo, diff new york paris", d["interactions"]["answer:3pm paris in tokyo"].startswith(f"{TOKYO_AT_3PM_PARIS} [3:00 PM Paris = {TOKYO_AT_3PM_PARIS} Tokyo") and d["interactions"]["answer:3pm paris in tokyo"].endswith("card") and "Tokyo" in d["interactions"]["answer:paris vs tokyo"] and "New York = " in d["interactions"]["answer:diff new york paris"]),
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
    # Emoji extras (5.19) and screenshots (5.24), ported from Windows; the grids for Brand Icons and Screenshots.
    ("emoji skin tones: modifiers, sequences (couples and handshakes per person, families none), code points, keywords (%s)" % d.get("emoji_tones"), d.get("emoji_tones", "").startswith("ok")),
    ("emoji extras: pinned, own keywords, default and per-emoji skin tones (asked in the field), actions, Paste and Keep Open's way back (%s)" % d.get("emoji_extras"), d.get("emoji_extras") == "ok"),
    ("screenshots: name: text: date: filters, quotes, today / yesterday / 2026-10 / months / weekdays (%s)" % d.get("screenshot_filters"), d.get("screenshot_filters") == "ok"),
    ("screenshots: extra folders, newest first across them, macOS's folder by name, the latest as PNG (%s)" % d.get("screenshot_folders"), d.get("screenshot_folders") == "ok"),
    ("screenshot grid: 4 a line at 16:10, name and date under each, arrows in two dimensions (%s)" % g.get("shots_arrows"),
     g.get("shots_layout") == "10 tiles, 10 laid out, 4 a line at 1.6, grid shown, list hidden" and g.get("shots_arrows") == "1,5,9,9,5,4,0,8" and g.get("shots_text", "").startswith("shot-00.png | Today at ")),
    ("screenshot grid: the footer counts and says whether the selected one has text",
     g.get("shots_footer") == "10 screenshots · no text in this one" and g.get("shots_footer_text") == "10 screenshots · 2 lines of text (⌘K copies it)"),
    ("screenshot grid: thumbnails made off the main thread at the tile's size, upright (%s)" % g.get("shots_thumbnail"),
     g.get("shots_first_draw") == "0 before, 10 drawn, 0 with a picture, workers busy: true" and g.get("shots_landed", "").endswith("10 of 10 drawn with a picture") and "ratio 1.60 upright" in g.get("shots_thumbnail", "")),
    ("screenshot grid: the filters keep the grid (%s)" % g.get("shots_filters"),
     g.get("shots_filters") == "text:invoice=shot-03.png name:shot-07=shot-07.png date:yesterday=shot-01.png invoice=shot-03.png date:today=shot-00.png nothing=No screenshots match"),
    ("Paste Latest Screenshot is a command", g.get("paste_latest_command") == "indexed"),
    ("brand icons grid: every logo a tile, 6 a line, the name under each, arrows in two dimensions, colour and slug in the footer (%s)" % g.get("logos_footer"),
     g.get("logos_layout", "").split(" ")[0] == g.get("logos_layout", "- - -").split(" ")[2] and g.get("logos_layout", "").endswith("rows, 6 a line at 1.0, grid shown, names under each")
     and g.get("logos_arrows") == "1,7,13,12,6,0,0,0,18,0 field:“”" and (lambda f: len(f) == 3 and f[0].endswith(" logos") and f[1].startswith("#") and len(f[1]) == 7 and f[2] != "")(g.get("logos_footer", "").split(" · "))),
    ("brand icons grid: filtering, nothing found, dark logos in the label colour, the same actions",
     g.get("logos_git", "").startswith("Git ") and g.get("logos_nothing") == "0 No logo named like “zzqqxx”" and g.get("logos_github", "").startswith("template:true footer:")
     and g.get("logos_github", "").endswith("Copy SVG [↵], Copy PNG (512 px) [⌘↵], Paste SVG [⇧↵], Copy Brand Colour #181717")),
    ("brand icons grid: a keystroke's rows, layout and draw, median < 16 ms (%s)" % g.get("logos_keystroke_ms"), float((g.get("logos_keystroke_ms") or "median 99").split()[1]) < 16),
    ("grids: pictures bounded (%s; %s) and emptied on hide" % (g.get("shots_bounded"), g.get("logos_bounded")),
     "within" in g.get("shots_bounded", "") and "within" in g.get("logos_bounded", "") and g.get("shots_hidden") == "0 pictures, 0 logos" and g.get("logos_hidden") == "0 logos" and g.get("root_after") == "list"),
    ("auto quit: only idle, background, listed apps", d["auto_quit"] == ["a"]),
    ("double-tap detector: quick fires; slow, held, chord don't", d["double_tap"] == {"quick": True, "slow": False, "held": False, "chord": False}),
    ("hotkey grammar: double-taps, lone taps, sided chords parse to canonical text; plain chords and nonsense don't (%s)" % d["modifier_hotkeys"]["parse"],
     d["modifier_hotkeys"]["parse"] == "Cmd Cmd | RightOption RightOption | RightCmd | - | RightOption+Space | LeftCtrl+Shift+K | Cmd Cmd | RightOption+Space | - | - | - | Cmd Cmd | RightOption+Space | -"
     and d["modifier_hotkeys"]["labels"] == "⌘ ⌘ | Right⌥ Right⌥ | Right⌘ | Right⌥+Space | Left⌃+⇧+Space" and d["modifier_hotkeys"]["plain_label"] == "⌃⌥Space same"),
    ("monitor matcher: ⌘⌘ either side, lone Right⌥, Right⌥+Space swallowed (repeat and up too); ⌥Space, slow, held, ⌘-click, paused don't fire",
     d["modifier_hotkeys"]["matcher"] == "fire0@0.3, fire1@1.1, down→fire2 swallowed, down(repeat) swallowed, up swallowed, down, up, down, up"),
    ("hotkey boxes record Right⌘ after 0.4 s, ⌘ ⌘, Right⌥ Right⌥, Right⌥+Space, plain chords and F-keys; refuse and keep recording",
     d["modifier_hotkeys"]["recorder"] == "RightCmd | - | - | Cmd Cmd | RightOption RightOption | Cmd Cmd | RightOption+Space | plain:⌥Space | Ctrl+RightShift+K | - | plain:F5"
     and d["modifier_hotkeys"]["engine"] == "refused ⌥Space, Right⌥+Space"),
    ("hotkey clashes: overlaps across forms, duplicates, refused by macOS; owners named; one hotkey per id",
     d["modifier_hotkeys"]["clash_problems"].count(" // ") == 3 and "Right⌥+Space (Search Emoji) overlap" in d["modifier_hotkeys"]["clash_problems"]
     and "Right⌘ (Brand Icons) overlap" in d["modifier_hotkeys"]["clash_problems"] and "Only Clipboard History gets it" in d["modifier_hotkeys"]["clash_problems"]
     and "F19 (Search Snippets) is in use by another app or by macOS" in d["modifier_hotkeys"]["clash_problems"]
     and d["modifier_hotkeys"]["clash_owner"] == "Open BetterPalette | Open BetterPalette | Search Files | Brand Icons | -"
     and d["modifier_hotkeys"]["set_hotkey"] == "true Right⌘+K | true ⌃⌥⌘V | main kept true" and d["modifier_hotkeys"]["settings_roundtrip"] == "ok"),
    ("modifier-hotkey tap never installs in a test run (%s)" % d["modifier_hotkeys"]["monitor_in_test_run"], d["modifier_hotkeys"]["monitor_in_test_run"] == "true count=1 → 0 (was 0)"),
    ("script folders: scriptsDirectories indexed and watched; ~ expands, relative skipped, each once",
     d["script_folders"]["extra_indexed"].startswith("BP Extra Folder Script") and d["script_folders"]["watched"] == "$TEST/scripts,$TEST/scripts-extra"
     and d["script_folders"]["directories"] == "$TEST/scripts,~/bp-a,/tmp/bp-b,/tmp/bp-c" and d["script_folders"]["relevant"] == "ynnn"),
    ("apps installed while running appear on their own (AppWatcher, FSEvents)", d["app_watcher"]["indexed"] == "BPWatchedOne" and d["app_watcher"]["live_added"] == "BPWatchedTwo"),
    ("script live reload (FSEvents): a new script appears, chmod -x removes it", d["script_folders"]["live_added"].startswith("BP Live Reload Script") and d["script_folders"]["live_removed"] == "gone"),
    ("meeting links: Zoom, Meet, Teams (Safe Links unwrapped), Webex, Chime, Slack huddles, Around, Whereby, GoTo, Jitsi, zoommtg, ZoomGov, FaceTime (%s)" % d["calendar"]["meeting_links"],
     d["calendar"]["meeting_links"] == "Zoom,Google Meet,Microsoft Teams,Webex,Amazon Chime,Slack Huddle,Around,Whereby,Microsoft Teams,-,Whereby,GoTo Meeting,Jitsi Meet,Zoom,Zoom,FaceTime"
     and d["calendar"]["meeting_urls"].split(" ")[0] == "https://us02web.zoom.us/j/81234567890?pwd=abc" and d["calendar"]["meeting_urls"].endswith("19%3ameeting_X%40thread.v2/0")),
    ("typed events: title, day, time, 'for 15 min', '1.5 hours', all day, ranges; dates alone and plain words aren't events (%s)" % d["calendar"]["parse"],
     d["calendar"]["parse"] == "Lunch with sam|+1|13:00|60 ; Standup|+1|09:30|15 ; Design review|+1|16:00|90 ; Dentist|Fri|all day ; Call mom|+1|12:00|60 ; - ; - ; -"
     and d["calendar"]["parse_range"] == "Review|+1|14:00|120"),
    ("availability: busy merged, short gaps dropped, from the next quarter hour, workdays of the week",
     d["calendar"]["availability_text"] == "Mon, Mar 16: 9:00 – 9:30 AM, 11:00 AM – 12:00 PM, 1:30 – 4:45 PM\nTue, Mar 17: no free time\n(times in GMT)"
     and d["calendar"]["availability_now"] == "Mon, Mar 16: 11:00 AM – 12:00 PM, 1:30 – 4:45 PM\n(times in GMT)"
     and d["calendar"]["availability_days"] == "Wed Thu Fri | Mon Tue Wed Thu Fri | Tue" and d["calendar"]["draft_when"] == "Mon, Mar 16 · 1:00 – 2:00 PM / Mon, Mar 16 – Tue, Mar 17 · All day"),
    ("Create Event in My Schedule: the row, the calendar choice (default first), recorded not saved; 'free tomorrow' offers availability",
     d["calendar"]["create_row"] == "calendar:create Create “Lunch with sam”" and d["calendar"]["confirm"].startswith("prompt Add to Work,Add to Home,Cancel | Lunch with sam · ")
     and d["calendar"]["confirm"].endswith(" · default") and d["calendar"]["created"].startswith("Lunch with sam|fixture-work|") and d["calendar"]["created"].endswith("|false")
     and d["calendar"]["availability_rows"] == "cmd:calendar-access,cmd:availability:tomorrow" and d["calendar"]["empty_rows"].endswith("cmd:availability:today,cmd:availability:tomorrow,cmd:availability:week")),
    ("query pin puts its result first", d["interactions"]["pin"] == "cmd:settings"),
    ("Switch Windows (fixture): 40 windows, current Space first, sections, search, ↵ unminimises and focuses, ⌘↵ minimises",
     d["interactions"].get("switch_windows") == "40 first=BetterPalette — Pull Request #42 sections=Current Space/Minimised and Hidden/Other Spaces raycast=Raycast Manual — Window Management log=focus 204 unminimised,minimise 202"),
    ("system commands: media, volume, mic, desktop, hide/unhide, Open Trash; no Empty Trash; all searchable",
     {"playpause", "nexttrack", "previoustrack", "volumeup", "volumedown", "mute", "volume:50", "micmute", "showdesktop", "hideothers", "unhideall", "opentrash", "quitall"} <= set(d["system_commands"])
     and "emptytrash" not in d["system_commands"] and all(v.endswith("[System]") for v in d["system_commands_root"].values())),
    ("volume math: sixteenth steps, clamped; 'volume 40' / 'vol 40%%' parse (%s | %s)" % (d["volume_math"], d["volume_parse"]),
     d["volume_math"] == "0.3750 0.2500 0.0000 1.0000 0.3750" and d["volume_parse"] == "40,40,100,-,-,-" and d["volume_hit"] == "Set Volume to 35% sys:volume:35"),
    ("window commands: halves cycle ½ → ⅓ → ⅔ → ½, gaps, previous display (%s)" % d["window_geometry"],
     d["window_geometry"] == "left×4: 0,25 720x800 → 0,25 480x800 → 0,25 960x800 → 0,25 720x800 | right gap 10: 725,35 705x780 | prev display: 120,99 600x400"),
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
# ROADMAP 5.8, 5.9, 5.15 on the Mac (ported from Windows: the same keys, file format and test cases).
pt = d.get("port", {})
def port(key, want, label):
    got = pt.get(key, "(missing)")
    good = got == want if not callable(want) else want(got)
    checks.append((label + ("" if good else " · got %r" % got), good))
port("rich_store", "flags 3 0 · sealed:true · rich:true plain:true · again 1 3 · edited 0 true", "rich clipboard: HTML and RTF kept sealed, pasted back (not as plain text), a formatted copy updates, an edit drops them")
port("rich_read", "111111111", "rich clipboard: formats read from ordinary copies only (never concealed, transient or 1Password ones), 1 MB at most")
port("emails", "missed:0 wrong:0 filter:true text:1", "clipboard: Email filter (one address and nothing else; Windows' cases)")
port("clip_actions", "Paste [↵], Copy to Clipboard [⌘↵], Paste as Plain Text [⇧↵], Paste as Rich Text [⌘⇧V] | false | Copy to Clipboard [↵], Paste [⌘↵]",
     "clipboard: Paste as Plain / Rich Text, clipboardPrimaryAction copy swaps ↵ and ⌘↵")
port("ocr_setting", "off:false idle:true", "clipboard: clipboardOcr idle schedules the background read, off never does")
port("keep_forever", "kept:true pruned:true", "clipboard: clipboardKeepForever keeps an old item; a 365-day limit prunes it")
port("retention", "1111111 effective false 14 · file true 30 · sneaky false · picked false 7", "clipboard: keep forever under a managed ClipboardMaxDays (the cap wins, settings.json keeps the user's choice)")
port("settings_keys", "paste idle true 🐙 → copy off 1 🐙", "settings: clipboardPrimaryAction, clipboardOcr, clipboardKeepForever, quicklink icon (Windows' keys; unknown values fall back)")
port("ql_asked", "prompt Repo=core | State: open,closed | Text → https://example.com/core/issues?state=closed&q=a%20b&c", "quicklinks: several arguments asked in turn, default prefilled, options as rows")
port("ql_typed", "State → https://example.com/web/issues?state=open&q=", "quicklinks: text typed after the keyword fills the first argument")
port("ql_plain", "false false 0 | prompt Argument 1 → https://example.com/b?q=zz%20top", "quicklinks: one plain argument with a keyword as before; without a keyword it's asked")
port("ql_arguments", "2 1 x|y https://x.test/one%20two?b=d", "quicklinks: arguments parsed (repeated names once), unasked ones take their default")
port("ql_tab", "Quicklink name=The Guide → The Guide [] again:root 1", "quicklinks: Create Quicklink from Browser Tab (made-up tab), a taken keyword dropped, no duplicate")
port("ql_save", "Save as Quicklink [⌘S] | bp-save.example.net → bp-save.example.net https://bp-save.example.net/page | clipboard link:true", "quicklinks: Save as Quicklink on URL rows (⌘S) and clipboard links")
port("ql_icons", "BP Rocket Link glyph:🚀 | emoji file auto auto auto emoji auto file | true", "quicklinks: icon (emoji drawn as the row's glyph, image files, else automatic; never a URL)")
port("ql_command", "indexed", "quicklinks: Create Quicklink from Browser Tab is a root command")
port("browser_tab", "Search or enter address notes:true budget:true deadline:true urls:[] titles:[] browsers:true scripts:true host:example.com",
     "browser tab: Firefox's address bar found without entering the page, bounded; addresses and titles (Windows' cases); one Apple Event for Safari/Chromium")
port("export", lambda v: v.startswith("leaked:[] kept:true shapes:true scrub:{\"a\":{\"list\":[{\"name\":\"n\"}]},\"hotkey\":\"h\",\"keywords\":{\"clipboard\":[]}} name:BetterPalette settings 2026-10-0"),
     "export: snippets, quicklinks and settings in Windows' format, no secrets at any depth")
port("import", "Imported 1 snippet · 1 snippet already here settings:true new:[] another⏎text true [\"t\"] | Imported 1 quicklink · 1 quicklink already here Docs [] 📚 live:1"
     " | EUR false copy aliases:em,prefs hotkeys:nil,⌥⌘35,⌥⌘8 hidden:true clipboard:cb,clip,pb position:true docs:1 again:false extra:{\"windowsCommandHotkeys\":{\"cmd:emoji\":\"Ctrl+Alt+E\"},\"windowsHotkey\":\"Alt+Space\"}"
     " | twice:Up to date true true | not ours:true planted:true mine:2", "import: BetterPalette files merge, skip duplicates, keep taken keywords/aliases/hotkeys, carry Windows' keys; twice = once")
port("import_live", "2 added: Imported 2 settings · JPY kept:true planted:false backup:true", "import: Import a File… applies a Windows export, writes its keys to settings.json, keeps settings.json.before-import")
port("raycast_keys", "Command-Option-9=⌥⌘9 Option-45=⌥45 Command-8=nil Command-Shift-8=nil Control-96=⌃96 Control-Command-9=⌃⌘9 Control-9=nil Option-999=nil nonsense=nil",
     "import: Raycast hotkeys are Carbon key codes; ⌘/⌘⇧/⌃ with a plain key are skipped")
port("raycast_classic", "Imported 1 quicklink, 1 snippet, 1 alias, 2 hotkeys · 1 alias already here · skipped 1 for commands that aren't here, 1 hotkey that can't be a Mac hotkey | aliases:mine,np hotkeys:⌥⌘11,⌥45 n=2 wiki:true addr:true",
     "import: Raycast export (rootSearch shape): aliases, hotkeys, quicklinks, snippets")
port("raycast_newer", "Imported 1 quicklink, 2 aliases, 3 hotkeys · skipped 2 for commands that aren't here | wiki:wk ⌥⌘13 textedit:note ⌃⌥45 code:⌥⌘9",
     "import: Raycast export (commands shape): apps and quicklinks, macosHotkey, a Windows hotkey with Ctrl → ⌘")
port("raycast_clash", "1 2", "import: one hotkey for two commands goes to the first; the palette's own is never taken")
# ROADMAP Phase 5 on the Mac (Palette.phase5Report): every check is "ok" or says what went wrong.
p5 = d.get("phase5", {})
names = {"root_files": "files in root search: Files before the fallbacks, 5 rows, narrowed as you type, none for sums/bangs/2 letters, switches, Recent Files",
         "root_files_keystroke": "files in root search: a keystroke's share < 1 ms p95 (%s)" % p5.get("root_files_keystroke_ms", "-"),
         "file_scopes_hidden": "folders to search (~, duplicates), hidden files and ~/Library, browsing, settings keys",
         "fallbacks": "fallback commands: default, order, quicklinks, none, Settings' list, fallbackCommands unset by default",
         "disable_deeplink": "⇧⌘D disables a command (search and empty search), Enable brings it back, not Settings or apps; Copy Deeplink round-trips",
         "favorites_keys_history": "⌥⌘↑/↓ favourites order, ⌃J/⌃K, ⌘Esc to root (also with Esc closes), Reset Search History, shortcut sheet",
         "quick_look": "⌘Y: a clipboard item as a private file (0600 in a 0700 folder), removed after; nothing shown off screen",
         "workdays": "workdays until / between / + n workdays / in n working days (Mon–Fri), Fri→Mon is 1",
         "copy_question_answer": "Copy Question and Answer (⇧⌘C) on sums, conversions and date cards, root search only"}
for key, label in names.items():
    v = p5.get(key, "missing")
    checks.append(("Phase 5 · " + label + ("" if v == "ok" else " · " + v), v == "ok"))
pipe = d.get("phase5_pipeline", "-")
checks.append(("Phase 5 · root files end to end (temp folder): typing waits for nothing, rows land with the selection kept, typing on narrows (%s)" % pipe,
               pipe == "before=none selected=cmd:files:zzwalk files=zzwalk beta.md,zzwalk alpha.md kept=cmd:files:zzwalk section=true narrowed=zzwalk beta.md after=zzwalk beta.md"))
ok = True
for name, good in checks:
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name)
    ok &= bool(good)
sys.exit(0 if ok else 1)
PY

echo "==> AI: saved chats, models and providers, AI commands, translator, remote MCP and its OAuth (mocks on 127.0.0.1)"
# --ai-test (macos/Sources/SelfTestAI.swift) in its own BP_HOME: ai_tools_mock.py answers chats, checks, translations
# and the tool loop; mcp_http_mock.py is a remote MCP server (streamable HTTP, SSE replies, HTTP+SSE);
# mcp_oauth_mock.py is one behind an OAuth sign-in. No browser opens; the selection is a stub.
mkdir -p "$TMP/aihome"
python3 -u "$ROOT/scripts/fixtures/ai_tools_mock.py" >"$TMP/ai2.port" 2>/dev/null &
AI2=$!
python3 -u "$ROOT/scripts/fixtures/mcp_http_mock.py" >"$TMP/mcphttp.port" 2>/dev/null &
MCPHTTP=$!
python3 -u "$ROOT/scripts/fixtures/mcp_oauth_mock.py" >"$TMP/mcpoauth.port" 2>/dev/null &
MCPOAUTH=$!
sleep 1
BP_HOME="$TMP/aihome" BP_AI_TEST_AI="http://127.0.0.1:$(cat "$TMP/ai2.port")/v1" BP_AI_TEST_MCP="http://127.0.0.1:$(cat "$TMP/mcphttp.port")" \
  BP_AI_TEST_OAUTH="http://127.0.0.1:$(cat "$TMP/mcpoauth.port")" BP_AI_TEST_FIXTURE="$ROOT/scripts/fixtures/settings-windows.json" \
  "$BIN" --ai-test "$TMP/aitest.json" >/dev/null 2>&1
{ kill $AI2 $MCPHTTP $MCPOAUTH && wait $AI2 $MCPHTTP $MCPOAUTH; } 2>/dev/null
python3 - "$TMP/aitest.json" "$ROOT" <<'PY' || FAILS=$((FAILS + 1))
import json, os, re, sys
try: d = json.load(open(sys.argv[1]))
except Exception: d = {"checks": {"--ai-test wrote no report": "no report"}}
checks = d.get("checks", {})
want = 9  # every check ran: the three mocks were up
ok = len(checks) == want
for name, result in sorted(checks.items()):
    good = result == "ok"
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name + ("" if good else " · " + result[:300]))
    ok &= good
if len(checks) != want: print("  \033[31m✗\033[0m %d of %d AI checks ran" % (len(checks), want))
# Chats live in ai-chats/, which the settings backup never copies (it names its files).
backup = open(os.path.join(sys.argv[2], "scripts/backup-settings.sh")).read()
files = re.search(r"for f in ([^;]+); do", backup).group(1).split()
good = "ai-chats" not in backup and all(not f.startswith("ai-") for f in files)
print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + "saved chats (ai-chats/) are never in a settings backup (it copies %s)" % ", ".join(files))
sys.exit(0 if ok and good else 1)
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

echo "==> managed settings (BP_MANAGED_JSON, no profile installed) and corporate network for extensions"
# The user's own settings.json; two policies (allow-lists, then the off switches); a fake system proxy on
# 127.0.0.1 and a throwaway root CA standing in for the keychain's. No real network, no keychain.
MT="$TMP/managed-home" # BP_HOME: its own folder, so a concurrent test run can't clear it underneath
user_settings() {
  rm -rf "$MT" && mkdir -p "$MT"
  python3 - "$MT/settings.json" <<'PY'
import json, sys, uuid
json.dump({"aiProvider": "openai", "aiBaseURL": "https://user.example/v1", "aiModel": "user-model", "clipboardHistory": True,
           "clipboardRetentionDays": 90, "sandboxExtensions": False, "showClock": True, "clipboardIgnoredApps": ["com.user.app"], "onboardingDone": True,
           "mcpServers": [{"id": str(uuid.uuid4()), "name": "approved", "command": "npx", "args": ["-y", "@corp/mcp-jira"], "enabled": True},
                          {"id": str(uuid.uuid4()), "name": "homemade", "command": "python3", "args": ["server.py"], "enabled": True}]}, open(sys.argv[1], "w"))
PY
}
cat > "$TMP/managed-allow.json" <<'JSON'
{"AIEnabled": true, "AIAllowedProviders": ["apple", "ollama"], "AIProvider": "ollama", "AIBaseURL": "http://ai-gateway.corp.test:11434",
 "AIModel": "corp-model", "ClipboardHistoryEnabled": false, "ClipboardMaxDays": 7, "ClipboardIgnoredApps": ["com.corp.secrets"],
 "ExtensionsEnabled": true, "ExtensionAllowList": ["svgl"], "ExtensionSandboxRequired": true, "MCPEnabled": true, "AllowedMCPServers": ["npx -y @corp/*"]}
JSON
cat > "$TMP/managed-off.json" <<'JSON'
{"AIEnabled": false, "ClipboardHistoryEnabled": true, "ExtensionsEnabled": false, "MCPEnabled": false}
JSON
python3 - "$TMP/proxy.port" "$TMP/proxy.log" <<'PY' &
import socket, sys
s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); s.bind(("127.0.0.1", 0)); s.listen(8); s.settimeout(40)
open(sys.argv[1], "w").write(str(s.getsockname()[1]))
try:
    while True:
        c, _ = s.accept()
        line = c.recv(1024).split(b"\r\n")[0].decode(errors="replace")
        open(sys.argv[2], "a").write(line + "\n")
        c.sendall(b"HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n"); c.close()
except Exception:
    pass
PY
PROXY_PID=$!
sleep 0.5
PORT="$(cat "$TMP/proxy.port")"
printf '{"HTTPSEnable": 1, "HTTPSProxy": "127.0.0.1", "HTTPSPort": %s, "HTTPEnable": 1, "HTTPProxy": "127.0.0.1", "HTTPPort": %s, "ExceptionsList": ["*.corp.test", "169.254/16", "intranet"]}' "$PORT" "$PORT" > "$TMP/proxy.json"
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$TMP/ca.key" -out "$TMP/ca.pem" -days 2 -subj "/CN=BP Test Corporate Root" >/dev/null 2>&1
user_settings
BP_HOME="$MT" BP_MANAGED_JSON="$TMP/managed-allow.json" BP_TEST_PROXY_JSON="$TMP/proxy.json" BP_TEST_CA_PEM="$TMP/ca.pem" "$BIN" --managed-test "$TMP/managed-allow.out.json" >/dev/null 2>&1
user_settings
BP_HOME="$MT" BP_MANAGED_JSON="$TMP/managed-off.json" "$BIN" --managed-test "$TMP/managed-off.out.json" >/dev/null 2>&1
{ kill $PROXY_PID && wait $PROXY_PID; } 2>/dev/null
# The install script refuses what the policy blocks, before building anything.
mkdir -p "$TMP/ext-src/bp-not-allowed" "$TMP/mhome" && echo '{"name": "bp-not-allowed"}' > "$TMP/ext-src/bp-not-allowed/package.json"
BP_HOME="$TMP/mhome" BP_MANAGED_JSON="$TMP/managed-allow.json" bash "$ROOT/scripts/install-extension.sh" bp-not-allowed --from "$TMP/ext-src" >"$TMP/install-blocked.log" 2>&1
INSTALL_STATUS=$?
python3 - "$TMP/managed-allow.out.json" "$TMP/managed-off.out.json" "$TMP/proxy.log" "$TMP/ca.pem" "$INSTALL_STATUS" "$TMP/install-blocked.log" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
a, o = json.load(open(sys.argv[1])), json.load(open(sys.argv[2]))
proxy_log = open(sys.argv[3]).read() if __import__("os").path.exists(sys.argv[3]) else ""
ca = "".join(l for l in open(sys.argv[4]).read().splitlines() if "CERTIFICATE" not in l)
install_status, install_log = int(sys.argv[5]), open(sys.argv[6]).read()
e, f, env = a.get("effective", {}), a.get("file_after_locked_edits", {}), a.get("node_env", {})
probe = a.get("node_probe") if isinstance(a.get("node_probe"), dict) else {}
checks = [
    ("policy read from BP_MANAGED_JSON", a.get("active") and a.get("source") == "BP_MANAGED_JSON"),
    ("AIProvider / AIBaseURL / AIModel forced and locked", e.get("aiProvider") == "ollama" and e.get("aiBaseURL") == "http://ai-gateway.corp.test:11434" and e.get("aiModel") == "corp-model"
     and all(a["locks"][k] for k in ("aiProvider", "aiBaseURL", "aiModel"))),
    ("AIAllowedProviders: a request to OpenAI is refused, nothing sent", "doesn't allow OpenAI-compatible" in a.get("ai_openai", "") and a["ai_block"]["anthropic"] and not a["ai_block"]["ollama"] and not a["ai_block"]["apple"]),
    ("AIBaseURL / AIModel win over the user's endpoint at request time", a.get("ai_endpoint") == "http://ai-gateway.corp.test:11434 corp-model"),
    ("ClipboardHistoryEnabled=false: recording off and locked", e.get("clipboardHistory") is False and a["locks"]["clipboardHistory"] and not a.get("clipboard_capture_allowed")),
    ("ClipboardMaxDays=7 caps retention (90 → 7, 300 → 7) and the cleanup cutoff", e.get("clipboardRetentionDays") == 7 and a["after_locked_edits"]["clipboardRetentionDays"] == 7
     and a.get("clipboard_retention_days") == 3 and a.get("clipboard_cutoff_days") == 3),
    ("ClipboardIgnoredApps adds to the user's list", a.get("clipboard_ignored") == ["com.corp.secrets", "com.user.app"]),
    ("ExtensionSandboxRequired: sandbox forced on and locked", e.get("sandboxExtensions") is True and a["after_locked_edits"]["sandboxExtensions"] is True and a["locks"]["sandbox"]),
    ("locked values snap back when set from code", a["after_locked_edits"]["aiProvider"] == "ollama" and a["after_locked_edits"]["clipboardHistory"] is False),
    ("settings.json keeps the user's own values (profile never written)", f.get("aiProvider") == "openai" and f.get("aiBaseURL") == "https://user.example/v1" and f.get("aiModel") == "user-model"
     and f.get("clipboardHistory") is True and f.get("clipboardRetentionDays") == 90 and f.get("sandboxExtensions") is False and f.get("showClock") is False),
    ("a change under the cap is the user's and is saved", a.get("file_retention_after_user_change") == 3),
    ("ExtensionAllowList: svgl allowed, others refuse to start with the reason", a["extension_failures"].get("svgl") == "" and "doesn't allow the “bp-not-allowed” extension" in a["extension_failures"].get("bp-not-allowed", "")),
    ("ExtensionAllowList: install-extension.sh refuses before building (exit 3)", install_status == 3 and "doesn't allow the “bp-not-allowed” extension" in install_log),
    ("AllowedMCPServers: only the approved command line runs", a.get("mcp_runnable") == ["approved"] and "homemade" in a["mcp_block"]["homemade"] and a["mcp_block"]["approved"] == ""),
    ("AIEnabled=false: provider off, chat and extension AI refused, file keeps openai", o["effective"]["aiProvider"] == "none" and o["locks"]["aiProvider"]
     and "AI is turned off by your organization" in o.get("ai_openai", "") and "AI is turned off" in o.get("extension_ai", "") and o["file_after_locked_edits"]["aiProvider"] == "openai"),
    ("ClipboardHistoryEnabled=true locks it on", o["effective"]["clipboardHistory"] is True and o["locks"]["clipboardHistory"]),
    ("ExtensionsEnabled=false blocks every extension", "turned off by your organization" in o["extension_failures"].get("svgl", "") and "turned off" in o["extension_failures"].get("bp-not-allowed", "")),
    ("MCPEnabled=false: no server starts", o.get("mcp_runnable") == [] and all("turned off" in v for v in o["mcp_block"].values())),
    ("node env: HTTPS_PROXY/HTTP_PROXY from the system proxy, NODE_USE_ENV_PROXY=1", env.get("HTTPS_PROXY", "").startswith("http://127.0.0.1:") and env.get("HTTP_PROXY") == env.get("HTTPS_PROXY")
     and env.get("https_proxy") == env.get("HTTPS_PROXY") and env.get("NODE_USE_ENV_PROXY") == "1" and env.get("PATH") == "/usr/bin:/bin"),
    ("node env: NO_PROXY = localhost + exceptions (CIDR dropped): %s" % env.get("NO_PROXY"), env.get("NO_PROXY") == "localhost,127.0.0.1,::1,*.corp.test,intranet"),
    ("node env: NODE_EXTRA_CA_CERTS → PEM with the keychain's extra root (0644)", env.get("NODE_EXTRA_CA_CERTS", "").endswith("extra-ca-certs.pem") and ca and ca in a.get("ca_file", "").replace("\n", "") and a.get("ca_file_mode") == 0o644),
    ("sandboxed node reads the CA bundle and loads it (no 'Ignoring extra certs')", probe.get("ca") == "READ" and "Ignoring extra certs" not in a.get("node_stderr", "") and "EHPA" not in a.get("node_stderr", "")),
    ("sandboxed node fetch goes through the proxy (CONNECT bp-proxy-test.invalid:443)", "CONNECT bp-proxy-test.invalid:443" in proxy_log),
]
ok = True
for name, good in checks:
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name)
    ok &= bool(good)
sys.exit(0 if ok else 1)
PY
rm -rf "$MT"
python3 - "$ROOT" <<'PY' || FAILS=$((FAILS + 1))
import plistlib, re, sys
root = sys.argv[1]
p = plistlib.load(open(root + "/docs/managed/BetterPalette.mobileconfig", "rb"))
keys = set(p["PayloadContent"][0]["PayloadContent"]["dev.kobetools.betterpalette"]["Forced"][0]["mcx_preference_settings"])
code = set(re.findall(r'"([A-Za-z]+)"', re.search(r"static let keys = \[(.*?)\]", open(root + "/macos/Sources/Managed.swift").read(), re.S).group(1)))
doc = set(re.findall(r"^\| `(\w+)` \|", open(root + "/docs/manual/reference/managed-settings.md").read(), re.M))
good = keys <= code and code == doc
print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + "sample profile parses; every key in it and in Managed.swift is documented" + ("" if good else " %s" % ((keys - code, code ^ doc),)))
sys.exit(0 if good else 1)
PY

echo "==> settings.json shared with Windows"
# scripts/fixtures/settings-windows.json was written by the Windows build's own SettingsData (its Settings*.cs
# compiled on this Mac) after using its Windows-first features: windows* keys, AI providers and models, remote
# MCP, quicklink icons, per-command models. A Mac save must keep every key and field it doesn't know.
mkdir -p "$TMP/passthrough"
cp "$ROOT/scripts/fixtures/settings-windows.json" "$TMP/passthrough/settings.json"
BP_HOME="$TMP/passthrough" "$BIN" --settings-passthrough "$TMP/passthrough.json" >/dev/null 2>&1
python3 - "$TMP/passthrough.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
try: d = json.load(open(sys.argv[1]))
except Exception: d = {"lost": ["(no report)"], "keys_before": 0, "keys_after": 0, "alias_cleared": False}
good = not d["lost"] and d["alias_cleared"] and d["keys_before"] > 60
print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + "a Mac save keeps the Windows build's keys and fields (%d keys)" % d["keys_after"] + ("" if good else " · lost: %s" % d["lost"][:12]))
sys.exit(0 if good else 1)
PY

echo "==> settings window speed"
# --perf-settings: each page's first frame and redraw after a settings change; then the Extensions pages'
# real interactions (typing in the overview's search, opening an extension's page, scrolling it, a command
# turned off and on, an alias typed and committed, a hotkey recorded, going back), each timed from the event
# to the main run loop going quiet (SwiftUI update, layout, drawing, settings sinks, disk writes).
# Budgets: the median repetition < 50 ms (three 60 Hz frames, where a click or key starts to feel laggy)
# and none > 100 ms. The old SwiftUI Table took 77-319 ms (median) and up to 363 ms. Best of two runs
# when the first is over (a busy machine).
"$BIN" --perf-settings "$TMP/sp1.json" >/dev/null 2>&1
cat > "$TMP/sp.py" <<'PY'
import json, sys
quiet = sys.argv[1] == "-q"
runs = [json.load(open(p)) for p in sys.argv[2:] if open(p).read().strip()]
pages = {k: {m: min(r[k][m] for r in runs) for m in ("first", "after_change")} for k in runs[0] if "first" in runs[0][k]}
inter = {k: {m: min(r.get("extensions_interactions", {}).get(k, {}).get(m, 1e6) for r in runs) for m in ("median", "worst")}
         for k in runs[0].get("extensions_interactions", {})}
bad = {k: v for k, v in pages.items() if v["first"] > 1000 or v["after_change"] > 250}
slow = {k: "%.0f/%.0f" % (v["median"], v["worst"]) for k, v in inter.items() if not k.startswith("skipped") and (v["median"] > 50 or v["worst"] > 100)}
worst = max(pages, key=lambda k: pages[k]["first"])
if not quiet:
    print(("  \033[32m✓\033[0m " if not bad else "  \033[31m✗\033[0m ") + "every Settings page opens < 1 s and redraws < 250 ms (slowest: %s %.0f ms)" % (worst, pages[worst]["first"]) + ("" if not bad else " · slow: %s" % bad))
    if any(k.startswith("skipped") for k in inter):
        print("  - Extensions page interactions not measured (fewer than two extensions installed)")
    else:
        summary = ", ".join("%s %.0f/%.0f" % (k, v["median"], v["worst"]) for k, v in sorted(inter.items()))
        print(("  \033[32m✓\033[0m " if not slow else "  \033[31m✗\033[0m ") + "Extensions page interactions: median < 50 ms, worst < 100 ms (" + summary + ")" + ("" if not slow else " · slow: %s" % slow))
sys.exit(1 if bad or slow or not inter else 0)
PY
if ! python3 "$TMP/sp.py" -q "$TMP/sp1.json"; then "$BIN" --perf-settings "$TMP/sp2.json" >/dev/null 2>&1; fi
python3 "$TMP/sp.py" - "$TMP"/sp[0-9].json || FAILS=$((FAILS + 1))

echo "==> extension store (mock store on 127.0.0.1, isolated profile; no network)"
# scripts/fixtures/store_mock.py stands in for Raycast's listing, GitHub's tree API and raw files. The
# fixture installs through the bundled install-extension.sh with the pinned toolchain already on this
# Mac (read-only; skipped if it isn't there), into a throwaway BP_HOME; uninstall goes to a test Trash.
python3 "$ROOT/scripts/fixtures/store_mock.py" >"$TMP/store.port" &
STOREMOCK=$!
sleep 1
STORE_URL="http://127.0.0.1:$(cat "$TMP/store.port")"
mkdir -p "$TMP/storehome" "$TMP/storehome2"
BP_HOME="$TMP/storehome" BP_STORE_MOCK="$STORE_URL" BP_TOOLCHAIN="$HOME/Library/Application Support/BetterPalette" "$BIN" --store-test "$TMP/store.json" >/dev/null 2>&1
echo '{"ExtensionAllowList": ["something-else"]}' > "$TMP/store-managed.json"
BP_HOME="$TMP/storehome2" BP_MANAGED_JSON="$TMP/store-managed.json" BP_STORE_MOCK="$STORE_URL" "$BIN" --store-test "$TMP/store-blocked.json" >/dev/null 2>&1
kill $STOREMOCK 2>/dev/null; wait $STOREMOCK 2>/dev/null
python3 - "$TMP/store.json" "$TMP/store-blocked.json" <<'PY' || FAILS=$((FAILS + 1))
import json, sys
d, blocked = json.load(open(sys.argv[1])), json.load(open(sys.argv[2]))
dl = d.get("download", {})
installed = "install" not in d  # "skipped: no pinned toolchain" otherwise
checks = [
    ("store listing loads and searches (%s)" % d.get("error", "ok"), d.get("listed") == ["bp-store-fixture", "bp-store-tampered"] and d.get("search") == ["bp-store-fixture"]),
    ("source whose files don't match GitHub's hashes is refused", "doesn't match the hash" in d.get("tampered", "")),
    ("source downloads (no symlinks, no store screenshots) and the scan finds what it does", dl.get("files") == 5 and not dl.get("symlink_written") and not dl.get("metadata_written") and dl.get("caps") == ["network"]),
]
if installed:
    checks += [
        ("installs through install-extension.sh with progress; temp source removed", d.get("installed_commands") == ["index", "ping"] and "Installing dependencies (npm ci --ignore-scripts)…" in d.get("install_progress", []) and d.get("source_cleaned")),
        ("lock file records the store commit and the scan (the sandbox reads it)", d.get("lock", {}).get("commit") == "a" * 40 and d.get("lock", {}).get("caps") == ["network"] and d.get("lock", {}).get("store", "").startswith("https://www.raycast.com/")),
        ("update check: same commit is up to date, a newer listing is an update", d.get("update_same") == "up to date" and d.get("update_new") == "update ccccccc"),
        ("uninstall: to the (test) Trash, out of the lock file, aliases dropped", d.get("uninstalled") and d.get("in_test_trash") and d.get("alias_removed")),
    ]
else:
    print("  - install, update and uninstall not checked: %s" % d.get("install"))
checks.append(("a managed allow-list blocks the download before any source is fetched", "allow-list" in blocked.get("error", "") and "allow-list" in blocked.get("tampered", "")))
ok = True
for name, good in checks:
    print(("  \033[32m✓\033[0m " if good else "  \033[31m✗\033[0m ") + name)
    ok &= bool(good)
sys.exit(0 if ok else 1)
PY

if [[ -n "${BP_SKIP_LIVE:-}" ]]; then
  # Drives the real palette on screen with key and scroll events: skipped while someone is using the Mac.
  echo "==> live palette speed: skipped (BP_SKIP_LIVE)"
else
echo "==> live palette speed (real key and scroll events on screen, main-thread time per frame)"
# --perf-live drives the on-screen palette (nearly transparent) and times every run-loop turn: the
# event, the layout, the frame, and any late async work landing in between. Best of two runs (three if those disagree).
PERF_EXT=""
[[ -d "$HOME/Library/Application Support/BetterPalette/extensions/svgl" ]] && PERF_EXT="svgl/index"
BP_PERF_EXT="$PERF_EXT" "$BIN" --perf-live "$TMP/live1.json" >/dev/null 2>&1
BP_PERF_EXT="$PERF_EXT" "$BIN" --perf-live "$TMP/live2.json" >/dev/null 2>&1
cat > "$TMP/live.py" <<'PY'
import json, sys
quiet = sys.argv[1] == "-q"
runs = [json.load(open(p)) for p in sys.argv[2:] if open(p).read().strip()]
best = {k: {m: min(r[k][m] for r in runs if k in r) for m in runs[0][k]} for k in runs[0] if isinstance(runs[0][k], dict) and "cpu_worst" in runs[0][k]}
bad = []
for k, v in sorted(best.items()):
    if k.endswith("_open"): limit = ("cpu_worst", 40)       # hotkey to first frame: 30 ms budget, some slack
    elif k == "ext_live_render": limit = ("cpu_worst", 16)  # an extension's late render must fit in a frame
    else: limit = ("cpu_worst", 25)                         # typing, ⌫, held arrows, trackpad scroll
    if v[limit[0]] > limit[1] or (not k.endswith("_open") and v["cpu_p95"] > 10): bad.append("%s %.1f/%.1f ms" % (k, v["cpu_worst"], v["cpu_p95"]))
summary = ", ".join("%s %.0f" % (k, v["cpu_worst"]) for k, v in sorted(best.items()))
quiet or print(("  \033[32m✓\033[0m " if not bad else "  \033[31m✗\033[0m ") + "every frame's main-thread work < 25 ms, p95 < 10 ms; opening a mode < 40 ms (" + summary + ")" + ("" if not bad else " · slow: " + "; ".join(bad)))
sys.exit(1 if bad else 0)
PY
# A busy machine (parallel builds) can push one scenario over; a third run decides.
if ! python3 "$TMP/live.py" -q "$TMP/live1.json" "$TMP/live2.json"; then
  BP_PERF_EXT="$PERF_EXT" "$BIN" --perf-live "$TMP/live3.json" >/dev/null 2>&1
fi
python3 "$TMP/live.py" - "$TMP"/live[0-9].json || FAILS=$((FAILS + 1))
# ⌘Y on the on-screen palette: the real QLPreviewPanel, the palette as its controller, following ↓, closed by ⌘Y.
QL="$(python3 -c "import json;print(json.load(open('$TMP/live1.json')).get('quicklook','-'))" 2>/dev/null)"
check "Quick Look on ⌘Y: real panel, palette is its controller, follows the selection, ⌘Y closes ($QL)" \
  "[ '$QL' = 'open=true controller=true item=look one.txt follows=look two.txt closed=true' ]"
fi

echo "==> snapshots render"
"$BIN" --snapshot "$TMP/shots" >/dev/null 2>&1
check "palette snapshots (20+)" "[ \$(ls '$TMP/shots' 2>/dev/null | wc -l) -ge 20 ]"
check "snapshots: formatted clipboard item, Email filter, quicklink argument prompt, emoji quicklink icon" \
  "( for s in 47-clipboard-rich 48-clipboard-emails 49-quicklink-args 50-quicklink-icon; do [ -s '$TMP/shots/'\$s.png ] || exit 1; done )"
check "Ask AI snapshots: a chat with code blocks, AI Chats, the model picker, the translator, its languages, the chat's actions" \
  "( for f in 54-ai-chat-code 55-ai-chats 56-ai-model 57-translator 58-translate-languages 59-ai-chat-actions; do test -s '$TMP/shots/'\$f.png || exit 1; done )"
check "grid and emoji-extras snapshots (Brand Icons and Screenshots dark and light, pinned and toned emoji, the skin-tone prompt)" "[ \$(ls '$TMP/shots/60-logos-grid.png' '$TMP/shots/61-logos-grid-light.png' '$TMP/shots/62-screenshots-grid.png' '$TMP/shots/63-screenshots-light.png' '$TMP/shots/64-emoji-pinned-toned.png' '$TMP/shots/65-emoji-skin-tone.png' 2>/dev/null | wc -l) -eq 6 ]"
"$BIN" --snapshot-settings "$TMP/settings" >/dev/null 2>&1
check "settings snapshots" "[ \$(ls '$TMP/settings' 2>/dev/null | wc -l) -ge 10 ]"
check "calendar snapshots: create row, calendar choice, availability; Settings → Calendar and the conflicts list" "test -s '$TMP/shots/51-calendar-create.png' && test -s '$TMP/shots/52-calendar-confirm.png' && test -s '$TMP/shots/53-calendar-availability.png' && test -s '$TMP/settings/settings-10-calendar.png' && test -s '$TMP/settings/settings-general-conflicts.png'"
check "Phase 5 snapshots: root files, recent files, workdays card, ⇧⌘C; Files and Fallback Commands, Disabled Commands" \
  "( for f in shots/60-root-files shots/61-recent-files shots/62-workdays-card shots/63-copy-question-answer settings/settings-general-files-fallbacks settings/settings-commands-disabled; do test -s '$TMP/'\$f.png || exit 1; done )"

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
