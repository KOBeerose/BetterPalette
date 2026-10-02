#!/usr/bin/env bash
# Build a Raycast extension from pinned source and install it for BetterPalette.
#
#   bash scripts/install-extension.sh <name> [--from <extensions-dir>]
#   (Settings → Extensions → Store also passes --commit <sha> --tree <sha> --store <url> for source it
#   downloaded itself: the extension's folder at the commit Raycast's store lists, blob hashes checked.)
#
# Source: <extensions-dir>/<name> (default: .examples/raycast-extensions/extensions, the sparse
# checkout of raycast/extensions pinned in .examples/INDEX.md). Never Raycast's prebuilt bundles.
#
# Steps:
#   1. Pinned toolchain: Node v22.23.1 from nodejs.org (sha256-verified), and esbuild from
#      scripts/esbuild-pin/package-lock.json. The user's own node/npm (fnm, brew) is never used.
#   2. Copy the source to a temp dir; `npm ci --ignore-scripts --no-audit --no-fund` from its lockfile.
#   3. esbuild each command (src/<cmd>.tsx|ts|jsx|js) to <cmd>.js, with @raycast/api and react external.
#      Raycast's native swift:/rust: imports stay external too (we don't build native code):
#      bp-overlay.js answers them, natively for the functions in ExtensionNative.swift, and with a
#      clear error for the rest, so only the commands that need them break.
#   4. Install package.json + <cmd>.js + assets/ into
#      ~/Library/Application Support/BetterPalette/extensions/<name>/ (storage.json is kept),
#      record source commit and bundle sha256s in extensions.lock.json, and print a capability
#      summary from a static scan of the source so you can review it before running anything.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
NAME=""
FROM="$ROOT/.examples/raycast-extensions/extensions"
COMMIT_ARG=""; TREE=""; STORE_URL=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --from) FROM="$2"; shift 2 ;;
    --commit) COMMIT_ARG="$2"; shift 2 ;;
    --tree) TREE="$2"; shift 2 ;;
    --store) STORE_URL="$2"; shift 2 ;;
    -h|--help) sed -n 2,19p "$0"; exit 0 ;;
    *) [[ -z "$NAME" ]] || { echo "unexpected argument: $1" >&2; exit 2; }; NAME="$1"; shift ;;
  esac
done
[[ -n "$NAME" ]] || { echo "usage: $0 <name> [--from <extensions-dir>]" >&2; exit 2; }
[[ "$NAME" =~ ^[A-Za-z0-9._-]+$ ]] || { echo "bad extension name: $NAME" >&2; exit 2; }
SRC="$(cd "$FROM/$NAME" 2>/dev/null && pwd)" || { echo "no extension at $FROM/$NAME" >&2; exit 1; }
[[ -f "$SRC/package.json" ]] || { echo "$SRC needs a package.json" >&2; exit 1; }

# Managed settings (docs/manual/reference/managed-settings.md): a configuration profile can turn extensions
# off or allow only some. Same rules as the app: forced values from /Library/Managed Preferences, and
# BP_MANAGED_JSON only with BP_HOME set (the profile wins key by key).
MANAGED_BLOCK="$(python3 - "$NAME" <<'PY'
import json, os, plistlib, sys
name, values = sys.argv[1], {}
if os.environ.get("BP_HOME") and os.environ.get("BP_MANAGED_JSON"):
    try: values.update(json.load(open(os.environ["BP_MANAGED_JSON"])))
    except Exception: pass
user = os.environ.get("USER", "")
for path in ["/Library/Managed Preferences/dev.kobetools.betterpalette.plist", f"/Library/Managed Preferences/{user}/dev.kobetools.betterpalette.plist"]:
    try: values.update(plistlib.load(open(path, "rb")))
    except Exception: pass
allow = values.get("ExtensionAllowList")
if isinstance(allow, str): allow = [a.strip() for a in allow.split(",") if a.strip()]
if values.get("ExtensionsEnabled") is False: print("Raycast extensions are turned off by your organization.")
elif isinstance(allow, list) and name.lower() not in [str(a).lower() for a in allow]:
    print(f"Your organization doesn't allow the “{name}” extension. Ask IT to add it to the allow-list.")
PY
)"
[[ -z "$MANAGED_BLOCK" ]] || { echo "$MANAGED_BLOCK" >&2; exit 3; }

