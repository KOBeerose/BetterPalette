#!/usr/bin/env bash
# Build the site and deploy it to Cloudflare (static assets plus the download Worker, site/src/index.js).
#   bash scripts/deploy-site.sh            build + deploy
#   bash scripts/deploy-site.sh --dry-run  build + check, without uploading
#
# First time on a machine: sign in once with
#   bash scripts/deploy-site.sh login
# The address is printed at the end (betterpalette.<your-subdomain>.workers.dev). The builds themselves
# aren't part of the site: they go to the R2 bucket with scripts/publish-release.sh.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
source "$ROOT/scripts/lib-wrangler.sh"

case "${1:-}" in
  login) wrangler login; exit ;;
  --dry-run) bash "$ROOT/scripts/build-site.sh"; wrangler deploy --dry-run; exit ;;
esac
bash "$ROOT/scripts/build-site.sh"
wrangler deploy
