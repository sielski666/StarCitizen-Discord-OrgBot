#!/usr/bin/env bash
# Builds a ready-to-run bot folder:
#   publish/OrgBot(.exe)           the core bot
#   publish/modules/<Module>/      one folder per add-on (delete a folder to remove that add-on)
set -euo pipefail
cd "$(dirname "$0")"

OUT="${1:-publish}"
RUNTIME_ARGS=()
if [[ -n "${RID:-}" ]]; then RUNTIME_ARGS=(-r "$RID" --self-contained false); fi

rm -rf "$OUT"
dotnet publish src/OrgBot.Core -c Release -o "$OUT" "${RUNTIME_ARGS[@]}"
for project in modules/*/*.csproj; do
  name="$(basename "$project" .csproj)"
  dotnet publish "$project" -c Release -o "$OUT/modules/$name" "${RUNTIME_ARGS[@]}"
done
echo "Bot published to $OUT. Configure $OUT/appsettings.json (or ORGBOT_* environment variables), then run it from that folder."
