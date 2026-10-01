#!/usr/bin/env bash
# Cut a release: full test suite, bump VERSION, commit + tag, install the tested build.
#   bash scripts/release.sh [patch|minor|major]   (default patch)
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
[[ -z "$(git status --porcelain -- . ':!build*')" ]] || { echo "Commit or stash your changes first." >&2; exit 1; }

old="$(cat VERSION)"
IFS=. read -r major minor patch <<<"$old"
case "${1:-patch}" in
  major) major=$((major + 1)); minor=0; patch=0 ;;
  minor) minor=$((minor + 1)); patch=0 ;;
  *) patch=$((patch + 1)) ;;
esac
new="$major.$minor.$patch"

echo "==> tests ($old → $new)"
bash scripts/test.sh

echo "$new" > VERSION
git add VERSION
git commit -q -m "release $new"
git tag "v$new"
git push -q && git push -q --tags
INSTALL=1 bash scripts/build-macos.sh
echo "Released v$new."
