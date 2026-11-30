#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
out="$1"; mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
(cd "$p" && sha256sum -c branch-adversarial.sha256) > "$out/input-check.txt"
(cd "$repo" && sha256sum -c "$p/assembly.sha256") > "$out/build-check.txt"
while IFS=$'\t' read -r id file; do
 source="$p/frozen/$file"
 original="$p/results/evaluation/$id.proof.json"
 for mutation in missing-leaf fractional-cut empty-leaf; do
  base="$out/$id.$mutation"
  case "$mutation" in
   missing-leaf) jq '.branches |= .[0:-1]' "$original" > "$base.proof.json";;
   fractional-cut) jq '.branches[0].cut="1/2"' "$original" > "$base.proof.json";;
   empty-leaf) jq '(.branches|map(.kind!="split")|index(true)) as $i | .branches[$i].multipliers={}' "$original" > "$base.proof.json";;
  esac
  rc=0
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$base.resources" timeout 30s dotnet "$cli" study verify "$source" --evidence "$base.proof.json" --format json > "$base.stdout" 2> "$base.stderr" || rc=$?
  status=$(jq -r '.payload.fields.status // empty' "$base.stdout" 2>/dev/null || true)
  pass=false; [[ "$status" != Rejected || "$rc" != 4 ]] || pass=true
  jq -nc --arg id "$id" --arg mutation "$mutation" --arg status "$status" --argjson exit "$rc" --argjson pass "$pass" '{id:$id,mutation:$mutation,status:$status,exit:$exit,pass:$pass}' | tee -a "$out/results.jsonl"
 done
done < <(jq -r '.[]|select(.split=="evaluation" and .family!="integer")|[.id,.file]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
