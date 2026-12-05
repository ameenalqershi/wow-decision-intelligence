#!/usr/bin/env bash
set -euo pipefail
root=$(git rev-parse --show-toplevel)
cd "$root"
old=research/IndustrialProductIntegration/external-lp-holdout
out="$1"
mkdir "$out"
out=$(realpath "$out")
verifier=research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll
proposal=research/IndustrialGeneralMath/proposal/bin/Release/net10.0/Proposal.dll
base=https://raw.githubusercontent.com/coin-or-tools/Data-Netlib/f1cc423067407d55d579c9c35fb01edf860dbc24
stage(){
  local dest="$1"; shift; local rc=0
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$dest.resources" timeout 45s "$@" > "$dest.stdout" 2> "$dest.stderr" || rc=$?
  echo "$rc" > "$dest.exit"
}
printf 'NAME BAD unexpected\n' > "$out/bad.mps"
stage "$out/bad.identity" dotnet "$verifier" --identity "$out/bad.mps"
stage "$out/bad.proposal" dotnet "$proposal" "$out/bad.mps" --repair
[[ $(cat "$out/bad.identity.exit") == 2 && $(cat "$out/bad.proposal.exit") == 2 && ! -s "$out/bad.identity.stdout" && ! -s "$out/bad.proposal.stdout" ]]
failed=0
total=0
while IFS=$'\t' read -r split id hash ref; do
  total=$((total+1))
  input="$out/$id.mps.gz"
  dest="$out/$id"
  curl -fsSL --max-time 30 "$base/$id.mps.gz" -o "$input"
  echo "$hash  $input" | sha256sum -c -
  stage "$dest.identity" dotnet "$verifier" --identity "$input"
  source=""; semantic=""
  read -r source semantic < "$dest.identity.stdout" || true
  stage "$dest.proposal" dotnet "$proposal" "$input" --repair
  stage "$dest.verify" dotnet "$verifier" --verify "$input" "$source" "$semantic" "$dest.proposal.stdout"
  stage "$dest.reference" dotnet run "$old/Check.cs" -- "$dest.verify.stdout" "$ref"
  pass=false
  if [[ $(cat "$dest.identity.exit") == 0 && $(cat "$dest.proposal.exit") == 0 && $(cat "$dest.verify.exit") == 0 && $(cat "$dest.reference.exit") == 0 && "$(echo "$source" | tr '[:upper:]' '[:lower:]')" == "$hash" ]]; then pass=true; else failed=$((failed+1)); fi
  status=$(jq -r '.status // empty' "$dest.verify.stdout" 2>/dev/null || true)
  jq -nc --arg id "$id" --arg status "$status" --argjson pass "$pass" '{id:$id,status:$status,pass:$pass}' | tee -a "$out/results.jsonl"
  cat "$dest.proposal.stderr" "$dest.proposal.resources" "$dest.verify.resources"
done < "$old/manifest.tsv"
jq -n --argjson total "$total" --argjson failed "$failed" '{total:$total,passed:($total-$failed),failed:$failed}'
[[ "$total" == 13 && "$failed" == 0 ]]
