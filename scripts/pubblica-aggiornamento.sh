#!/usr/bin/env bash
# Pubblica un APK come aggiornamento: lo copia in docs/update e scrive latest.json.
# Uso: scripts/pubblica-aggiornamento.sh percorso/app.apk "Novità della versione"
set -euo pipefail
apk="$1"; notes="${2:-}"
root="$(cd "$(dirname "$0")/.." && pwd)"
csproj="$root/src/MioRicettario/MioRicettario.csproj"
version=$(grep -oP '(?<=<ApplicationDisplayVersion>)[^<]+' "$csproj")
build=$(grep -oP '(?<=<ApplicationVersion>)[^<]+' "$csproj")
mkdir -p "$root/docs/update"
cp "$apk" "$root/docs/update/MioRicettario.apk"
sha=$(sha256sum "$root/docs/update/MioRicettario.apk" | cut -d' ' -f1)
python3 - "$root/docs/update/latest.json" "$version" "$build" "$sha" "$notes" <<'PY'
import json, sys
path, version, build, sha, notes = sys.argv[1:]
json.dump({"version": version, "build": int(build),
           "apk": "https://gennaro-russo.github.io/MioRicettario/update/MioRicettario.apk",
           "sha256": sha, "notes": notes}, open(path, "w"), ensure_ascii=False, indent=2)
PY
echo "Pronto: versione $version (build $build). Ora: git add -f docs/update && git commit && git push"
