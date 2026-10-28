#!/usr/bin/env bash
# Build the site and deploy it to Cloudflare (Workers static assets, no Worker code).
#   bash scripts/deploy-site.sh            build + deploy
#   bash scripts/deploy-site.sh --dry-run  build + check, without uploading
#
# First time on a machine: sign in once with
#   bash scripts/deploy-site.sh login
# The address is printed at the end (betterpalette.<your-subdomain>.workers.dev).
#
# wrangler is pinned in site/package-lock.json and installed with --ignore-scripts.
# It needs Node 22 or later; if the node on PATH is older, the Node that the
# extension installer pins (BetterPalette's runtime folder) is used instead.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SITE="$ROOT/site"

node_major() { "$1" -p 'process.versions.node.split(".")[0]' 2>/dev/null || echo 0; }
NODE=node
if [[ $(node_major node) -lt 22 ]]; then
  for n in "${LOCALAPPDATA:-}/BetterPalette/runtime/node-v22.23.1/node.exe" \
           "$HOME/Library/Application Support/BetterPalette/runtime/bin/node"; do
    if [[ -x "$n" && $(node_major "$n") -ge 22 ]]; then NODE="$n"; break; fi
  done
fi
[[ $(node_major "$NODE") -ge 22 ]] || { echo "deploy-site: wrangler needs Node 22 or later" >&2; exit 1; }
NPM_CLI="$(dirname "$("$NODE" -p 'process.execPath')")/node_modules/npm/bin/npm-cli.js"
npm_() { if [[ -f "$NPM_CLI" ]]; then "$NODE" "$NPM_CLI" "$@"; else npm "$@"; fi; }

if [[ ! -x "$SITE/node_modules/.bin/wrangler" && ! -f "$SITE/node_modules/wrangler/bin/wrangler.js" ]]; then
  (cd "$SITE" && npm_ ci --ignore-scripts --no-audit --no-fund)
fi
# No usage telemetry from wrangler either.
export WRANGLER_SEND_METRICS=false
wrangler() { (cd "$SITE" && "$NODE" node_modules/wrangler/bin/wrangler.js "$@"); }

case "${1:-}" in
  login) wrangler login; exit ;;
  --dry-run) bash "$ROOT/scripts/build-site.sh"; wrangler deploy --dry-run; exit ;;
esac
bash "$ROOT/scripts/build-site.sh"
wrangler deploy