SUPPORT="${BP_HOME:-$HOME/Library/Application Support/BetterPalette}"
EXT_ROOT="$SUPPORT/extensions"
NODE_VERSION="v22.23.1"
NODE_SHA256="ef28d8fab2c0e4314522d4bb1b7173270aa3937e93b92cb7de79c112ac1fa953" # as pinned in vicinae CMakeLists.txt:235
# BP_TOOLCHAIN: where the pinned Node and esbuild live (tests point it at the real ones, read-only).
TOOLS="${BP_TOOLCHAIN:-$SUPPORT}"
NODE_DIR="$TOOLS/runtime/node-$NODE_VERSION"
NODE="$NODE_DIR/node"
NPM_CLI="$NODE_DIR/npm/bin/npm-cli.js"
ESBUILD_VERSION="$(python3 -c 'import json,sys;print(json.load(open(sys.argv[1]))["dependencies"]["esbuild"])' "$ROOT/scripts/esbuild-pin/package.json")"
ESBUILD_DIR="$TOOLS/tools/esbuild-$ESBUILD_VERSION"
ESBUILD="$ESBUILD_DIR/node_modules/@esbuild/darwin-arm64/bin/esbuild"
[[ "$(uname -m)" == arm64 ]] || { echo "only Apple silicon is supported (pinned darwin-arm64 runtime)" >&2; exit 1; }

WORK="$(mktemp -d "${TMPDIR:-/tmp}/bp-ext-$NAME.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT

# Tools run with a scrubbed environment: no tokens, no user PATH. npm still reads ~/.npmrc via HOME
# (registry mirror); the lockfile's integrity hashes pin the bytes either way.
scrubbed() { env -i HOME="$HOME" PATH="$NODE_DIR/bin:/usr/bin:/bin" LANG="${LANG:-en_US.UTF-8}" TMPDIR="${TMPDIR:-/tmp}" "$@"; }

echo "==> toolchain"
if [[ ! -x "$NODE" || ! -f "$NPM_CLI" ]]; then
  echo "  downloading node $NODE_VERSION (darwin-arm64)"
  curl -fsSL --proto '=https' -o "$WORK/node.tar.gz" "https://nodejs.org/dist/$NODE_VERSION/node-$NODE_VERSION-darwin-arm64.tar.gz"
  GOT="$(shasum -a 256 "$WORK/node.tar.gz" | cut -d' ' -f1)"
  [[ "$GOT" == "$NODE_SHA256" ]] || { echo "node sha256 mismatch: $GOT" >&2; exit 1; }
  tar -xzf "$WORK/node.tar.gz" -C "$WORK" "node-$NODE_VERSION-darwin-arm64/bin/node" "node-$NODE_VERSION-darwin-arm64/lib/node_modules/npm"
  mkdir -p "$NODE_DIR/bin"
  rm -rf "$NODE_DIR/npm"
  mv "$WORK/node-$NODE_VERSION-darwin-arm64/lib/node_modules/npm" "$NODE_DIR/npm"
  install -m 755 "$WORK/node-$NODE_VERSION-darwin-arm64/bin/node" "$NODE"
fi
# npm spawns `node` by name; give it the pinned one.
mkdir -p "$NODE_DIR/bin" && ln -sf "../node" "$NODE_DIR/bin/node"
echo "  node $("$NODE" --version), npm $(scrubbed "$NODE" "$NPM_CLI" --version)"
if [[ ! -x "$ESBUILD" ]] || ! cmp -s "$ROOT/scripts/esbuild-pin/package-lock.json" "$ESBUILD_DIR/package-lock.json"; then
  echo "  installing esbuild $ESBUILD_VERSION (npm ci --ignore-scripts)"
  rm -rf "$ESBUILD_DIR" && mkdir -p "$ESBUILD_DIR"
  cp "$ROOT/scripts/esbuild-pin/package.json" "$ROOT/scripts/esbuild-pin/package-lock.json" "$ESBUILD_DIR/"
  (cd "$ESBUILD_DIR" && scrubbed "$NODE" "$NPM_CLI" ci --ignore-scripts --no-audit --no-fund --loglevel=error >/dev/null)
fi
echo "  esbuild $("$ESBUILD" --version)"

