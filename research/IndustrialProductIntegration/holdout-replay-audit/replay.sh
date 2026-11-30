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
 local campaign="$1" id="$2" source="$3" proof="$4" recorded="$5" mode="$6" expected_rc="$7"
 local target="$out/$campaign-$id" rc=0
 local source_sha proof_sha passed=false
 source_sha=$(sha256sum "$source"|cut -d' ' -f1)
 proof_sha=$(sha256sum "$proof"|cut -d' ' -f1)
 if [[ "$mode" == mps ]]; then
  local identity semantic
  read -r identity semantic < <(dotnet "$math" --identity "$source")
  if [[ "${identity,,}" != "$source_sha" ]]; then echo "Identity mismatch" >&2; exit 2; fi
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$target.resources" timeout 30s dotnet "$math" --verify "$source" "$identity" "$semantic" "$proof" > "$target.stdout" 2> "$target.stderr" || rc=$?
 else
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$target.resources" timeout 30s dotnet "$cli" study "$mode" "$source" --evidence "$proof" --format json > "$target.stdout" 2> "$target.stderr" || rc=$?
 fi
 if [[ "$mode" == mps ]]; then
  jq -S . "$recorded" > "$target.expected.json"
  jq -S . "$target.stdout" > "$target.actual.json" 2>/dev/null || true
 else
  jq -S '.payload.fields|{status,details:(.details|fromjson)}' "$recorded" > "$target.expected.json"
  jq -S '.payload.fields|{status,details:(.details|fromjson)}' "$target.stdout" > "$target.actual.json" 2>/dev/null || true
 fi
 if [[ "$rc" == "$expected_rc" ]] && [[ -s "$target.actual.json" ]] && cmp -s "$target.expected.json" "$target.actual.json"; then passed=true; fi
 jq -nc --arg campaign "$campaign" --arg id "$id" --arg source "$source_sha" --arg proof "$proof_sha" --argjson rc "$rc" --argjson expected_rc "$expected_rc" --argjson pass "$passed" '{campaign:$campaign,id:$id,sourceSha256:$source,proofSha256:$proof,exit:$rc,expectedExit:$expected_rc,pass:$pass}' | tee -a "$out/results.jsonl"
}
for version in 1 2 3 4; do
 d="$base/frozen-holdout"; [[ "$version" == 1 ]] || d="$d-v$version"
 (cd "$d" && sha256sum -c inputs.sha256) > "$out/v$version-inputs.txt"
 if [[ "$version" == 1 ]]; then manifest=cases.json; else manifest=manifest.json; fi
 case "$version" in
  1) freeze=34c54a21fecb4814730e9e3b54d4884941c353e9;;
  2) freeze=6aa1703b4bc36403f8aadf5e8dcff62fbaeb54a9;;
  3) freeze=dae3901bc5b06ae2e6bbd32d615d49c7f33784e8;;
  4) freeze=7cf9585df7574abea90293fd03630269f5312a48;;
 esac
 git merge-base --is-ancestor "$freeze" HEAD
 git diff --exit-code "$freeze" HEAD -- "$d/frozen" "$d/inputs.sha256" "$d/run.sh" "$d/Generate.cs" > "$out/v$version-freeze.txt"
 while IFS=$'\t' read -r id split family file revised; do
  r="$d/results/$split/$id"; s="$d/frozen/$file"; mode=verify
  if [[ "$family" == memory ]]; then s="$d/frozen/$revised"; fi
  if [[ "$family" == schedule || "$family" == policy ]]; then mode="$family-verify"; fi
  if [[ "$version" == 3 || "$version" == 4 ]]; then mode=mps; fi
  run "v$version" "$id" "$s" "$r.proof.json" "$r.verify.stdout" "$mode" 0
  if [[ "$family" == memory ]]; then run "v$version" "$id-cached" "$s" "$r.cached.proof.json" "$r.cached.verify.stdout" verify 0; fi
 done < <(jq -r '.[]|[.id,.split,.family,.file,(.revised//"-")]|@tsv' "$d/frozen/$manifest")
done
d="$base/frozen-holdout-v2"
while IFS=$'\t' read -r id family file revised; do
 s="$d/frozen/$file"; mode=verify
 if [[ "$family" == memory ]]; then s="$d/frozen/$revised"; fi
 if [[ "$family" == schedule || "$family" == policy ]]; then mode="$family-verify"; fi
 for mutation in wrong-source wrong-schema; do
  r="$d/results/adversarial/$id.$mutation"
  run adversarial "$id.$mutation" "$s" "$r.proof.json" "$r.stdout" "$mode" 4
 done
done < <(jq -r '.[]|select(.split=="evaluation")|[.id,.family,.file,(.revised//"-")]|@tsv' "$d/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length,groups:group_by(.campaign)|map({campaign:.[0].campaign,total:length,passed:map(select(.pass))|length})}' "$out/results.jsonl" | tee "$out/summary.json"
