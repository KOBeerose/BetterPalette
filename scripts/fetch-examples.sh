#!/usr/bin/env bash
# Shallow-clone the reference projects in scripts/examples.txt into .examples/ (gitignored),
# and record the commit each one was read at in .examples/INDEX.md.
#   bash scripts/fetch-examples.sh          clone missing ones
#   bash scripts/fetch-examples.sh --update  also pull the ones already there
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEST="$ROOT/.examples"
UPDATE="${1:-}"
mkdir -p "$DEST"

index="$DEST/INDEX.md"
printf '# .examples (read-only references)\n\n| name | repo | commit | date | why |\n|---|---|---|---|---|\n' > "$index"

grep -v '^\s*#' "$ROOT/scripts/examples.txt" | grep -v '^\s*$' | while read -r name repo sparse why; do
  dir="$DEST/$name"
  if [[ ! -d "$dir/.git" ]]; then
    echo "cloning $repo"
    if [[ "$sparse" != "-" ]]; then
      git clone -q --depth 1 --filter=blob:none --sparse "https://github.com/$repo.git" "$dir"
      git -C "$dir" sparse-checkout set $(tr ',' ' ' <<<"$sparse")
    else
      git clone -q --depth 1 "https://github.com/$repo.git" "$dir"
    fi
  elif [[ "$UPDATE" == --update ]]; then
    echo "updating $name"
    git -C "$dir" pull -q --depth 1 --ff-only || echo "  (pull failed, kept old copy)"
  fi
  sha="$(git -C "$dir" rev-parse --short HEAD)"
  date="$(git -C "$dir" log -1 --format=%cs)"
  printf '| %s | [%s](https://github.com/%s) | `%s` | %s | %s |\n' "$name" "$repo" "$repo" "$sha" "$date" "$why" >> "$index"
done
echo "Done: $(ls "$DEST" | grep -vc INDEX.md) projects in .examples/ (see .examples/INDEX.md)"
