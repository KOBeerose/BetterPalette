#!/usr/bin/env bash
# Build BetterPalette.app: Rust core (static lib) + AppKit shell + bundled data.
#   bash scripts/build-macos.sh            build into build/
#   INSTALL=1 bash scripts/build-macos.sh  also install to ~/Applications and (re)launch
#
# Data sources (read at build time):
#   BANGS_JSON        the bang list             (default: shared/bangs.json, Kagi's bangs; see scripts/update-bangs.sh)
#   SIMPLE_ICONS_DIR  simple-icons checkout     (default: .examples/simple-icons, see scripts/fetch-examples.sh)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="${BUILD_DIR:-$ROOT/build}"   # BUILD_DIR lets parallel builds (agents, CI) not clobber each other
MIN_MACOS="14.0"
APP="$OUT/BetterPalette.app"
APP_ID="dev.kobetools.betterpalette"
VERSION="$(cat "$ROOT/VERSION" 2>/dev/null || echo 0.0.0)"
DEST="${INSTALL_DIR:-$HOME/Applications}/BetterPalette.app"

# Personal branch: the owner's ReBang list (DuckDuckGo + Kagi, ranked) when it is checked out, else the shared one.
BANGS_JSON="${BANGS_JSON:-$(ls "$HOME"/Coding/bang/public/bangs.*.json 2>/dev/null | head -1 || true)}"
BANGS_JSON="${BANGS_JSON:-$ROOT/shared/bangs.json}"
SIMPLE_ICONS_DIR="${SIMPLE_ICONS_DIR:-$ROOT/.examples/simple-icons}"

echo "==> core"
MACOSX_DEPLOYMENT_TARGET="$MIN_MACOS" cargo build --release --quiet --manifest-path "$ROOT/core/Cargo.toml" --target-dir "${CARGO_TARGET_DIR:-$ROOT/core/target}"

