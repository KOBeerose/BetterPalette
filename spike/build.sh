#!/usr/bin/env bash
# Build the spike: Rust core (static lib) + AppKit shell, bundled as LauncherSpike.app.
#   bash spike/build.sh            build
#   bash spike/build.sh bench      build, run the benchmark, print the report
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$ROOT/build"
APP="$OUT/LauncherSpike.app"

cargo build --release --manifest-path "$ROOT/core/Cargo.toml" --quiet
mkdir -p "$APP/Contents/MacOS"
swiftc -O -swift-version 5 \
  -import-objc-header "$ROOT/macos/lc_core.h" \
  "$ROOT/macos/main.swift" \
  -L "$ROOT/core/target/release" -llc_core \
  -framework AppKit -framework Carbon -framework QuartzCore \
  -o "$APP/Contents/MacOS/LauncherSpike"

cat > "$APP/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>dev.kobetools.launcherspike</string>
  <key>CFBundleName</key><string>LauncherSpike</string>
  <key>CFBundleExecutable</key><string>LauncherSpike</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.0.1</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
</dict></plist>
EOF

SIGN_IDENTITY="${SIGN_IDENTITY:-$(security find-identity -v -p codesigning 2>/dev/null | grep -q '"KobeTools Dev"' && echo "KobeTools Dev" || echo -)}"
codesign --force --sign "$SIGN_IDENTITY" "$APP" 2>/dev/null
echo "Built $APP ($(du -sh "$APP" | cut -f1), signed: $SIGN_IDENTITY)"

if [[ "${1:-}" == bench ]]; then
  REPORT="$OUT/bench.json"
  rm -f "$REPORT"
  pkill -x LauncherSpike 2>/dev/null || true
  LC_BENCH_EXIT=1 "$APP/Contents/MacOS/LauncherSpike" --bench "$REPORT" &
  for _ in $(seq 1 60); do [[ -s "$REPORT" ]] && break; sleep 0.5; done
  cat "$REPORT"
fi
