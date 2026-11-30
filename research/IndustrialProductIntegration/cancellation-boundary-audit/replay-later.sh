#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$p/../../.." && pwd)
cd "$root"
base=research/IndustrialProductIntegration
out="$1"; mkdir "$out"; out=$(cd "$out" && pwd)
cli="$root/apps/Cli/bin/Release/net10.0/wowdi.dll"
math="$root/research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll"
: > "$out/results.jsonl"
run(){
 local family="$1" id="$2" src="$3" proof="$4" expected="$5" mode="$6" expect_rc="$7"
 local dest="$out/$family-$id" rc=0 pass=false raw
 raw=$(sha256sum "$src"|cut -d' ' -f1)
 if [[ "$mode" == mps ]]; then
  local identity semantic
  read -r identity semantic < <(dotnet "$math" --identity "$src")
  [[ "${identity,,}" == "$raw" ]]
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$dest.resources" timeout 30s dotnet "$math" --verify "$src" "$identity" "$semantic" "$proof" > "$dest.stdout" 2> "$dest.stderr" || rc=$?
  jq -S . "$expected" > "$dest.expected.json"
  jq -S . "$dest.stdout" > "$dest.actual.json" 2>/dev/null || true
 else
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$dest.resources" timeout 30s dotnet "$cli" study verify "$src" --evidence "$proof" --format json > "$dest.stdout" 2> "$dest.stderr" || rc=$?
  jq -S '.payload.fields|{status,details:(.details|fromjson)}' "$expected" > "$dest.expected.json"
  jq -S '.payload.fields|{status,details:(.details|fromjson)}' "$dest.stdout" > "$dest.actual.json" 2>/dev/null || true
 fi
 if [[ "$rc" == "$expect_rc" && -s "$dest.actual.json" ]] && cmp -s "$dest.expected.json" "$dest.actual.json"; then pass=true; fi
 jq -nc --arg family "$family" --arg id "$id" --arg src "$raw" --arg proof "$(sha256sum "$proof"|cut -d' ' -f1)" --argjson rc "$rc" --argjson pass "$pass" '{family:$family,id:$id,sourceSha256:$src,proofSha256:$proof,exit:$rc,pass:$pass}' | tee -a "$out/results.jsonl"
}
for v in 5 6 7 budget; do
 if [[ "$v" == budget ]]; then d="$base/frozen-holdout-v7/budget"; else d="$base/frozen-holdout-v$v"; fi
 (cd "$d" && sha256sum -c inputs.sha256) > "$out/$v-input-check.txt"
 mode=cli; [[ "$v" != 5 ]] || mode=mps
 while IFS=$'\t' read -r id split file; do
  r="$d/results/$split/$id"
  run "$v" "$id" "$d/frozen/$file" "$r.proof.json" "$r.verify.stdout" "$mode" 0
 done < <(jq -r '.[]|[.id,.split,.file]|@tsv' "$d/frozen/manifest.json")
done
d="$base/frozen-holdout-v6"
(cd "$d" && grep -v "  BRANCH-ADVERSARIAL.md$" branch-adversarial.sha256 | sha256sum -c -) > "$out/adversarial-input-check.txt"
expected_doc=$(awk '$2=="BRANCH-ADVERSARIAL.md"{print $1}' "$d/branch-adversarial.sha256")
actual_doc=$(git show "f8a45243582a1c33743398c00793883c3dc09b08:$d/BRANCH-ADVERSARIAL.md" | sha256sum | cut -d" " -f1)
[[ "$expected_doc" == "$actual_doc" ]]
while IFS=$'\t' read -r id file; do
 for mutation in missing-leaf fractional-cut empty-leaf; do
  r="$d/results/adversarial/$id.$mutation"
  run adversarial "$id.$mutation" "$d/frozen/$file" "$r.proof.json" "$r.stdout" cli 4
 done
done < <(jq -r '.[]|select(.split=="evaluation" and .family!="integer")|[.id,.file]|@tsv' "$d/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length,groups:group_by(.family)|map({family:.[0].family,total:length,passed:map(select(.pass))|length})}' "$out/results.jsonl" | tee "$out/summary.json"