echo "==> source $SRC"
COMMIT="none"; DIRTY="false"; REPO_REL=""; FROM_GIT=0
if git -C "$SRC" rev-parse --git-dir >/dev/null 2>&1; then
  FROM_GIT=1
  G() { git -C "$SRC" -c maintenance.auto=false -c gc.auto=0 "$@"; }
  COMMIT="$(G rev-parse HEAD)"
  REPO_REL="$(G rev-parse --show-prefix)"
  G diff --quiet HEAD -- . 2>/dev/null || DIRTY="true"
  [[ -n "$TREE" ]] || TREE="$(G rev-parse "HEAD:./" 2>/dev/null || true)"
  echo "  commit $COMMIT$([[ $DIRTY == true ]] && echo ' (local changes!)')"
elif [[ -n "$COMMIT_ARG" ]]; then
  [[ "$COMMIT_ARG" =~ ^[0-9a-f]{40}$ ]] || { echo "bad commit: $COMMIT_ARG" >&2; exit 2; }
  COMMIT="$COMMIT_ARG"; REPO_REL="extensions/$NAME/"
  echo "  commit $COMMIT (downloaded by the Store)"
fi
mkdir -p "$WORK/src"
rsync -a --exclude node_modules --exclude .git --exclude dist "$SRC/" "$WORK/src/"
# Sparse checkouts leave most files out of the worktree (package-lock.json, assets/, data files):
# read every missing file of the extension from the pinned commit instead. Store screenshots
# (metadata/, media/) are skipped. Worktree files win, so local edits in a fork still apply.
if [[ "$FROM_GIT" == 1 ]]; then
  MISSING="$WORK/missing.txt"
  G ls-tree -r HEAD -- . | while IFS=$'\t' read -r meta path; do
    read -r _ type blob <<< "$meta"
    [[ "$type" == blob ]] || continue
    case "$path" in metadata/*|media/*|node_modules/*|.github/*) continue ;; esac
    [[ -e "$WORK/src/$path" ]] || printf '%s\t%s\n' "$blob" "$path"
  done > "$MISSING"
  if [[ -s "$MISSING" ]]; then
    echo "  $(wc -l < "$MISSING" | tr -d ' ') file(s) not checked out: reading them from $COMMIT"
    # Blobless clone: fetch the missing blobs in one round trip (best effort; cat-file fetches lazily otherwise).
    cut -f1 "$MISSING" | xargs git -C "$SRC" -c maintenance.auto=false -c gc.auto=0 -c fetch.negotiationAlgorithm=noop fetch -q --no-tags --no-write-fetch-head \
      --recurse-submodules=no --filter=blob:none origin 2>/dev/null || true
    while IFS=$'\t' read -r blob path; do
      mkdir -p "$WORK/src/$(dirname "$path")"
      G cat-file blob "$blob" > "$WORK/src/$path"
    done < "$MISSING"
  fi
fi
[[ -f "$WORK/src/package-lock.json" ]] || { echo "no package-lock.json for $NAME (in the worktree or the commit)" >&2; exit 1; }

echo "==> npm ci"
(cd "$WORK/src" && scrubbed "$NODE" "$NPM_CLI" ci --ignore-scripts --no-audit --no-fund --loglevel=error >/dev/null)

echo "==> build"
mkdir -p "$WORK/out"
cp "$WORK/src/package.json" "$WORK/out/package.json"
COMMANDS="$(python3 -c '
import json, sys
for c in json.load(open(sys.argv[1])).get("commands", []):
    print(c["name"], c.get("mode", "view"))' "$WORK/src/package.json")"
BUILT=()
while read -r cmd mode; do
  [[ -n "$cmd" ]] || continue
  entry=""
  for ext in tsx ts jsx js; do [[ -f "$WORK/src/src/$cmd.$ext" ]] && { entry="src/$cmd.$ext"; break; }; done
  [[ -n "$entry" ]] || { echo "  $cmd: no src/$cmd.* — skipped"; continue; }
  (cd "$WORK/src" && scrubbed "$ESBUILD" "$entry" --bundle --platform=node --format=cjs --target=node22 --jsx=automatic \
     --external:@raycast/api --external:react --external:react/jsx-runtime --external:react-reconciler \
     --external:'swift:*' --external:'rust:*' \
     --log-level=warning --outfile="$WORK/out/$cmd.js")
  # Raycast's native modules (`import("swift:…")`) can't load in Node: route them to BetterPalette's
  # overlay, which answers the ones it implements natively and explains the rest. (Static imports
  # become require("swift:…"), which the overlay's require hook answers the same way.)
  perl -pi -e 's/\bimport\("((?:swift|rust):[^"]*)"\)/globalThis.__bpNative("$1")/g' "$WORK/out/$cmd.js"
  echo "  $cmd ($mode) → $cmd.js $(du -h "$WORK/out/$cmd.js" | cut -f1)"
  BUILT+=("$cmd")
done <<< "$COMMANDS"
[[ ${#BUILT[@]} -gt 0 ]] || { echo "nothing built" >&2; exit 1; }
[[ -d "$WORK/src/assets" ]] && cp -R "$WORK/src/assets" "$WORK/out/assets"

echo "==> install"
DEST="$EXT_ROOT/$NAME"
mkdir -p "$EXT_ROOT"
# The extension's own data stays (OAuth tokens too); only build output is replaced.
for keep in storage.json state.json preferences.json oauth.json; do [[ -f "$DEST/$keep" ]] && cp -p "$DEST/$keep" "$WORK/out/$keep"; done
rm -rf "$DEST.new" && mv "$WORK/out" "$DEST.new"
rm -rf "$DEST" && mv "$DEST.new" "$DEST"
echo "  $DEST"

# Capability scan (scripts/extension-scan.py, shared with the in-app Store) + lock file.
python3 - "$WORK/src" "$DEST" "$EXT_ROOT/extensions.lock.json" "$NAME" "$COMMIT" "$DIRTY" "$REPO_REL" "$NODE_VERSION" "$ESBUILD_VERSION" "$TREE" "$STORE_URL" "$ROOT/scripts" "${BUILT[@]}" <<'PY'
import datetime, hashlib, importlib.util, json, os, re, sys
src, dest, lock_path, name, commit, dirty, repo_rel, node_v, esbuild_v, tree, store_url, scripts, *built = sys.argv[1:]
spec = importlib.util.spec_from_file_location("extension_scan", os.path.join(scripts, "extension-scan.py"))
scanner = importlib.util.module_from_spec(spec)
spec.loader.exec_module(scanner)

summary = scanner.print_summary(src)
caps = [c["key"] for c in summary["capabilities"]]
# Raycast's hosted OAuth proxies (@raycast/utils' OAuthService.github/linear/slack/…) are refused at run
# time: those extensions need a personal access token in their preferences instead.
proxied = []
if "oauth" in caps:
    for c in built:
        if re.search(r"""\.oauth\.raycast\.com""", open(os.path.join(dest, f"{c}.js"), encoding="utf-8", errors="replace").read()):
            proxied.append(c)
if proxied:
    print(f"  !! signs in through Raycast's OAuth proxy (*.oauth.raycast.com) in {', '.join(proxied)}: BetterPalette refuses it; set a personal access token in Configure Extension")

try:
    lock = json.load(open(lock_path))
except Exception:
    lock = {}
lock.setdefault("extensions", {})
source = {"repo_path": repo_rel.rstrip("/") or src, "commit": commit, "local_changes": dirty == "true"}
if tree:
    source["tree"] = tree  # git tree id of the extension's folder: same id, same source (update checks)
if store_url:
    source["store"] = store_url
pkg = json.load(open(os.path.join(src, "package.json")))
lock["extensions"][name] = {
    "title": pkg.get("title", name),
    "source": source,
    "installed_at": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
    "toolchain": {"node": node_v, "esbuild": esbuild_v},
    "bundles": {f"{c}.js": hashlib.sha256(open(os.path.join(dest, f"{c}.js"), "rb").read()).hexdigest() for c in built},
    "package_lock_sha256": hashlib.sha256(open(os.path.join(src, "package-lock.json"), "rb").read()).hexdigest(),
    "capabilities": caps,
    "dependencies": summary["dependencies"],
}
tmp = lock_path + ".tmp"
json.dump(lock, open(tmp, "w"), indent=2, sort_keys=True)
os.replace(tmp, lock_path)
print(f"\nRecorded in {lock_path}")
PY
