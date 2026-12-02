#!/usr/bin/env bash
# Shallow-clone the reference projects in scripts/examples.txt into .examples/ (gitignored),
# and record the commit each one was read at in .examples/INDEX.md.
#   bash scripts/fetch-examples.sh          clone missing ones
#   bash scripts/fetch-examples.sh --update  also pull the ones already there
#   bash scripts/fetch-examples.sh simple-icons   only the ones named (a build from source needs only
#                                                 simple-icons, for Brand Icons; kagi-bangs to refresh shared/bangs.json)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEST="$ROOT/.examples"
UPDATE=""
ONLY=()
for arg in "$@"; do
  if [[ "$arg" == --update ]]; then UPDATE=--update; else ONLY+=("$arg"); fi
done
mkdir -p "$DEST"

index="$DEST/INDEX.md"
# Fetching a few by name leaves the full index as it was.
[[ ${#ONLY[@]} -gt 0 ]] && index=/dev/null
printf '# .examples (read-only references)\n\n| name | repo | commit | date | why |\n|---|---|---|---|---|\n' > "$index"

grep -v '^\s*#' "$ROOT/scripts/examples.txt" | grep -v '^\s*$' | while read -r name repo sparse why; do
  if [[ ${#ONLY[@]} -gt 0 && ! " ${ONLY[*]} " =~ " $name " ]]; then continue; fi
  dir="$DEST/$name"
  if [[ ! -d "$dir/.git" ]]; then
    echo "cloning $repo"
    if [[ "$sparse" != "-" ]]; then
      git clone -q --depth 1 --filter=blob:none --sparse "https://github.com/$repo.git" "$dir"
      git -C "$dir" sparse-checkout set $(tr ',' ' ' <<<"$sparse")
    else
      git clone -q --depth 1 --no-checkout "https://github.com/$repo.git" "$dir"
      # Windows can't create names with * ? : < > | " (Quicksilver has Resources/wildcard.*): leave those out.
      bad="$(git -C "$dir" ls-tree -r --name-only HEAD | grep -E '[*?:<>|"]' || true)"
      if [[ -n "$bad" ]]; then
        echo "  skipping paths Windows can't hold: $(tr '\n' ' ' <<<"$bad")"
        { echo '/*'; sed -e 's/[*?]/\\&/g' -e 's|^|!/|' <<<"$bad"; } | git -C "$dir" sparse-checkout set --no-cone --stdin
      fi
      # protectNTFS off only lets the index hold those names; sparse-checkout keeps them off disk.
      git -C "$dir" -c core.protectNTFS=false checkout -q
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
