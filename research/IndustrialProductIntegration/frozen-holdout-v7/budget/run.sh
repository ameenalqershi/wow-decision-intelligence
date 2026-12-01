#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../../.." && pwd)
split="$1"; out="$2"
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
(cd "$repo" && sha256sum -c "$p/../assembly.sha256") > "$out/build-check.txt"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
stage(){
 local name="$1"; shift; local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
while IFS=$'\t' read -r id file hash groups; do
 s="$p/frozen/$file"; base="$out/$id"; proof="$base.proof.json"
 stage "$base.oracle" dotnet run "$p/Oracle.cs" -- "$s"
 optimum=$(cat "$base.oracle.stdout")
 stage "$base.solve" dotnet "$cli" study solve "$s" --goal min-cost --seconds 1 --evidence "$proof" --format json
 status=$(jq -r '.payload.fields.status // empty' "$base.solve.stdout" 2>/dev/null || true)
 rc=$(cat "$base.solve.exit"); pass=false; verified="none"; obj=""; bound=""
 if [[ "$rc" == 3 && "$status" == Unknown && ! -e "$proof" && $(cat "$base.oracle.exit") == 0 ]]; then pass=true
 elif [[ "$rc" == 0 && -f "$proof" && $(cat "$base.oracle.exit") == 0 ]]; then
  stage "$base.verify" dotnet "$cli" study verify "$s" --evidence "$proof" --format json
  verified=$(jq -r '.payload.fields.status // empty' "$base.verify.stdout" 2>/dev/null || true)
  obj=$(jq -r '.payload.fields.details|fromjson|.objective // empty' "$base.verify.stdout" 2>/dev/null || true)
  bound=$(jq -r '.payload.fields.details|fromjson|.lowerBound // empty' "$base.verify.stdout" 2>/dev/null || true)
  sha=$(jq -r '.sourceSha256 // empty' "$proof" 2>/dev/null || true)
  stage "$base.check" dotnet run "$p/Check.cs" -- "$base.verify.stdout" "$optimum"
  if [[ $(cat "$base.verify.exit") == 0 && $(cat "$base.check.exit") == 0 && "$verified" == "$status" && "$sha" == "$hash" ]]; then pass=true; fi
 fi
 jq -nc --arg id "$id" --argjson groups "$groups" --arg optimum "$optimum" --arg status "$status" --arg verified "$verified" --arg obj "$obj" --arg bound "$bound" --argjson exit "$rc" --argjson pass "$pass" '{id:$id,groups:$groups,oracleOptimum:$optimum,status:$status,verified:$verified,objective:$obj,bound:$bound,exit:$exit,pass:$pass}' | tee -a "$out/results.jsonl"
done < <(jq -r --arg split "$split" '.[]|select(.split==$split)|[.id,.file,.sha256,.groups]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length,statuses:group_by(.status)|map({status:.[0].status,count:length})}' "$out/results.jsonl" | tee "$out/summary.json"
