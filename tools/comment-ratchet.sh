#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
baseline="$root/comments.baseline"
mode="${1:-tighten}"

case "$mode" in
  tighten|init) ;;
  *) echo "usage: $0 [tighten|init]" >&2; exit 2 ;;
esac

log="$(mktemp)"
counts="$(mktemp)"
trap 'rm -f "$log" "$counts"' EXIT

dotnet build "$root/Snow.sln" --no-incremental -v q -p:TreatWarningsAsErrors=false -clp:NoSummary >"$log" 2>&1 || true

if [ "$mode" = init ]; then
  sed -nE 's/.*SNOW0001: .*\(([^ ]+) has ([0-9]+), comments\.baseline allows [0-9]+\).*/\1\t\2/p' "$log" >>"$counts"
fi
sed -nE 's/.*SNOW0002: ([^ ]+) has ([0-9]+) comments but.*/\1\t\2/p' "$log" >>"$counts"

touch "$baseline"
awk -F'\t' -v root="$root" '
  NR == FNR { if (NF == 2) allowed[$1] = $2; next }
  { allowed[$1] = $2 }
  END {
    for (file in allowed) {
      path = root "/" file
      if (allowed[file] > 0 && system("test -f \"" path "\"") == 0) printf "%s\t%d\n", file, allowed[file]
    }
  }
' "$baseline" "$counts" | LC_ALL=C sort >"$baseline.new"
mv "$baseline.new" "$baseline"

total="$(awk -F'\t' '{ s += $2 } END { print s + 0 }' "$baseline")"
files="$(wc -l <"$baseline" | tr -d ' ')"
echo "comments.baseline: $total comments allowed in $files files"