echo "==> app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
swiftc -O -swift-version 5 -target "arm64-apple-macos$MIN_MACOS" \
  -import-objc-header "$ROOT/core/include/bp_core.h" \
  "$ROOT"/macos/Sources/*.swift "$ROOT"/macos/Sources/Extensions/*.swift \
  -L "${CARGO_TARGET_DIR:-$ROOT/core/target}/release" -lbp_core -lsqlite3 \
  -framework AppKit -framework Carbon -framework SwiftUI -framework ServiceManagement \
  -Xlinker -dead_strip -g \
  -o "$APP/Contents/MacOS/BetterPalette"
# Symbols go to a dSYM next to the app (for reading crash reports), not into the shipped binary.
rm -rf "$OUT/BetterPalette.app.dSYM"
if [[ -d "$APP/Contents/MacOS/BetterPalette.dSYM" ]]; then mv "$APP/Contents/MacOS/BetterPalette.dSYM" "$OUT/BetterPalette.app.dSYM"
else dsymutil "$APP/Contents/MacOS/BetterPalette" -o "$OUT/BetterPalette.app.dSYM" 2>/dev/null || true; fi
strip -x "$APP/Contents/MacOS/BetterPalette"

cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>$APP_ID</string>
  <key>CFBundleName</key><string>BetterPalette</string>
  <key>CFBundleDisplayName</key><string>BetterPalette</string>
  <key>CFBundleExecutable</key><string>BetterPalette</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$(git -C "$ROOT" rev-list --count HEAD 2>/dev/null || echo 1)</string>
  <key>LSMinimumSystemVersion</key><string>$MIN_MACOS</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>NSCalendarsFullAccessUsageDescription</key><string>BetterPalette shows your events in My Schedule, with one-key Join for meeting links, adds the events you type there, and copies when you're free. Nothing leaves this Mac.</string>
  <key>NSCalendarsUsageDescription</key><string>BetterPalette shows today's and tomorrow's events in My Schedule. Nothing leaves this Mac.</string>
  <key>NSAppleEventsUsageDescription</key><string>Raycast extensions you run can read your browser's tabs (BrowserExtension) and BetterPalette can show Finder items. Only when you use them.</string>
  <key>NSRemindersFullAccessUsageDescription</key><string>Raycast extensions such as Apple Reminders list and edit your reminders. Nothing leaves this Mac.</string>
  <key>NSContactsUsageDescription</key><string>BetterPalette searches your contacts so you can copy, email or call them. Nothing leaves this Mac.</string>
  <key>CFBundleURLTypes</key><array><dict>
    <key>CFBundleURLName</key><string>BetterPalette deep links</string>
    <key>CFBundleURLSchemes</key><array><string>betterpalette</string></array>
  </dict></array>
</dict></plist>
EOF

[[ -f "$ROOT/macos/AppIcon.icns" ]] || swift "$ROOT/scripts/make-icon.swift" "$ROOT/macos/AppIcon.icns"
cp "$ROOT/macos/AppIcon.icns" "$APP/Contents/Resources/AppIcon.icns"

echo "==> data"
# Vicinae's extension runtime (GPL-3.0, private use), see vendor/vicinae-runtime/README.md.
mkdir -p "$APP/Contents/Resources/vicinae-runtime"
cp "$ROOT/vendor/vicinae-runtime/extension-manager.js" "$APP/Contents/Resources/vicinae-runtime/"
cp "$ROOT/macos/Sources/Extensions/bp-overlay.js" "$APP/Contents/Resources/vicinae-runtime/" # our additions, preloaded (node -r)
# The Store's installer (Settings → Extensions → Browse Store): the same script, capability scan and
# pinned esbuild lockfile as installing from the command line.
mkdir -p "$APP/Contents/Resources/installer/scripts/esbuild-pin"
cp "$ROOT/scripts/install-extension.sh" "$ROOT/scripts/extension-scan.py" "$APP/Contents/Resources/installer/scripts/"
cp "$ROOT/scripts/esbuild-pin/package.json" "$ROOT/scripts/esbuild-pin/package-lock.json" "$APP/Contents/Resources/installer/scripts/esbuild-pin/"
# Emoji in Unicode's order with groups and keywords (shared with the Windows shell; windows/scripts/gen-data.py).
cp "$ROOT/windows/data/emoji.tsv" "$APP/Contents/Resources/emoji.tsv"
if [[ -n "$BANGS_JSON" && -f "$BANGS_JSON" ]]; then
  cp "$BANGS_JSON" "$APP/Contents/Resources/bangs.json"
else
  echo "  (no bang DB found; set BANGS_JSON) — bangs disabled"
fi
if [[ -d "$SIMPLE_ICONS_DIR/icons" ]]; then
  # All SVGs in one file (memory-mapped at run time) instead of 3,400 small files: 5 MB on disk
  # instead of 15 MB of 4 KB blocks, and one open instead of one per logo.
  # Each SVG's <title> is joined with data/simple-icons.json (hex, aliases) into a small index,
  # with its offset and length in the pack.
  python3 - "$SIMPLE_ICONS_DIR" "$APP/Contents/Resources/logos.json" "$APP/Contents/Resources/logos.svgpack" <<'PY'
import glob, html, json, os, re, sys
src, out, pack = sys.argv[1], sys.argv[2], sys.argv[3]
meta = {i["title"]: i for i in json.load(open(os.path.join(src, "data", "simple-icons.json")))}
logos = []
with open(pack, "wb") as blob:
    for path in sorted(glob.glob(os.path.join(src, "icons", "*.svg"))):
        raw = open(path, "rb").read()
        m = re.search(r"<title>(.*?)</title>", raw.decode("utf-8"))
        if not m:
            continue
        title = html.unescape(m.group(1))
        info = meta.get(title, {})
        aliases = info.get("aliases", {})
        names = list(aliases.get("aka", [])) + [d.get("title", "") for d in aliases.get("dup", [])]
        logos.append({"slug": os.path.basename(path)[:-4], "title": title, "hex": info.get("hex", "888888"), "aliases": [n for n in names if n],
                      "o": blob.tell(), "n": len(raw)})
        blob.write(raw)
json.dump(logos, open(out, "w"), separators=(",", ":"))
print(f"  {len(logos)} logos")
PY
else
  echo "  (no simple-icons at $SIMPLE_ICONS_DIR; run scripts/fetch-examples.sh) — logos disabled"
fi

SIGN_IDENTITY="${SIGN_IDENTITY:-$(security find-identity -v -p codesigning 2>/dev/null | grep -q '"KobeTools Dev"' && echo "KobeTools Dev" || echo -)}"
codesign --force --sign "$SIGN_IDENTITY" "$APP"
echo "Built $APP ($(du -sh "$APP" | cut -f1), signed: $SIGN_IDENTITY)"

if [[ "${INSTALL:-0}" == 1 ]]; then
  OLD_REQ="$(codesign -d -r- "$DEST" 2>/dev/null | sed -n 's/^#* *designated => //p' || true)"
  pkill -x BetterPalette 2>/dev/null || true
  mkdir -p "$(dirname "$DEST")"
  rm -rf "$DEST"
  ditto "$APP" "$DEST"
  NEW_REQ="$(codesign -d -r- "$DEST" 2>/dev/null | sed -n 's/^#* *designated => //p' || true)"
  if [[ -n "$OLD_REQ" && "$OLD_REQ" != "$NEW_REQ" ]]; then
    echo "Signature changed: resetting privacy grants for $APP_ID so macOS asks again."
    tccutil reset All "$APP_ID" >/dev/null 2>&1 || true
  fi
  open "$DEST"
  echo "Installed to $DEST"
fi
