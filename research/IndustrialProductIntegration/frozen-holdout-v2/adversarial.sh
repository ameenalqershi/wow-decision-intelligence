#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
out="$1"; mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
sha256sum -c "$p/../frozen-holdout/assembly.sha256" > "$out/build-check.txt"
(cd "$p" && sha256sum -c adversarial-inputs.sha256) > "$out/proof-check.txt"
while IFS=$'\t' read -r id family file revised; do
 s="$p/frozen/$file"
 if [[ "$family" == memory ]]; then s="$p/frozen/$revised"; fi
 verify=verify
 if [[ "$family" == schedule || "$family" == policy ]]; then verify="$family-verify"; fi
 source="$p/results/evaluation/$id.proof.json"
 for mutation in wrong-source wrong-schema; do
  base="$out/$id.$mutation"
  if [[ "$mutation" == wrong-source ]]; then jq '.sourceSha256=("0"*64)' "$source" > "$base.proof.json"; else jq '.schema="invalid-proof-schema"' "$source" > "$base.proof.json"; fi
  rc=0
  /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$base.resources" timeout 30s dotnet "$cli" study "$verify" "$s" --evidence "$base.proof.json" --format json > "$base.stdout" 2> "$base.stderr" || rc=$?
  pass=false
  status=$(jq -r '.payload.fields.status // empty' "$base.stdout" 2>/dev/null || true)
  if [[ "$rc" == 4 && "$status" == Rejected ]]; then pass=true; fi
  jq -nc --arg id "$id" --arg mutation "$mutation" --arg status "$status" --argjson exit "$rc" --argjson pass "$pass" '{id:$id,mutation:$mutation,status:$status,exit:$exit,pass:$pass}' | tee -a "$out/results.jsonl"
 done
done < <(jq -r '.[]|select(.split=="evaluation")|[.id,.family,.file,(.revised//"-")]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
