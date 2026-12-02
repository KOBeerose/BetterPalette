#!/usr/bin/env bash
# Keep this checkout's local-only files in step across machines without committing them.
#   bash scripts/local-sync.sh sync   clone missing reference repos, pull .local/ from the bucket, push it back
#   bash scripts/local-sync.sh pull   the same, without the push
#   bash scripts/local-sync.sh push   upload new/changed .local/ files to the bucket
# Nothing is ever deleted on either side. The Claude Code hooks in .claude/settings.json run
# `sync` on session start and `push` on session end, in the background; output then goes to
# .git/local-sync-<mode>.log.
#
# The bucket is a Cloudflare R2 bucket reached with the aws CLI. Credentials live outside the
# repo in ~/.config/devdata/r2.env (chmod 600):
#   AWS_ACCESS_KEY_ID=...       R2 API token with Object Read & Write on this bucket only
#   AWS_SECRET_ACCESS_KEY=...
#   DEVDATA_ENDPOINT=https://<account-id>.r2.cloudflarestorage.com
#   DEVDATA_BUCKET=devdata
# Without that file (or the aws CLI) the bucket step is skipped, so a fresh clone still works.
# Same script in BetterPalette and DualWhisper; keep the two in step.
set -u
mode="${1:-}"
case "$mode" in sync|pull|push) ;; *) echo "usage: $0 sync|pull|push" >&2; exit 2 ;; esac

cd "$(dirname "$0")/.." || exit 1
gitdir="$(git rev-parse --path-format=absolute --git-dir)" || exit 1
common="$(git rev-parse --path-format=absolute --git-common-dir)"
# Agent worktrees share the main checkout's references and .local/; don't clone or sync per worktree.
[ "$gitdir" = "$common" ] || exit 0
root="$(pwd)"
[ -t 1 ] || exec >"$common/local-sync-$mode.log" 2>&1

# One run at a time per checkout (several sessions can start together); a lock older than an
# hour is from a killed run.
lock="$common/local-sync.lock"
find "$lock" -maxdepth 0 -mmin +60 -exec rmdir {} \; 2>/dev/null
mkdir "$lock" 2>/dev/null || { echo "another local-sync is running"; exit 0; }
trap 'rmdir "$lock"' EXIT

if [ "$mode" != push ]; then
  for s in clone-references.sh fetch-examples.sh; do
    [ -f "scripts/$s" ] && bash "scripts/$s"
  done
fi

env_file="${DEVDATA_ENV:-$HOME/.config/devdata/r2.env}"
if [ ! -f "$env_file" ] || ! command -v aws >/dev/null; then
  echo "bucket sync skipped: needs $env_file and the aws CLI"
  exit 0
fi
# Keep the work AWS setup (profiles, SSO, session tokens) out of it, and it out of R2.
unset AWS_PROFILE AWS_DEFAULT_PROFILE AWS_SESSION_TOKEN
export AWS_CONFIG_FILE="$HOME/.config/devdata/none" AWS_SHARED_CREDENTIALS_FILE="$HOME/.config/devdata/none"
set -a; . "$env_file"; set +a
[ -n "${AWS_ACCESS_KEY_ID:-}" ] || { echo "bucket sync skipped: no keys in $env_file yet"; exit 0; }
export AWS_DEFAULT_REGION=auto AWS_REQUEST_CHECKSUM_CALCULATION=when_required AWS_RESPONSE_CHECKSUM_VALIDATION=when_required

url="$(git remote get-url origin 2>/dev/null)"
remote="s3://$DEVDATA_BUCKET/$(basename "${url:-$root}" .git)/.local"
opts=(--endpoint-url "$DEVDATA_ENDPOINT" --only-show-errors --exclude '*.DS_Store')
mkdir -p .local
if [ "$mode" != push ]; then aws s3 sync "$remote" .local "${opts[@]}" && echo "pulled $remote"; fi
if [ "$mode" != pull ]; then aws s3 sync .local "$remote" "${opts[@]}" && echo "pushed $remote"; fi
