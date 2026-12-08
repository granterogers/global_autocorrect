#!/usr/bin/env bash
# D235: builds one language pack per language on offer (src/GlobalAutocorrect.Core/Text/LanguageCatalogue.cs), as
# .github/workflows/languages.yml publishes them. Each pack is a zip of:
#   pack.dic, pack.aff  the Hunspell dictionary, unmodified, from its npm package (wooorm/dictionaries)
#   freq.txt            word frequencies: Leipzig corpus words valid in that dictionary, top 80,000 (DataGen freq)
#   LICENSE.txt         the dictionary's licence and source, and the corpus's CC BY 4.0 attribution
#   pack.json           what it was built from
# plus languages.json listing each zip's size and SHA-256, which the app checks before unpacking.
# Usage: scripts/language-packs.sh <out dir> [codes...]   (no codes: every language but Spanish, which ships with the app)
set -euo pipefail

OUT=$(realpath -m "${1:?usage: language-packs.sh <out dir> [codes...]}")
shift
ONLY=" $* "
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$OUT"

REPO=$(cd "$(dirname "$0")/.." && pwd)
dotnet build "$REPO/tools/GlobalAutocorrect.DataGen" -c Release -v q --nologo >/dev/null
DG=(dotnet "$REPO/tools/GlobalAutocorrect.DataGen/bin/Release/net10.0/GlobalAutocorrect.DataGen.dll")

"${DG[@]}" languages > "$WORK/catalogue.txt"
while read -r code npm corpus; do
  [ "$code" = es ] && continue
  if [ "$ONLY" != "  " ] && [[ "$ONLY" != *" $code "* ]]; then continue; fi
  echo "== $code: $npm, $corpus"
  d="$WORK/$code"
  mkdir -p "$d/pack"
  (cd "$d" && npm pack "$npm" --silent >/dev/null && tar xzf ./*.tgz)
  curl -fsSL --retry 4 "https://downloads.wortschatz-leipzig.de/corpora/$corpus.tar.gz" | tar xz -C "$d" --wildcards '*-words.txt'
  words=$(find "$d" -name '*-words.txt' | head -1)
  cp "$d/package/index.dic" "$d/pack/pack.dic"
  cp "$d/package/index.aff" "$d/pack/pack.aff"
  "${DG[@]}" freq --words "$words" --dic "$d/pack/pack.dic" --aff "$d/pack/pack.aff" --out "$d/pack/freq.txt"
  licence=$(find "$d/package" -maxdepth 1 -iname 'licen[sc]e*' | head -1)
  {
    echo "Language pack \"$code\" for Global Autocorrect (D235)."
    echo
    echo "pack.dic and pack.aff: the Hunspell dictionary from the npm package $npm"
    echo "(https://www.npmjs.com/package/${npm%@*}, from https://github.com/wooorm/dictionaries), unmodified,"
    echo "under its own licence, below. Its source is available from those projects."
    echo
    echo "freq.txt: derived from word data of the Leipzig Corpora Collection, corpus $corpus, licensed under"
    echo "Creative Commons Attribution 4.0 International (CC BY 4.0, https://creativecommons.org/licenses/by/4.0/)."
    echo "Filtered to words valid in the dictionary above, aggregated by lower-case form and truncated. Citation:"
    echo "D. Goldhahn, T. Eckart and U. Quasthoff (2012): Building Large Monolingual Dictionaries at the Leipzig"
    echo "Corpora Collection: From 100 to 200 Languages. In: Proceedings of LREC 2012."
    echo
    echo "---- Dictionary licence ----"
    [ -n "$licence" ] && cat "$licence"
  } > "$d/pack/LICENSE.txt"
  printf '{ "code": "%s", "dictionary": "%s", "corpus": "%s" }\n' "$code" "$npm" "$corpus" > "$d/pack/pack.json"
  rm -f "$OUT/$code.zip"
  (cd "$d/pack" && zip -q -X -9 "$OUT/$code.zip" pack.dic pack.aff freq.txt LICENSE.txt pack.json)
  rm -rf "$d"
done < "$WORK/catalogue.txt"

python3 - "$OUT" <<'PY'
import hashlib, json, os, sys
out = sys.argv[1]
packs = []
for f in sorted(os.listdir(out)):
    if f.endswith(".zip"):
        b = open(os.path.join(out, f), "rb").read()
        packs.append({"code": f[:-4], "file": f, "bytes": len(b), "sha256": hashlib.sha256(b).hexdigest().upper()})
json.dump({"packs": packs}, open(os.path.join(out, "languages.json"), "w"), indent=1)
print(f"{len(packs)} packs, {sum(p['bytes'] for p in packs) / 1e6:.1f} MB")
PY
