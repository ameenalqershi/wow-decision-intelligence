#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
split="$1"; out="$2"
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
(cd "$repo" && sha256sum -c "$p/assembly.sha256") > "$out/build-check.txt"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
date -u +%FT%TZ > "$out/started.txt"
stage(){
 local name="$1"; shift; local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
while IFS=$'\t' read -r id family file hash; do
 s="$p/frozen/$file"; base="$out/$id"; proof="$base.proof.json"
 stage "$base.oracle" dotnet run "$p/Oracle.cs" -- "$s"
 expected=""; val=""; lp=""; read -r expected val lp < "$base.oracle.stdout" || true
 stage "$base.solve" dotnet "$cli" study solve "$s" --goal min-cost --seconds 10 --evidence "$proof" --format json
 stage "$base.verify" dotnet "$cli" study verify "$s" --evidence "$proof" --format json
 status=$(jq -r '.payload.fields.status // empty' "$base.verify.stdout" 2>/dev/null || true)
 obj=$(jq -r '.payload.fields.details|fromjson|.objective // "-"' "$base.verify.stdout" 2>/dev/null || true)
 bound=$(jq -r '.payload.fields.details|fromjson|.lowerBound // "-"' "$base.verify.stdout" 2>/dev/null || true)
 kind=$(jq -r '.payload.fields.details|fromjson|.proofKind // "other"' "$base.verify.stdout" 2>/dev/null || true)
 nodes=$(jq -r '.payload.fields.details|fromjson|.checkedAssignments // 0' "$base.verify.stdout" 2>/dev/null || echo 0)
 sha=$(jq -r '.sourceSha256 // empty' "$proof" 2>/dev/null || true)
 bytes=0; [[ ! -f "$proof" ]] || bytes=$(wc -c < "$proof")
 pass=false
 if [[ $(cat "$base.oracle.exit") == 0 && $(cat "$base.solve.exit") == 0 && $(cat "$base.verify.exit") == 0 && "$status" == "$expected" && "$obj" == "$val" && "$bound" == "$val" && "$sha" == "$hash" && -n "$lp" && ( "$expected" == ProvenOptimal || "$expected" == ProvenInfeasible ) ]]; then pass=true; fi
 jq -nc --arg id "$id" --arg family "$family" --arg status "$status" --arg expected "$expected" --arg objective "$obj" --arg bound "$bound" --arg expectedObjective "$val" --arg lp "$lp" --arg kind "$kind" --argjson nodes "$nodes" --argjson bytes "$bytes" --argjson pass "$pass" '{id:$id,family:$family,status:$status,expected:$expected,objective:$objective,bound:$bound,expectedObjective:$expectedObjective,lpRelaxation:$lp,proofKind:$kind,nodes:$nodes,proofBytes:$bytes,pass:$pass}' | tee -a "$out/results.jsonl"
done < <(jq -r --arg split "$split" '.[]|select(.split==$split)|[.id,.family,.file,.sha256]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
